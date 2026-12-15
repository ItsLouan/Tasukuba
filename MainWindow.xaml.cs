using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Tasukuba.Models;
using Tasukuba.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace Tasukuba;

public partial class MainWindow : Window
{
    private AppConfig _config;
    private HardwareMonitorService _hardware;
    private readonly ServerPingService _pingService = new();
    private readonly FlyoutWindow _flyout;

    private readonly DispatcherTimer _hwTimer;
    private readonly DispatcherTimer _anchorTimer;
    private readonly DispatcherTimer _serverTimer;
    private readonly DispatcherTimer _weatherTimer;

    private HardwareSnapshot _lastHw = new();
    private List<ServerStatus> _lastServers = [];
    private CancellationTokenSource _serverCts = new();
    private bool _serverCheckInFlight;
    private bool _userHidden;
    private bool _isDark = true;
    private bool _isHovered;
    private RecycleBinState _lastBin;
    private int _binTickCounter;
    private IntPtr _ownerTaskbarHwnd;
    private int _lastTargetX = int.MinValue;
    private int _lastTargetY = int.MinValue;
    private int _fullscreenTicks;

    public bool IsAdmin => _hardware.IsAdmin;

    public MainWindow(AppConfig config)
    {
        InitializeComponent();
        _config = config;
        _hardware = new HardwareMonitorService(_config.EnableCpuTempSensor);
        _flyout = new FlyoutWindow(ForceRefresh, ReloadConfig);
        _flyout.SetAppConfig(_config);

        MenuAdminItem.Visibility = _hardware.IsAdmin ? Visibility.Collapsed : Visibility.Visible;

        SourceInitialized += MainWindow_SourceInitialized;
        Loaded += MainWindow_Loaded;
        SizeChanged += (_, _) => AnchorToTaskbar();

        _hwTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Clamp(_config.HardwareIntervalMs, 500, 10000))
        };
        _hwTimer.Tick += (_, _) => UpdateHardware();

        _serverTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Clamp(_config.ServerIntervalSeconds, 2, 300))
        };
        _serverTimer.Tick += (_, _) => _ = UpdateServersAsync();

        _anchorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _anchorTimer.Tick += (_, _) => AnchorToTaskbar();

        _weatherTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(Math.Clamp(_config.Weather.RefreshMinutes, 5, 180))
        };
        _weatherTimer.Tick += (_, _) => _ = UpdateWeatherAsync();
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyBlockLayout();
        UpdateHardware();
        _ = UpdateServersAsync();
        _ = UpdateWeatherAsync();
        AnchorToTaskbar();

        _hwTimer.Start();
        _serverTimer.Start();
        _anchorTimer.Start();
        _weatherTimer.Start();
    }

    public void ReloadConfig(AppConfig newConfig)
    {
        _config = newConfig;
        AppConfig.NormalizeBlockOrder(_config);
        _hwTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_config.HardwareIntervalMs, 500, 10000));
        _serverTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_config.ServerIntervalSeconds, 2, 300));
        _weatherTimer.Interval = TimeSpan.FromMinutes(Math.Clamp(_config.Weather.RefreshMinutes, 5, 180));

        _hardware.Dispose();
        _hardware = new HardwareMonitorService(_config.EnableCpuTempSensor);
        _flyout.SetAppConfig(_config);

        ApplyBlockLayout();
        UpdateHardware();
        _ = UpdateServersAsync();
        _ = UpdateWeatherAsync(force: true);
        AnchorToTaskbar();
    }

    private void ApplyBlockLayout()
    {
        AppConfig.NormalizeBlockOrder(_config);

        var map = new Dictionary<string, (FrameworkElement el, bool visible)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Servers"] = (ServersPanel, _config.ShowServers && _config.Servers.Any(s => s.ShowOnBar)),
            ["Cpu"] = (CpuWrap, _config.ShowCpu),
            ["Gpu"] = (GpuWrap, _config.ShowGpu && _lastHw.IsGpuAvailable),
            ["Ram"] = (RamWrap, _config.ShowRam),
            ["RecycleBin"] = (BinWrap, _config.ShowRecycleBin),
            ["Weather"] = (WeatherBarPanel, _config.Weather.Enabled)
        };

        BarItemsPanel.Children.Clear();
        var sepBrush = new SolidColorBrush(_isDark
            ? Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x26, 0x00, 0x00, 0x00));

        string? prevGroup = null;
        foreach (var key in _config.BlockOrder)
        {
            if (!map.TryGetValue(key, out var item) || !item.visible)
                continue;

            item.el.Visibility = Visibility.Visible;
            string group = key is "Cpu" or "Gpu" or "Ram" ? "hw" : key;

            if (prevGroup is not null)
            {
                if (prevGroup != group)
                {
                    BarItemsPanel.Children.Add(new System.Windows.Shapes.Rectangle
                    {
                        Width = 1,
                        Height = 14,
                        Fill = sepBrush,
                        Margin = new Thickness(8, 0, 8, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                else
                {
                    item.el.Margin = new Thickness(6, 0, 0, 0);
                }
            }
            else
            {
                item.el.Margin = new Thickness(0);
            }

            BarItemsPanel.Children.Add(item.el);
            prevGroup = group;
        }
    }

    public void ForceRefresh()
    {
        UpdateHardware();
        _ = UpdateServersAsync();
        _ = UpdateWeatherAsync(force: true);
    }

    private async Task UpdateWeatherAsync(bool force = false)
    {
        if (!_config.Weather.Enabled)
        {
            ApplyBlockLayout();
            return;
        }

        var wx = await WeatherService.GetWeatherAsync(
            _config.Weather.City,
            _config.Weather.RefreshMinutes,
            _config.Weather.AutoLocate,
            force);

        if (wx is null) return;

        if (string.IsNullOrWhiteSpace(_config.Weather.City) && !string.IsNullOrWhiteSpace(wx.CityDisplay))
        {
            _config.Weather.City = wx.CityDisplay;
            try { _config.Save(); } catch { }
        }

        WeatherBarGlyph.Text = wx.IconGlyph;
        WeatherBarTemp.Text = $"{(wx.TempC > 0 ? "+" : "")}{wx.TempC}°";
        WeatherBarCond.Text = wx.Condition;
        WeatherBarPanel.ToolTip = $"{wx.CityDisplay}: {(wx.TempC > 0 ? "+" : "")}{wx.TempC}° · {wx.Condition}";
        ApplyBlockLayout();
    }

    public void ToggleVisibility()
    {
        _userHidden = !_userHidden;
        if (_userHidden)
        {
            _flyout.Hide();
            Hide();
        }
        else
        {
            Show();
            AnchorToTaskbar();
        }
    }

    public void ToggleFlyout()
    {
        if (_flyout.IsVisible || _flyout.WasRecentlyDeactivated)
        {
            _flyout.Hide();
            return;
        }

        _flyout.UpdateData(_lastHw, _lastServers);
        _flyout.ShowAboveAnchor(new Rect(Left, Top, ActualWidth, ActualHeight));
    }

    private void UpdateHardware()
    {
        var hw = _hardware.Sample();
        _lastHw = hw;

        if (_isDark != hw.IsDarkTaskbar)
        {
            _isDark = hw.IsDarkTaskbar;
            ApplyTheme(_isDark);
        }

        var labelBrush = GetLabelBrush(_isDark);
        var valBrush = GetValueBrush(_isDark);

        CpuIcon.Stroke = hw.CpuTempC is double ctIcon ? GetTempIconBrush(ctIcon, _isDark) : labelBrush;
        CpuVal.Foreground = hw.CpuLoadPercent >= 90
            ? new SolidColorBrush(_isDark ? Color.FromRgb(0xE0, 0x8C, 0x85) : Color.FromRgb(0xC2, 0x5A, 0x52))
            : valBrush;
        CpuVal.Text = $"{hw.CpuLoadPercent:0}%";
        CpuWrap.Background = hw.CpuTempC is double ctBg ? GetTempPillBrush(ctBg, _isDark) : System.Windows.Media.Brushes.Transparent;

        if (_config.ShowCpuTemp && hw.CpuTempC is double ct)
        {
            CpuTemp.Visibility = Visibility.Visible;
            CpuTemp.Text = $"{ct:0}°";
            CpuTemp.Foreground = GetTempBrush(ct, _isDark);
        }
        else
        {
            CpuTemp.Visibility = Visibility.Collapsed;
        }

        if (hw.IsGpuAvailable && _config.ShowGpu)
        {
            GpuWrap.Visibility = Visibility.Visible;
            GpuIcon.Stroke = hw.GpuTempC is double gtIcon ? GetTempIconBrush(gtIcon, _isDark) : labelBrush;
            GpuVal.Text = hw.GpuLoadPercent is double gl ? $"{gl:0}%" : "--%";
            GpuVal.Foreground = (hw.GpuLoadPercent ?? 0) >= 90
                ? new SolidColorBrush(_isDark ? Color.FromRgb(0xE0, 0x8C, 0x85) : Color.FromRgb(0xC2, 0x5A, 0x52))
                : valBrush;
            GpuWrap.Background = hw.GpuTempC is double gtBg ? GetTempPillBrush(gtBg, _isDark) : System.Windows.Media.Brushes.Transparent;

            if (_config.ShowGpuTemp && hw.GpuTempC is double gt)
            {
                GpuTemp.Visibility = Visibility.Visible;
                GpuTemp.Text = $"{gt:0}°";
                GpuTemp.Foreground = GetTempBrush(gt, _isDark);
            }
            else
            {
                GpuTemp.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            GpuWrap.Visibility = Visibility.Collapsed;
        }

        RamIcon.Stroke = hw.RamLoadPercent >= 90
            ? new SolidColorBrush(_isDark ? Color.FromRgb(0xE0, 0x8C, 0x85) : Color.FromRgb(0xC2, 0x5A, 0x52))
            : hw.RamLoadPercent >= 80
                ? new SolidColorBrush(_isDark ? Color.FromRgb(0xD9, 0xC0, 0x89) : Color.FromRgb(0xA8, 0x7E, 0x35))
                : labelBrush;
        RamVal.Text = $"{hw.RamLoadPercent:0}%";
        RamVal.Foreground = hw.RamLoadPercent >= 90
            ? new SolidColorBrush(_isDark ? Color.FromRgb(0xE0, 0x8C, 0x85) : Color.FromRgb(0xC2, 0x5A, 0x52))
            : valBrush;
        RamWrap.Background = hw.RamLoadPercent >= 90
            ? new SolidColorBrush(Color.FromArgb(0x18, 0xE0, 0x8C, 0x85))
            : System.Windows.Media.Brushes.Transparent;

        if (_flyout.IsVisible)
            _flyout.UpdateData(_lastHw, _lastServers);

        // Query Recycle Bin every ~2nd hardware tick (~3s) to stay near zero overhead
        if (_binTickCounter++ % 2 == 0)
            UpdateRecycleBin();
    }

    private void UpdateRecycleBin()
    {
        var state = RecycleBinService.Query();
        _lastBin = state;

        BinEmptyItem.IsEnabled = !state.IsEmpty;
        if (state.IsEmpty)
        {
            BinCount.Visibility = Visibility.Collapsed;
            BinIcon.Stroke = GetLabelBrush(_isDark);
            BinWrap.ToolTip = "Корзина пуста";
        }
        else
        {
            BinCount.Visibility = Visibility.Visible;
            BinCount.Text = state.ItemCount > 99 ? "99+" : state.ItemCount.ToString();
            BinCount.Foreground = GetValueBrush(_isDark);
            BinIcon.Stroke = GetValueBrush(_isDark);
            BinWrap.ToolTip = $"Корзина: {state.ItemCount} · {state.FormatSize()}";
        }
    }

    private async Task UpdateServersAsync()
    {
        if (!_config.ShowServers || _config.Servers.Count == 0)
        {
            _lastServers = [];
            ApplyBlockLayout();
            return;
        }

        if (_serverCheckInFlight) return;
        _serverCheckInFlight = true;

        try
        {
            var results = await _pingService.CheckAllAsync(
                _config.Servers,
                Math.Clamp(_config.ServerTimeoutMs, 300, 10000),
                _serverCts.Token);

            _lastServers = results;
            RenderServersOnBar(results);

            if (_flyout.IsVisible)
                _flyout.UpdateData(_lastHw, _lastServers);
        }
        catch
        {
        }
        finally
        {
            _serverCheckInFlight = false;
        }
    }

    private void RenderServersOnBar(IReadOnlyList<ServerStatus> servers)
    {
        var visible = servers.Where(s => s.ShowOnBar).ToList();
        if (!_config.ShowServers || visible.Count == 0)
        {
            ApplyBlockLayout();
            return;
        }

        ServersPanel.Visibility = Visibility.Visible;
        ServersPanel.Children.Clear();

        var nameBrush = GetLabelBrush(_isDark);
        var valBrush = GetValueBrush(_isDark);

        for (int i = 0; i < visible.Count; i++)
        {
            var s = visible[i];
            var dotColor = !s.IsOnline || (s.LatencyMs ?? 0) >= 900
                ? Color.FromRgb(0xF0, 0x6A, 0x6A)
                : (s.LatencyMs ?? 0) >= 400
                    ? Color.FromRgb(0xF5, 0xB9, 0x42)
                    : Color.FromRgb(0x4C, 0xC3, 0x8A);

            var chip = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, i == visible.Count - 1 ? 0 : 10, 0)
            };

            chip.Children.Add(new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = new SolidColorBrush(dotColor),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 5, 0)
            });

            chip.Children.Add(new TextBlock
            {
                Text = s.Name,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = nameBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            });

            var latencyBlock = new TextBlock
            {
                Text = s.IsOnline ? $"{s.LatencyMs}ms" : "off",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = s.IsOnline ? valBrush : new SolidColorBrush(Color.FromRgb(0xF0, 0x6A, 0x6A)),
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 36,
                TextAlignment = TextAlignment.Right
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(latencyBlock, FontNumeralAlignment.Tabular);
            chip.Children.Add(latencyBlock);

            ServersPanel.Children.Add(chip);
        }
    }

    private void ApplyTheme(bool isDark)
    {
        ApplyBlockLayout();
        WeatherBarGlyph.Foreground = GetValueBrush(isDark);
        WeatherBarTemp.Foreground = GetValueBrush(isDark);
        WeatherBarCond.Foreground = GetLabelBrush(isDark);
        UpdateHoverBackground();
        RenderServersOnBar(_lastServers);
        UpdateRecycleBin();
    }

    private void UpdateHoverBackground()
    {
        if (_isHovered)
        {
            PillBorder.Background = new SolidColorBrush(_isDark
                ? Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x14, 0x00, 0x00, 0x00));
        }
        else
        {
            // Nearly transparent alpha keeps hit-testing alive over taskbar
            PillBorder.Background = new SolidColorBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00));
        }
    }

    private static Brush GetLabelBrush(bool isDark) => new SolidColorBrush(isDark
        ? Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)
        : Color.FromArgb(0x99, 0x1A, 0x1A, 0x1A));

    private static Brush GetValueBrush(bool isDark) => new SolidColorBrush(isDark
        ? Color.FromArgb(0xEE, 0xFF, 0xFF, 0xFF)
        : Color.FromArgb(0xEE, 0x1A, 0x1A, 0x1A));

    private static Brush GetTempBrush(double tempC, bool isDark)
    {
        if (tempC >= 82)
            return new SolidColorBrush(isDark ? Color.FromRgb(0xE0, 0x8C, 0x85) : Color.FromRgb(0xC2, 0x5A, 0x52));
        if (tempC >= 70)
            return new SolidColorBrush(isDark ? Color.FromRgb(0xD9, 0xC0, 0x89) : Color.FromRgb(0xA8, 0x7E, 0x35));
        return new SolidColorBrush(isDark
            ? Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0xB0, 0x1A, 0x1A, 0x1A));
    }

    private static Brush GetTempIconBrush(double tempC, bool isDark)
    {
        if (tempC >= 82)
            return new SolidColorBrush(isDark ? Color.FromRgb(0xE0, 0x8C, 0x85) : Color.FromRgb(0xC2, 0x5A, 0x52));
        if (tempC >= 70)
            return new SolidColorBrush(isDark ? Color.FromRgb(0xD9, 0xC0, 0x89) : Color.FromRgb(0xA8, 0x7E, 0x35));
        return GetLabelBrush(isDark);
    }

    private static Brush GetTempPillBrush(double tempC, bool isDark)
    {
        if (tempC >= 82)
            return new SolidColorBrush(isDark ? Color.FromArgb(0x1C, 0xE0, 0x8C, 0x85) : Color.FromArgb(0x18, 0xC2, 0x5A, 0x52));
        if (tempC >= 70)
            return new SolidColorBrush(isDark ? Color.FromArgb(0x12, 0xD9, 0xC0, 0x89) : Color.FromArgb(0x12, 0xA8, 0x7E, 0x35));
        return System.Windows.Media.Brushes.Transparent;
    }

    private void AnchorToTaskbar()
    {
        if (_userHidden) return;

        var taskbarHwnd = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (taskbarHwnd == IntPtr.Zero || !NativeMethods.IsWindowVisible(taskbarHwnd))
        {
            if (IsVisible) Hide();
            return;
        }

        if (_config.HideWhenFullscreen && IsForegroundFullscreen(taskbarHwnd))
        {
            _fullscreenTicks++;
            if (_fullscreenTicks >= 2 && IsVisible)
                Hide();
            return;
        }
        _fullscreenTicks = 0;

        if (!NativeMethods.GetWindowRect(taskbarHwnd, out var tbRect) || tbRect.Height <= 0)
            return;

        var myHwnd = new WindowInteropHelper(this).Handle;
        if (myHwnd == IntPtr.Zero) return;

        // Attach as owned window of Shell_TrayWnd so DWM always keeps BarPulse glued
        // above the taskbar even during Alt+Tab and taskbar clicks (zero flicker).
        if (_ownerTaskbarHwnd != taskbarHwnd)
        {
            NativeMethods.SetWindowLongPtr(myHwnd, NativeMethods.GWLP_HWNDPARENT, taskbarHwnd);
            _ownerTaskbarHwnd = taskbarHwnd;
            _lastTargetX = int.MinValue;
            _lastTargetY = int.MinValue;
        }

        uint dpi = NativeMethods.GetDpiForWindow(taskbarHwnd);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;

        double targetHeightDip = tbRect.Height / scale;
        if (Math.Abs(Height - targetHeightDip) > 0.5)
            Height = targetHeightDip;

        int offsetPx = (int)Math.Round(_config.LeftOffsetDip * scale);
        int targetX = tbRect.Left + offsetPx;
        int targetY = tbRect.Top;

        bool wasHidden = !IsVisible;
        if (wasHidden) Show();

        bool lostTopMost = (NativeMethods.GetWindowLongPtr(myHwnd, NativeMethods.GWL_EXSTYLE).ToInt64() & NativeMethods.WS_EX_TOPMOST) == 0;
        bool behindTaskbar = IsBehindWindow(myHwnd, taskbarHwnd);
        bool posChanged = targetX != _lastTargetX || targetY != _lastTargetY;

        if (posChanged || wasHidden || lostTopMost || behindTaskbar)
        {
            NativeMethods.SetWindowPos(
                myHwnd,
                NativeMethods.HWND_TOPMOST,
                targetX,
                targetY,
                0,
                0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
            _lastTargetX = targetX;
            _lastTargetY = targetY;
        }
    }

    private static bool IsBehindWindow(IntPtr myHwnd, IntPtr targetHwnd)
    {
        var cur = myHwnd;
        for (int i = 0; i < 24; i++)
        {
            cur = NativeMethods.GetWindow(cur, NativeMethods.GW_HWNDPREV);
            if (cur == IntPtr.Zero)
                return false;
            if (cur == targetHwnd)
                return true;
        }
        return false;
    }

    private static bool IsForegroundFullscreen(IntPtr taskbarHwnd)
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == taskbarHwnd) return false;

        var cls = new StringBuilder(64);
        NativeMethods.GetClassName(fg, cls, cls.Capacity);
        var className = cls.ToString();
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "MultitaskingViewFrame" or "XamlExplorerHostIslandWindow"
            or "ForegroundStaging" or "Windows.UI.Core.CoreWindow"
            or "TaskSwitcherWnd" or "TopLevelWindowForOverflowXamlIsland")
            return false;

        if (!NativeMethods.GetWindowRect(fg, out var fgRect))
            return false;

        var hMon = NativeMethods.MonitorFromWindow(taskbarHwnd, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(hMon, ref mi))
            return false;

        var m = mi.rcMonitor;
        return fgRect.Left <= m.Left && fgRect.Top <= m.Top &&
               fgRect.Right >= m.Right && fgRect.Bottom >= m.Bottom;
    }

    private void PillBorder_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isHovered = true;
        UpdateHoverBackground();
    }

    private void PillBorder_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isHovered = false;
        UpdateHoverBackground();
    }

    private void PillBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ToggleFlyout();
    }

    private void BinWrap_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        BinWrap.Background = new SolidColorBrush(_isDark
            ? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x18, 0x00, 0x00, 0x00));
    }

    private void BinWrap_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        BinWrap.Background = System.Windows.Media.Brushes.Transparent;
    }

    private void BinWrap_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        RecycleBinService.Open();
    }

    private void BinOpen_Click(object sender, RoutedEventArgs e) => RecycleBinService.Open();

    private void BinEmpty_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        RecycleBinService.EmptyWithConfirm(hwnd);
        UpdateRecycleBin();
    }

    private void MenuRefresh_Click(object sender, RoutedEventArgs e) => ForceRefresh();

    private void MenuSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!_flyout.IsVisible)
            ToggleFlyout();
        _flyout.OpenSettingsTab();
    }

    private void MenuTaskMgr_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void MenuAdmin_Click(object sender, RoutedEventArgs e) => App.RestartAsAdmin();

    private void MenuRestart_Click(object sender, RoutedEventArgs e) => App.RestartApp(asAdmin: IsAdmin);

    private void MenuExit_Click(object sender, RoutedEventArgs e) => System.Windows.Application.Current.Shutdown();

    protected override void OnClosed(EventArgs e)
    {
        _hwTimer.Stop();
        _serverTimer.Stop();
        _anchorTimer.Stop();
        _weatherTimer.Stop();
        _serverCts.Cancel();
        _serverCts.Dispose();
        _flyout.Close();
        _hardware.Dispose();
        base.OnClosed(e);
    }
}
