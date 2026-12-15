using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using Tasukuba.Models;

namespace Tasukuba.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasPrevCpu;

    private bool _nvmlInitialized;
    private IntPtr _nvmlDevice;
    private string _gpuName = "GPU";

    private readonly string _cpuName;
    private readonly bool _isAdmin;
    private Computer? _lhmComputer;
    private IHardware? _lhmCpu;
    private bool _lhmAttempted;
    private PerformanceCounter? _thermalCounter;
    private bool _thermalAttempted;

    public bool IsAdmin => _isAdmin;

    public HardwareMonitorService(bool enableCpuTempSensor)
    {
        _isAdmin = IsRunningAsAdmin();
        _cpuName = ReadCpuName();
        InitializeNvml();
        PrimeCpuCounters();

        if (enableCpuTempSensor)
        {
            InitializeLhm();
            if (_lhmCpu is null)
                InitializeThermalZoneCounter();
        }
    }

    private static bool IsRunningAsAdmin()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var raw = key?.GetValue("ProcessorNameString")?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(raw))
                return raw.Replace("(R)", "").Replace("(TM)", "").Replace("  ", " ").Trim();
        }
        catch
        {
        }
        return "CPU";
    }

    private void InitializeNvml()
    {
        try
        {
            if (NativeMethods.NvmlInit() == 0)
            {
                _nvmlInitialized = true;
                if (NativeMethods.NvmlDeviceGetHandleByIndex(0, out var dev) == 0)
                {
                    _nvmlDevice = dev;
                    var sb = new StringBuilder(96);
                    if (NativeMethods.NvmlDeviceGetName(dev, sb, (uint)sb.Capacity) == 0)
                        _gpuName = sb.ToString().Trim();
                }
            }
        }
        catch
        {
            _nvmlInitialized = false;
            _nvmlDevice = IntPtr.Zero;
        }
    }

    private void InitializeLhm()
    {
        if (_lhmAttempted) return;
        _lhmAttempted = true;

        if (!_isAdmin) return;

        try
        {
            var computer = new Computer { IsCpuEnabled = true };
            computer.Open();
            var cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
            if (cpu is not null)
            {
                _lhmComputer = computer;
                _lhmCpu = cpu;
            }
            else
            {
                computer.Close();
            }
        }
        catch
        {
            _lhmComputer = null;
            _lhmCpu = null;
        }
    }

    private void InitializeThermalZoneCounter()
    {
        if (_thermalAttempted) return;
        _thermalAttempted = true;

        try
        {
            var cat = new PerformanceCounterCategory("Thermal Zone Information");
            var instances = cat.GetInstanceNames();
            if (instances.Length == 0) return;

            // Prefer tz00 / cpu / ectz thermal zone if present
            var chosen = instances.FirstOrDefault(n => n.Contains("tz00", StringComparison.OrdinalIgnoreCase))
                         ?? instances.FirstOrDefault(n => n.Contains("cpu", StringComparison.OrdinalIgnoreCase))
                         ?? instances.FirstOrDefault(n => n.Contains("ectz", StringComparison.OrdinalIgnoreCase))
                         ?? instances[0];

            var pc = new PerformanceCounter("Thermal Zone Information", "Temperature", chosen, readOnly: true);
            _ = pc.NextValue();
            _thermalCounter = pc;
        }
        catch
        {
            _thermalCounter?.Dispose();
            _thermalCounter = null;
        }
    }

    private void PrimeCpuCounters()
    {
        if (NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            _prevIdle = idle.ToUInt64();
            _prevKernel = kernel.ToUInt64();
            _prevUser = user.ToUInt64();
            _hasPrevCpu = true;
        }
    }

    private double SampleCpuLoad()
    {
        if (!NativeMethods.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return 0;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasPrevCpu)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasPrevCpu = true;
            return 0;
        }

        ulong idleDiff = idle - _prevIdle;
        ulong kernelDiff = kernel - _prevKernel;
        ulong userDiff = user - _prevUser;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong total = kernelDiff + userDiff;
        if (total == 0) return 0;

        double busy = total > idleDiff ? total - idleDiff : 0;
        return Math.Clamp(busy / total * 100.0, 0, 100);
    }

    private double? SampleCpuTemp()
    {
        if (_lhmCpu is not null)
        {
            try
            {
                _lhmCpu.Update();
                ISensor? preferred = null;
                ISensor? fallback = null;

                foreach (var sensor in _lhmCpu.Sensors)
                {
                    if (sensor.SensorType != SensorType.Temperature || sensor.Value is null || sensor.Value <= 0)
                        continue;

                    var name = sensor.Name ?? string.Empty;
                    if (name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                    {
                        preferred = sensor;
                        break;
                    }

                    if (name.Contains("Core Max", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Core Average", StringComparison.OrdinalIgnoreCase))
                    {
                        preferred ??= sensor;
                    }
                    else
                    {
                        fallback ??= sensor;
                    }
                }

                var chosen = preferred ?? fallback;
                if (chosen?.Value is float v)
                    return Math.Round(v, 0);
            }
            catch
            {
            }
        }

        if (_thermalCounter is not null)
        {
            try
            {
                double kelvin = _thermalCounter.NextValue();
                double celsius = kelvin - 273.15;
                if (celsius is >= 15 and <= 115)
                    return Math.Round(celsius, 0);
            }
            catch
            {
            }
        }

        return null;
    }

    private (double? load, double? temp, bool available) SampleGpu()
    {
        if (!_nvmlInitialized || _nvmlDevice == IntPtr.Zero)
            return (null, null, false);

        try
        {
            double? load = null;
            double? temp = null;

            if (NativeMethods.NvmlDeviceGetUtilizationRates(_nvmlDevice, out var util) == 0)
                load = util.gpu;

            if (NativeMethods.NvmlDeviceGetTemperature(_nvmlDevice, 0, out var t) == 0)
                temp = t;

            return (load, temp, load is not null || temp is not null);
        }
        catch
        {
            return (null, null, false);
        }
    }

    private static (double percent, double usedGb, double totalGb) SampleRam()
    {
        var status = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        if (!NativeMethods.GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
            return (0, 0, 0);

        double totalGb = status.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
        double availGb = status.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
        double usedGb = Math.Max(0, totalGb - availGb);
        return (status.dwMemoryLoad, Math.Round(usedGb, 1), Math.Round(totalGb, 1));
    }

    public static bool DetectDarkTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("SystemUsesLightTheme");
            if (val is int i)
                return i == 0;
        }
        catch
        {
        }
        return true;
    }

    public HardwareSnapshot Sample()
    {
        var cpuLoad = SampleCpuLoad();
        var cpuTemp = SampleCpuTemp();
        var (gpuLoad, gpuTemp, gpuAvail) = SampleGpu();
        var (ramPct, ramUsed, ramTotal) = SampleRam();

        return new HardwareSnapshot
        {
            CpuName = _cpuName,
            CpuLoadPercent = Math.Round(cpuLoad, 0),
            CpuTempC = cpuTemp,
            IsCpuTempAvailable = cpuTemp is not null,
            GpuName = _gpuName,
            GpuLoadPercent = gpuLoad,
            GpuTempC = gpuTemp,
            IsGpuAvailable = gpuAvail,
            RamLoadPercent = Math.Round(ramPct, 0),
            RamUsedGb = ramUsed,
            RamTotalGb = ramTotal,
            IsDarkTaskbar = DetectDarkTaskbar(),
            IsAdmin = _isAdmin
        };
    }

    public void Dispose()
    {
        try
        {
            _thermalCounter?.Dispose();
            _thermalCounter = null;
        }
        catch
        {
        }

        try
        {
            _lhmComputer?.Close();
            _lhmComputer = null;
            _lhmCpu = null;
        }
        catch
        {
        }

        if (_nvmlInitialized)
        {
            try
            {
                NativeMethods.NvmlShutdown();
            }
            catch
            {
            }
            _nvmlInitialized = false;
        }
    }
}
