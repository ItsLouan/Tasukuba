using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Tasukuba.Services;

public sealed record DiskSummary(string Label, double FreeGb, double TotalGb);

public sealed record SystemInfoSnapshot(
    string HostName,
    string OsBuild,
    string LocalIp,
    string PublicIp,
    TimeSpan Uptime,
    IReadOnlyList<DiskSummary> Disks);

public static class SystemInfoService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private static string _cachedPublicIp = "—";
    private static DateTime _publicIpFetchedAt = DateTime.MinValue;
    private static readonly string _cachedOsBuild = ReadOsBuild();

    public static SystemInfoSnapshot GetSnapshot()
    {
        var disks = new List<DiskSummary>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0)
                    continue;
                disks.Add(new DiskSummary(
                    d.Name.TrimEnd('\\'),
                    Math.Round(d.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 0),
                    Math.Round(d.TotalSize / (1024.0 * 1024.0 * 1024.0), 0)));
            }
        }
        catch
        {
        }

        return new SystemInfoSnapshot(
            HostName: Environment.MachineName,
            OsBuild: _cachedOsBuild,
            LocalIp: GetLocalIpv4(),
            PublicIp: _cachedPublicIp,
            Uptime: TimeSpan.FromMilliseconds(Environment.TickCount64),
            Disks: disks);
    }

    public static async Task<string> RefreshPublicIpAsync(bool force = false)
    {
        if (!force && _cachedPublicIp != "—" && (DateTime.Now - _publicIpFetchedAt).TotalMinutes < 5)
            return _cachedPublicIp;

        try
        {
            var text = (await Http.GetStringAsync("https://api.ipify.org").ConfigureAwait(false)).Trim();
            if (IPAddress.TryParse(text, out _))
            {
                _cachedPublicIp = text;
                _publicIpFetchedAt = DateTime.Now;
            }
        }
        catch
        {
            if (_cachedPublicIp == "—")
                _cachedPublicIp = "офлайн";
        }
        return _cachedPublicIp;
    }

    public static string FormatUptime(TimeSpan t)
    {
        if (t.TotalDays >= 1)
            return $"{(int)t.TotalDays}д {t.Hours}ч {t.Minutes}м";
        if (t.TotalHours >= 1)
            return $"{t.Hours}ч {t.Minutes}м";
        return $"{t.Minutes}м";
    }

    private static string ReadOsBuild()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = key?.GetValue("CurrentBuild")?.ToString() ?? string.Empty;
            var display = key?.GetValue("DisplayVersion")?.ToString() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(build))
                return string.IsNullOrWhiteSpace(display) ? $"Win {build}" : $"Win 11 {display} ({build})";
        }
        catch
        {
        }
        return $"Win {Environment.OSVersion.Version.Build}";
    }

    public static ImageSource? LoadUserAvatar()
    {
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (!string.IsNullOrWhiteSpace(sid))
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{sid}");
                if (key is not null)
                {
                    foreach (var name in new[] { "Image192", "Image96", "Image208", "Image64", "Image448" })
                    {
                        if (key.GetValue(name) is string path && File.Exists(path))
                            return LoadBitmap(path);
                    }
                }

                var pubDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "..", "Users", "Public", "AccountPictures", sid);
                if (Directory.Exists(pubDir))
                {
                    var jpg = Directory.EnumerateFiles(pubDir, "*Image96*").FirstOrDefault()
                              ?? Directory.EnumerateFiles(pubDir, "*.jpg").FirstOrDefault();
                    if (jpg is not null)
                        return LoadBitmap(jpg);
                }
            }

            var fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Microsoft", "User Account Pictures", "user.png");
            if (File.Exists(fallback))
                return LoadBitmap(fallback);
        }
        catch
        {
        }
        return null;
    }

    private static ImageSource? LoadBitmap(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 64;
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

    private static string GetLocalIpv4()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                var desc = $"{ni.Name} {ni.Description}";
                if (desc.Contains("tun", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("tap", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("vpn", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("wintun", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("wireguard", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("tailscale", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("vethernet", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("virtual", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("bluetooth", StringComparison.OrdinalIgnoreCase))
                    continue;

                var props = ni.GetIPProperties();
                if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(g.Address)))
                    continue;

                var v4 = props.UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork &&
                                         !IPAddress.IsLoopback(u.Address) &&
                                         !u.Address.ToString().StartsWith("169.254."));
                if (v4 is not null)
                    return v4.Address.ToString();
            }
        }
        catch
        {
        }
        return "—";
    }
}
