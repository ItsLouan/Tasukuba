using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tasukuba.Models;

namespace Tasukuba.Services;

public sealed record ShortcutItem(string Name, string FullPath, ImageSource? Icon);
public sealed record ProjectFolder(string Name, string FullPath, ImageSource? Icon);

public static class LauncherService
{
    private static readonly string[] AllowedExtensions = [".lnk", ".url", ".cmd", ".bat", ".exe"];

    public static string TasukubaShortcutsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tasukuba", "Shortcuts");

    public static void EnsureShortcutsFolder()
    {
        try
        {
            Directory.CreateDirectory(TasukubaShortcutsDir);
        }
        catch
        {
        }
    }

    public static bool AddShortcutFromPath(string sourcePath, string? targetFolder = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return false;

        var destDir = string.IsNullOrWhiteSpace(targetFolder)
            ? TasukubaShortcutsDir
            : Environment.ExpandEnvironmentVariables(targetFolder.Trim());

        try { Directory.CreateDirectory(destDir); } catch { }

        try
        {
            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (File.Exists(sourcePath) && ext is ".lnk" or ".url")
            {
                var dst = Path.Combine(destDir, Path.GetFileName(sourcePath));
                File.Copy(sourcePath, dst, overwrite: true);
                return true;
            }

            if (File.Exists(sourcePath) || Directory.Exists(sourcePath))
            {
                var name = Directory.Exists(sourcePath)
                    ? new DirectoryInfo(sourcePath).Name
                    : Path.GetFileNameWithoutExtension(sourcePath);

                if (string.IsNullOrWhiteSpace(name))
                    return false;

                var lnkPath = Path.Combine(destDir, $"{name}.lnk");
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType is null) return false;

                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic shortcut = shell.CreateShortcut(lnkPath);
                shortcut.TargetPath = sourcePath;
                if (File.Exists(sourcePath))
                    shortcut.WorkingDirectory = Path.GetDirectoryName(sourcePath) ?? string.Empty;
                shortcut.Save();
                Marshal.FinalReleaseComObject(shortcut);
                Marshal.FinalReleaseComObject(shell);
                return true;
            }
        }
        catch
        {
        }
        return false;
    }

    public static bool AddUrlShortcut(string name, string url)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            return false;

        EnsureShortcutsFolder();
        try
        {
            var safeName = string.Concat(name.Trim().Split(Path.GetInvalidFileNameChars()));
            if (string.IsNullOrWhiteSpace(safeName)) return false;

            var file = Path.Combine(TasukubaShortcutsDir, $"{safeName}.url");
            File.WriteAllText(file, $"[InternetShortcut]\r\nURL={url.Trim()}\r\n");
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string ResolvePath(string? rawPath, string? fallback = null)
    {
        if (!string.IsNullOrWhiteSpace(rawPath))
        {
            var expanded = Environment.ExpandEnvironmentVariables(rawPath.Trim());
            if (Directory.Exists(expanded))
                return expanded;
        }
        if (!string.IsNullOrWhiteSpace(fallback))
        {
            var expandedFallback = Environment.ExpandEnvironmentVariables(fallback.Trim());
            if (Directory.Exists(expandedFallback))
                return expandedFallback;
        }
        return rawPath ?? string.Empty;
    }

    public static List<ShortcutItem> LoadShortcuts(LauncherConfig cfg)
    {
        EnsureShortcutsFolder();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<ShortcutItem>();

        foreach (var rawFolder in cfg.ShortcutFolders)
        {
            if (string.IsNullOrWhiteSpace(rawFolder)) continue;
            var folder = Environment.ExpandEnvironmentVariables(rawFolder.Trim());
            if (!Directory.Exists(folder)) continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    var ext = Path.GetExtension(file);
                    if (!AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                        continue;

                    var attr = File.GetAttributes(file);
                    if ((attr & FileAttributes.Hidden) != 0)
                        continue;

                    var name = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
                        continue;

                    items.Add(new ShortcutItem(name, file, LoadCleanShortcutIcon(file)));
                }
            }
            catch
            {
            }
        }

        if (cfg.ShortcutOrder.Count == 0)
            return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        var orderMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < cfg.ShortcutOrder.Count; i++)
        {
            if (!orderMap.ContainsKey(cfg.ShortcutOrder[i]))
                orderMap[cfg.ShortcutOrder[i]] = i;
        }

        return items
            .OrderBy(i => orderMap.TryGetValue(i.Name, out int idx) ? idx : int.MaxValue)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static bool RemoveShortcut(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            return false;

        try
        {
            File.Delete(fullPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void RevealInExplorer(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{fullPath}\"",
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }

    public static List<ProjectFolder> LoadProjects(LauncherConfig cfg)
    {
        var devPath = ResolvePath(cfg.DevPath);
        if (string.IsNullOrWhiteSpace(devPath) || !Directory.Exists(devPath))
            return [];

        var list = new List<ProjectFolder>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(devPath))
            {
                var name = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith('_') || name.StartsWith('.'))
                    continue;

                var attr = File.GetAttributes(dir);
                if ((attr & FileAttributes.Hidden) != 0)
                    continue;

                list.Add(new ProjectFolder(name, dir, LoadProjectIcon(dir)));
            }
        }
        catch
        {
        }

        return list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static void Launch(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }

    public static void OpenInTerminal(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "wt.exe",
                Arguments = $"-d \"{dir}\"",
                UseShellExecute = true
            });
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    WorkingDirectory = dir,
                    UseShellExecute = true
                });
            }
            catch
            {
            }
        }
    }

    // ---- Project Logo Loader (reads desktop.ini IconResource & .folder-icon/assets .ico) ----

    private static ImageSource? LoadProjectIcon(string dir)
    {
        try
        {
            var iniPath = Path.Combine(dir, "desktop.ini");
            if (File.Exists(iniPath))
            {
                foreach (var line in File.ReadLines(iniPath))
                {
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = trimmed["IconResource=".Length..];
                        var (resPath, idx) = SplitIconSpec(val);
                        if (!string.IsNullOrWhiteSpace(resPath))
                        {
                            var full = Path.IsPathRooted(resPath)
                                ? resPath
                                : Path.Combine(dir, resPath);
                            var img = LoadIconFromFileOrResource(full, idx);
                            if (img is not null) return img;
                        }
                    }
                    else if (trimmed.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                    {
                        var resPath = trimmed["IconFile=".Length..].Trim();
                        var full = Path.IsPathRooted(resPath)
                            ? resPath
                            : Path.Combine(dir, resPath);
                        var img = LoadIconFromFileOrResource(full, 0);
                        if (img is not null) return img;
                    }
                }
            }

            // Direct fallback for folders with .folder-icon/folder.ico or assets/*.ico
            string[] candidates =
            [
                Path.Combine(dir, ".folder-icon", "folder.ico"),
                Path.Combine(dir, "assets", "app.ico"),
                Path.Combine(dir, "assets", "logo.ico"),
                Path.Combine(dir, "assets", "icon.ico"),
                Path.Combine(dir, "assets", "logo.png"),
                Path.Combine(dir, "src-tauri", "icons", "icon.ico")
            ];
            foreach (var c in candidates)
            {
                if (File.Exists(c))
                {
                    var img = LoadIconFromFileOrResource(c, 0);
                    if (img is not null) return img;
                }
            }

            // Any .ico inside assets/ (e.g., nsfw-sorter-v2.ico)
            var assetsDir = Path.Combine(dir, "assets");
            if (Directory.Exists(assetsDir))
            {
                var firstIco = Directory.EnumerateFiles(assetsDir, "*.ico").FirstOrDefault();
                if (firstIco is not null)
                    return LoadIconFromFileOrResource(firstIco, 0);
            }
        }
        catch
        {
        }
        return null;
    }

    // ---- Clean Shortcut Icon Loader (NO Windows shortcut arrow overlay!) ----

    private static ImageSource? LoadCleanShortcutIcon(string filePath)
    {
        try
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".lnk")
            {
                var (iconPath, iconIndex, targetPath) = ReadShortcutInfo(filePath);
                if (!string.IsNullOrWhiteSpace(iconPath))
                {
                    var img = LoadIconFromFileOrResource(iconPath, iconIndex);
                    if (img is not null) return img;
                }
                if (!string.IsNullOrWhiteSpace(targetPath))
                {
                    var img = LoadIconFromFileOrResource(targetPath, 0);
                    if (img is not null) return img;
                }
            }
            else if (ext == ".url")
            {
                foreach (var line in File.ReadLines(filePath))
                {
                    if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                    {
                        var img = LoadIconFromFileOrResource(line["IconFile=".Length..].Trim(), 0);
                        if (img is not null) return img;
                    }
                }
            }
            else if (ext is ".exe" or ".ico" or ".png")
            {
                var img = LoadIconFromFileOrResource(filePath, 0);
                if (img is not null) return img;
            }
        }
        catch
        {
        }

        // Last-resort fallback (never passes SHGFI_LINKOVERLAY)
        return ExtractShellIconFallback(filePath);
    }

    private static (string iconPath, int iconIndex, string targetPath) ReadShortcutInfo(string lnkPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return ("", 0, "");
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(lnkPath);

            string rawIcon = shortcut.IconLocation ?? string.Empty;
            string target = shortcut.TargetPath ?? string.Empty;
            Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);

            var (path, idx) = SplitIconSpec(rawIcon);
            return (Environment.ExpandEnvironmentVariables(path), idx, Environment.ExpandEnvironmentVariables(target));
        }
        catch
        {
            return ("", 0, "");
        }
    }

    private static (string path, int index) SplitIconSpec(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
            return (string.Empty, 0);

        int comma = spec.LastIndexOf(',');
        if (comma > 0 && int.TryParse(spec[(comma + 1)..].Trim(), out int idx))
            return (spec[..comma].Trim().Trim('"'), idx);

        return (spec.Trim().Trim('"'), 0);
    }

    private static ImageSource? LoadIconFromFileOrResource(string path, int index)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var expanded = Environment.ExpandEnvironmentVariables(path);
        if (!File.Exists(expanded)) return null;

        var ext = Path.GetExtension(expanded).ToLowerInvariant();
        if (ext is ".ico" or ".png" or ".jpg" or ".jpeg" or ".bmp")
        {
            try
            {
                using var fs = new FileStream(expanded, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 36;
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        // Extract icon cleanly from .exe / .dll without shortcut arrow overlay
        return ExtractIconExImage(expanded, index);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(
        string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static ImageSource? ExtractIconExImage(string file, int index)
    {
        try
        {
            var large = new IntPtr[1];
            uint count = ExtractIconEx(file, index, large, null, 1);
            if (count == 0 || large[0] == IntPtr.Zero)
                return null;

            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(
                    large[0],
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(32, 32));
                src.Freeze();
                return src;
            }
            finally
            {
                DestroyIcon(large[0]);
            }
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath, uint dwFileAttributes, out SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    private static ImageSource? ExtractShellIconFallback(string path)
    {
        try
        {
            var shfi = new SHFILEINFO();
            var res = SHGetFileInfo(path, 0, out shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON);
            if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
                return null;

            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(
                    shfi.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(28, 28));
                src.Freeze();
                return src;
            }
            finally
            {
                DestroyIcon(shfi.hIcon);
            }
        }
        catch
        {
            return null;
        }
    }
}
