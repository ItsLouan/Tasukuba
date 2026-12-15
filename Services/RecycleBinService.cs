using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Tasukuba.Services;

public readonly record struct RecycleBinState(long ItemCount, long SizeBytes)
{
    public bool IsEmpty => ItemCount <= 0;

    public string FormatSize()
    {
        if (SizeBytes <= 0) return "0 Б";
        string[] units = ["Б", "КБ", "МБ", "ГБ", "ТБ"];
        double value = SizeBytes;
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }
        return idx == 0 ? $"{value:0} {units[idx]}" : $"{value:0.0} {units[idx]}";
    }
}

public static class RecycleBinService
{
    public static RecycleBinState Query()
    {
        try
        {
            var info = new NativeMethods.SHQUERYRBINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>()
            };
            int hr = NativeMethods.SHQueryRecycleBin(null, ref info);
            if (hr == 0)
                return new RecycleBinState(Math.Max(0, info.i64NumItems), Math.Max(0, info.i64Size));
        }
        catch
        {
        }
        return new RecycleBinState(0, 0);
    }

    public static void Open()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder")
            {
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }

    public static void EmptyWithConfirm(IntPtr ownerHwnd)
    {
        try
        {
            // Flags = 0 keeps Windows native confirmation dialog, progress UI, and sound.
            NativeMethods.SHEmptyRecycleBin(ownerHwnd, null, 0);
        }
        catch
        {
        }
    }
}
