namespace Tasukuba.Models;

public sealed class ServerStatus
{
    public string Name { get; init; } = string.Empty;
    public string Host { get; init; } = string.Empty;
    public bool IsOnline { get; init; }
    public long? LatencyMs { get; init; }
    public string Method { get; init; } = "—";
    public bool ShowOnBar { get; init; } = true;
    public DateTime CheckedAt { get; init; } = DateTime.Now;
}

public sealed class HardwareSnapshot
{
    public string CpuName { get; init; } = "CPU";
    public double CpuLoadPercent { get; init; }
    public double? CpuTempC { get; init; }
    public bool IsCpuTempAvailable { get; init; }

    public string GpuName { get; init; } = "GPU";
    public double? GpuLoadPercent { get; init; }
    public double? GpuTempC { get; init; }
    public bool IsGpuAvailable { get; init; }

    public double RamLoadPercent { get; init; }
    public double RamUsedGb { get; init; }
    public double RamTotalGb { get; init; }

    public bool IsDarkTaskbar { get; init; } = true;
    public bool IsAdmin { get; init; }
}
