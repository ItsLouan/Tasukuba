using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tasukuba.Models;

public sealed class ServerEntry
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("host")]
    public string Host { get; set; } = string.Empty;

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "auto";

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("tcpPort")]
    public int TcpPort { get; set; } = 80;

    [JsonPropertyName("showOnBar")]
    public bool ShowOnBar { get; set; } = true;
}

public sealed class LauncherConfig
{
    [JsonPropertyName("googleDrivePath")]
    public string GoogleDrivePath { get; set; } = string.Empty;

    [JsonPropertyName("protonDrivePath")]
    public string ProtonDrivePath { get; set; } = string.Empty;

    [JsonPropertyName("devPath")]
    public string DevPath { get; set; } = string.Empty;

    [JsonPropertyName("shortcutFolders")]
    public List<string> ShortcutFolders { get; set; } =
    [
        @"%APPDATA%\Tasukuba\Shortcuts"
    ];

    [JsonPropertyName("shortcutOrder")]
    public List<string> ShortcutOrder { get; set; } = [];
}

public sealed class WeatherConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("autoLocate")]
    public bool AutoLocate { get; set; } = true;

    [JsonPropertyName("city")]
    public string City { get; set; } = string.Empty;

    [JsonPropertyName("refreshMinutes")]
    public int RefreshMinutes { get; set; } = 15;
}

public sealed class AppConfig
{
    public static readonly string[] DefaultBlockOrder =
        ["Servers", "Cpu", "Gpu", "Ram", "RecycleBin", "Weather"];

    [JsonPropertyName("hardwareIntervalMs")]
    public int HardwareIntervalMs { get; set; } = 1500;

    [JsonPropertyName("serverIntervalSeconds")]
    public int ServerIntervalSeconds { get; set; } = 10;

    [JsonPropertyName("serverTimeoutMs")]
    public int ServerTimeoutMs { get; set; } = 3000;

    [JsonPropertyName("leftOffsetDip")]
    public double LeftOffsetDip { get; set; } = 8;

    [JsonPropertyName("showCpu")]
    public bool ShowCpu { get; set; } = true;

    [JsonPropertyName("showGpu")]
    public bool ShowGpu { get; set; } = true;

    [JsonPropertyName("showRam")]
    public bool ShowRam { get; set; } = true;

    [JsonPropertyName("showRecycleBin")]
    public bool ShowRecycleBin { get; set; } = true;

    [JsonPropertyName("showCpuTemp")]
    public bool ShowCpuTemp { get; set; } = true;

    [JsonPropertyName("showGpuTemp")]
    public bool ShowGpuTemp { get; set; } = true;

    [JsonPropertyName("showServers")]
    public bool ShowServers { get; set; } = true;

    [JsonPropertyName("hideWhenFullscreen")]
    public bool HideWhenFullscreen { get; set; } = true;

    [JsonPropertyName("enableCpuTempSensor")]
    public bool EnableCpuTempSensor { get; set; } = true;

    [JsonPropertyName("blockOrder")]
    public List<string> BlockOrder { get; set; } = [.. DefaultBlockOrder];

    [JsonPropertyName("menuSize")]
    public string MenuSize { get; set; } = "normal"; // compact | normal | large

    [JsonPropertyName("layoutStyle")]
    public string LayoutStyle { get; set; } = "grid2"; // grid2 | grid3 | list

    [JsonPropertyName("weather")]
    public WeatherConfig Weather { get; set; } = new();

    [JsonPropertyName("launcher")]
    public LauncherConfig Launcher { get; set; } = new();

    [JsonPropertyName("servers")]
    public List<ServerEntry> Servers { get; set; } = [];

    public static string ConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tasukuba");

    public static string ConfigPath => Path.Combine(ConfigDirectory, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppConfig Load()
    {
        try
        {
            Directory.CreateDirectory(ConfigDirectory);
            MigrateLegacyConfigIfNeeded();

            if (!File.Exists(ConfigPath))
            {
                var defaults = new AppConfig();
                defaults.Save();
                return defaults;
            }

            var json = File.ReadAllText(ConfigPath);
            var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
            NormalizeBlockOrder(cfg);
            NormalizeShortcutFolders(cfg);
            return cfg;
        }
        catch
        {
            return new AppConfig();
        }
    }

    private static void NormalizeShortcutFolders(AppConfig cfg)
    {
        bool changed = false;
        for (int i = 0; i < cfg.Launcher.ShortcutFolders.Count; i++)
        {
            if (cfg.Launcher.ShortcutFolders[i].Contains(@"BarPulse\Shortcuts", StringComparison.OrdinalIgnoreCase))
            {
                cfg.Launcher.ShortcutFolders[i] = @"%APPDATA%\Tasukuba\Shortcuts";
                changed = true;
            }
        }
        if (cfg.Launcher.ShortcutFolders.Count == 0)
        {
            cfg.Launcher.ShortcutFolders.Add(@"%APPDATA%\Tasukuba\Shortcuts");
            changed = true;
        }
        if (changed)
        {
            try { cfg.Save(); } catch { }
        }
    }

    private static void MigrateLegacyConfigIfNeeded()
    {
        if (File.Exists(ConfigPath)) return;

        var legacyConfig = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TaskbarMonitor", "config.json");
        if (File.Exists(legacyConfig))
        {
            var json = File.ReadAllText(legacyConfig)
                .Replace(@"%APPDATA%\BarPulse\Shortcuts", @"%APPDATA%\Tasukuba\Shortcuts", StringComparison.OrdinalIgnoreCase);
            File.WriteAllText(ConfigPath, json);
        }

        var legacyShortcuts = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "BarPulse", "Shortcuts");
        var newShortcuts = Path.Combine(ConfigDirectory, "Shortcuts");
        if (Directory.Exists(legacyShortcuts) && !Directory.Exists(newShortcuts))
        {
            Directory.CreateDirectory(newShortcuts);
            foreach (var f in Directory.EnumerateFiles(legacyShortcuts))
            {
                File.Copy(f, Path.Combine(newShortcuts, Path.GetFileName(f)), overwrite: true);
            }
        }
    }

    public static void NormalizeBlockOrder(AppConfig cfg)
    {
        var result = new List<string>();
        foreach (var b in cfg.BlockOrder)
        {
            if (DefaultBlockOrder.Contains(b, StringComparer.OrdinalIgnoreCase) &&
                !result.Contains(b, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(DefaultBlockOrder.First(x => x.Equals(b, StringComparison.OrdinalIgnoreCase)));
            }
        }
        foreach (var b in DefaultBlockOrder)
        {
            if (!result.Contains(b, StringComparer.OrdinalIgnoreCase))
                result.Add(b);
        }
        cfg.BlockOrder = result;
    }

    public void Save()
    {
        Directory.CreateDirectory(ConfigDirectory);
        var json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(ConfigPath, json);
    }
}
