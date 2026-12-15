using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Tasukuba.Models;
using WinForms = System.Windows.Forms;

namespace Tasukuba;

public partial class App : System.Windows.Application
{
    private const string MutexName = @"Local\Tasukuba_SingleInstance_v1";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Tasukuba";

    private Mutex? _singleInstanceMutex;
    private MainWindow? _mainWindow;
    private AppConfig _config = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            LogError("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            LogError("UnhandledException", args.ExceptionObject as Exception);
        };

        _singleInstanceMutex = new Mutex(true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            // Allow a brief grace wait when restarting
            if (!WaitForPreviousExit())
            {
                Shutdown(0);
                return;
            }
        }

        try
        {
            _config = AppConfig.Load();
            _mainWindow = new MainWindow(_config);
            _mainWindow.Show();
        }
        catch (Exception ex)
        {
            LogError("OnStartup", ex);
            Shutdown(1);
        }
    }

    private bool WaitForPreviousExit()
    {
        try
        {
            return _singleInstanceMutex?.WaitOne(TimeSpan.FromSeconds(3)) == true;
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void LogError(string phase, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(AppConfig.ConfigDirectory);
            var logPath = Path.Combine(AppConfig.ConfigDirectory, "error.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {phase}: {ex}\n");
        }
        catch
        {
        }
    }

    public static void RestartApp(bool asAdmin = false)
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return;

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true
            };
            if (asAdmin)
                psi.Verb = "runas";

            if (Current is App app)
            {
                try { app._singleInstanceMutex?.ReleaseMutex(); } catch { }
                app._singleInstanceMutex?.Dispose();
                app._singleInstanceMutex = null;
            }

            Process.Start(psi);
            Current.Shutdown();
        }
        catch
        {
            // User cancelled UAC or launch failed
        }
    }

    public static void RestartAsAdmin() => RestartApp(asAdmin: true);

    public static bool IsAutostartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(RunValueName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetAutostart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key is null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue(RunValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(RunValueName, false);
            }
        }
        catch
        {
        }
    }

    public static void OpenConfigFile()
    {
        try
        {
            if (!File.Exists(AppConfig.ConfigPath))
                new AppConfig().Save();

            Process.Start(new ProcessStartInfo
            {
                FileName = AppConfig.ConfigPath,
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainWindow?.Close();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
