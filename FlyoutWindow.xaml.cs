using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Tasukuba.Models;
using Tasukuba.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;

namespace Tasukuba;

public partial class FlyoutWindow : Window
{
    private readonly Action _onRefreshRequested;
    private readonly Action<AppConfig>? _onConfigChanged;
    private AppConfig _appConfig = new();
    private LauncherConfig _launcherConfig = new();
    private bool _isDark = true;
    private bool _isClosingForDeactivate;
    private bool _suppressDeactivate;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private System.Windows.Point _dragStartPoint;
    private string? _draggedShortcutName;

    public bool WasRecentlyDeactivated =>
        (DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 280;

    public FlyoutWindow(Action onRefreshRequested, Action<AppConfig>? onConfigChanged = null)
    {
        InitializeComponent();
        _onRefreshRequested = onRefreshRequested;
        _onConfigChanged = onConfigChanged;
        FooterUserText.Text = Environment.UserName;
        var avatar = SystemInfoService.LoadUserAvatar();
        if (avatar is not null)
        {
            FooterAvatarCircle.Fill = new ImageBrush(avatar) { Stretch = Stretch.UniformToFill };
            FooterAvatarCircle.Visibility = Visibility.Visible;
            FooterFallbackDot.Visibility = Visibility.Collapsed;
        }
        SourceInitialized += (_, _) => ApplyWindowStyle(_isDark);
    }

    public void SetAppConfig(AppConfig config)
    {
        _appConfig = config;
        _launcherConfig = config.Launcher;
        ApplyMenuSizeAndStyle();
    }

    private void ApplyMenuSizeAndStyle()
    {
        Width = (_appConfig.MenuSize ?? "normal").ToLowerInvariant() switch
        {
            "compact" => 610,
            "large" => 780,
            _ => 680
        };
    }

    private int GetLayoutColumns() => (_appConfig.LayoutStyle ?? "grid2").ToLowerInvariant() switch
    {
        "grid3" => 3,
        "list" => 1,
        _ => 2
    };

    private void ApplyWindowStyle(bool isDark)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int darkVal = isDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));

        int round = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        int backdrop = NativeMethods.DWMSBT_TRANSIENTWINDOW;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
    }

    public void UpdateData(HardwareSnapshot hw, IReadOnlyList<ServerStatus> servers)
    {
        _isDark = hw.IsDarkTaskbar;
        ApplyWindowStyle(_isDark);

        if (_isDark)
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEC, 0x20, 0x20, 0x20));
            Foreground = new SolidColorBrush(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF));
            RootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
        }
        else
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0xF3, 0xF3, 0xF3));
            Foreground = new SolidColorBrush(Color.FromArgb(0xEE, 0x1A, 0x1A, 0x1A));
            RootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0x00, 0x00, 0x00));
        }

        UpdatedText.Text = DateTime.Now.ToString("HH:mm:ss");

        CpuNameText.Text = hw.CpuName;
        CpuLoadText.Text = $"{hw.CpuLoadPercent:0}%";
        CpuTempText.Text = hw.CpuTempC is double ct ? $"{ct:0}°" : "--°";
        CpuTempText.Foreground = GetTempBrush(hw.CpuTempC, _isDark);

        GpuNameText.Text = hw.GpuName;
        GpuLoadText.Text = hw.GpuLoadPercent is double gl ? $"{gl:0}%" : "--%";
        GpuTempText.Text = hw.GpuTempC is double gt ? $"{gt:0}°" : "--°";
        GpuTempText.Foreground = GetTempBrush(hw.GpuTempC, _isDark);

        RamLoadText.Text = $"{hw.RamLoadPercent:0}%";
        RamDetailText.Text = $"{hw.RamUsedGb:0.0} / {hw.RamTotalGb:0.0} ГБ";

        AdminHintBorder.Visibility = !hw.IsAdmin && !hw.IsCpuTempAvailable
            ? Visibility.Visible
            : Visibility.Collapsed;

        ServersListPanel.Children.Clear();
        if (!_appConfig.ShowServers || servers.Count == 0)
        {
            SidebarServersSection.Visibility = Visibility.Collapsed;
            return;
        }
        SidebarServersSection.Visibility = Visibility.Visible;

        for (int i = 0; i < servers.Count; i++)
        {
            var s = servers[i];
            var row = new Grid { Margin = new Thickness(0, i == 0 ? 1 : 6, 0, i == servers.Count - 1 ? 1 : 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dotColor = !s.IsOnline || (s.LatencyMs ?? 0) >= 900
                ? Color.FromRgb(0xF0, 0x6A, 0x6A)
                : (s.LatencyMs ?? 0) >= 400
                    ? Color.FromRgb(0xF5, 0xB9, 0x42)
                    : Color.FromRgb(0x4C, 0xC3, 0x8A);

            var dot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(dotColor),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(dot, 0);

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = s.Name,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            });
            info.Children.Add(new TextBlock
            {
                Text = s.Method,
                FontSize = 9.5,
                Foreground = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF))
            });
            Grid.SetColumn(info, 1);

            var right = new StackPanel
            {
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            right.Children.Add(new TextBlock
            {
                Text = s.IsOnline ? $"{s.LatencyMs} ms" : "Offline",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(dotColor),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right
            });
            right.Children.Add(new TextBlock
            {
                Text = s.CheckedAt.ToString("HH:mm:ss"),
                FontSize = 9,
                Foreground = new SolidColorBrush(Color.FromArgb(0x68, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right
            });
            Grid.SetColumn(right, 2);

            row.Children.Add(dot);
            row.Children.Add(info);
            row.Children.Add(right);
            ServersListPanel.Children.Add(row);
        }
    }

    private void PopulateLauncher()
    {
        ApplyMenuSizeAndStyle();

        bool hasGoogle = !string.IsNullOrWhiteSpace(_launcherConfig.GoogleDrivePath) &&
                         System.IO.Directory.Exists(LauncherService.ResolvePath(_launcherConfig.GoogleDrivePath));
        bool hasProton = !string.IsNullOrWhiteSpace(_launcherConfig.ProtonDrivePath) &&
                         System.IO.Directory.Exists(LauncherService.ResolvePath(_launcherConfig.ProtonDrivePath));
        bool hasDev = !string.IsNullOrWhiteSpace(_launcherConfig.DevPath) &&
                      System.IO.Directory.Exists(LauncherService.ResolvePath(_launcherConfig.DevPath));

        BtnGoogleDrive.Visibility = hasGoogle ? Visibility.Visible : Visibility.Collapsed;
        BtnProtonDrive.Visibility = hasProton ? Visibility.Visible : Visibility.Collapsed;
        BtnDevFolder.Visibility = hasDev ? Visibility.Visible : Visibility.Collapsed;
        QuickFoldersGrid.Visibility = (hasGoogle || hasProton || hasDev) ? Visibility.Visible : Visibility.Collapsed;

        PopulateShortcuts();
        PopulateProjects();
    }

    private void PopulateShortcuts()
    {
        ShortcutsGrid.Children.Clear();
        var items = LauncherService.LoadShortcuts(_launcherConfig);

        if (items.Count == 0)
        {
            ShortcutsGrid.Columns = 1;
            ShortcutsGrid.Children.Add(new TextBlock
            {
                Text = "Ярлыков пока нет — перетащите файл сюда или нажмите «+ Добавить…»",
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)),
                Margin = new Thickness(6, 6, 6, 6),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        ShortcutsGrid.Columns = GetLayoutColumns();
        var currentNames = items.Select(x => x.Name).ToList();

        foreach (var item in items)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(1),
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                AllowDrop = true,
                ToolTip = $"{item.Name}\nЛКМ — запуск · перетащите для сортировки · ПКМ — меню"
            };

            var menu = new System.Windows.Controls.ContextMenu();
            var openItem = new System.Windows.Controls.MenuItem { Header = "Открыть" };
            openItem.Click += (_, _) => { Hide(); LauncherService.Launch(item.FullPath); };
            var revealItem = new System.Windows.Controls.MenuItem { Header = "Расположение файла" };
            revealItem.Click += (_, _) => { Hide(); LauncherService.RevealInExplorer(item.FullPath); };
            var delItem = new System.Windows.Controls.MenuItem { Header = "Удалить ярлык" };
            delItem.Click += (_, _) =>
            {
                LauncherService.RemoveShortcut(item.FullPath);
                _launcherConfig.ShortcutOrder.RemoveAll(n => string.Equals(n, item.Name, StringComparison.OrdinalIgnoreCase));
                try { _appConfig.Save(); } catch { }
                PopulateShortcuts();
            };
            menu.Items.Add(openItem);
            menu.Items.Add(revealItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(delItem);
            row.ContextMenu = menu;

            row.MouseEnter += (_, _) => row.Background = new SolidColorBrush(_isDark
                ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x14, 0x00, 0x00, 0x00));
            row.MouseLeave += (_, _) => row.Background = System.Windows.Media.Brushes.Transparent;

            row.PreviewMouseLeftButtonDown += (_, e) =>
            {
                _dragStartPoint = e.GetPosition(null);
                _draggedShortcutName = item.Name;
            };
            row.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || string.IsNullOrEmpty(_draggedShortcutName))
                    return;

                var diff = _dragStartPoint - e.GetPosition(null);
                if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
                {
                    var nameToDrag = _draggedShortcutName;
                    _draggedShortcutName = null;
                    DragDrop.DoDragDrop(row, nameToDrag, System.Windows.DragDropEffects.Move);
                }
            };
            row.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(typeof(string))
                    ? System.Windows.DragDropEffects.Move
                    : System.Windows.DragDropEffects.None;
                e.Handled = true;
            };
            row.Drop += (_, e) =>
            {
                if (e.Data.GetData(typeof(string)) is string draggedName &&
                    !string.Equals(draggedName, item.Name, StringComparison.OrdinalIgnoreCase))
                {
                    ReorderShortcut(currentNames, draggedName, item.Name);
                }
            };
            row.MouseLeftButtonUp += (_, _) =>
            {
                _draggedShortcutName = null;
                Hide();
                LauncherService.Launch(item.FullPath);
            };

            var stack = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (item.Icon is not null)
            {
                var img = new Image
                {
                    Source = item.Icon,
                    Width = 17,
                    Height = 17,
                    Margin = new Thickness(0, 0, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                stack.Children.Add(img);
            }
            stack.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            row.Child = stack;
            ShortcutsGrid.Children.Add(row);
        }
    }

    private void ReorderShortcut(List<string> currentNames, string draggedName, string targetName)
    {
        var order = new List<string>(currentNames);
        int fromIdx = order.FindIndex(n => string.Equals(n, draggedName, StringComparison.OrdinalIgnoreCase));
        int toIdx = order.FindIndex(n => string.Equals(n, targetName, StringComparison.OrdinalIgnoreCase));
        if (fromIdx < 0 || toIdx < 0 || fromIdx == toIdx) return;

        var moved = order[fromIdx];
        order.RemoveAt(fromIdx);
        order.Insert(toIdx, moved);

        _launcherConfig.ShortcutOrder = order;
        try { _appConfig.Save(); } catch { }
        PopulateShortcuts();
    }

    private void PopulateProjects()
    {
        ProjectsGrid.Children.Clear();
        var projects = LauncherService.LoadProjects(_launcherConfig);
        if (projects.Count == 0)
        {
            ProjectsSection.Visibility = Visibility.Collapsed;
            return;
        }

        ProjectsSection.Visibility = Visibility.Visible;
        ProjectsGrid.Columns = GetLayoutColumns();
        ProjectsCountText.Text = projects.Count.ToString();

        foreach (var proj in projects)
        {
            var cell = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(1),
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"{proj.FullPath}\nЛКМ — открыть папку\nПКМ — меню"
            };

            var menu = new System.Windows.Controls.ContextMenu();
            var openItem = new System.Windows.Controls.MenuItem { Header = "Открыть папку" };
            openItem.Click += (_, _) => { Hide(); LauncherService.Launch(proj.FullPath); };
            var termItem = new System.Windows.Controls.MenuItem { Header = "Открыть в терминале" };
            termItem.Click += (_, _) => { Hide(); LauncherService.OpenInTerminal(proj.FullPath); };
            menu.Items.Add(openItem);
            menu.Items.Add(termItem);
            cell.ContextMenu = menu;

            cell.MouseEnter += (_, _) => cell.Background = new SolidColorBrush(_isDark
                ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x14, 0x00, 0x00, 0x00));
            cell.MouseLeave += (_, _) => cell.Background = System.Windows.Media.Brushes.Transparent;
            cell.MouseLeftButtonUp += (_, _) =>
            {
                Hide();
                LauncherService.Launch(proj.FullPath);
            };

            var stack = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (proj.Icon is not null)
            {
                var img = new Image
                {
                    Source = proj.Icon,
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                stack.Children.Add(img);
            }
            else
            {
                stack.Children.Add(new Path
                {
                    Width = 13,
                    Height = 13,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(1, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Stroke = new SolidColorBrush(_isDark
                        ? Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)
                        : Color.FromArgb(0x70, 0x00, 0x00, 0x00)),
                    StrokeThickness = 1.15,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Data = Geometry.Parse("M1.5,3 L5,3 L6.2,4.5 L12.5,4.5 L12.5,10.5 L1.5,10.5 Z")
                });
            }

            stack.Children.Add(new TextBlock
            {
                Text = proj.Name,
                FontSize = 11,
                Foreground = new SolidColorBrush(_isDark
                    ? Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)
                    : Color.FromArgb(0xE0, 0x1A, 0x1A, 0x1A)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            cell.Child = stack;
            ProjectsGrid.Children.Add(cell);
        }
    }

    private static Brush GetTempBrush(double? temp, bool isDark)
    {
        if (temp is null)
            return new SolidColorBrush(isDark ? Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x70, 0x00, 0x00, 0x00));
        if (temp >= 82)
            return new SolidColorBrush(isDark ? Color.FromRgb(0xE0, 0x8C, 0x85) : Color.FromRgb(0xC2, 0x5A, 0x52));
        if (temp >= 70)
            return new SolidColorBrush(isDark ? Color.FromRgb(0xD9, 0xC0, 0x89) : Color.FromRgb(0xA8, 0x7E, 0x35));
        return new SolidColorBrush(isDark ? Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xD8, 0x1A, 0x1A, 0x1A));
    }

    public void ShowAboveAnchor(Rect anchorDip)
    {
        PopulateLauncher();
        PopulateSystemInfo();
        _isClosingForDeactivate = false;

        // Measure RootBorder before first Show() so ActualHeight is known without calling Window.Measure.
        RootBorder.Measure(new System.Windows.Size(Width, double.PositiveInfinity));
        double estHeight = RootBorder.DesiredSize.Height > 0 ? RootBorder.DesiredSize.Height : 440;

        Left = Math.Max(8, anchorDip.Left);
        Top = Math.Max(8, anchorDip.Top - estHeight - 8);

        Show();
        UpdateLayout();

        if (ActualHeight > 0)
            Top = Math.Max(8, anchorDip.Top - ActualHeight - 8);

        Activate();
        _ = RefreshPublicIpAsync();
        _ = RefreshWeatherAsync();
    }

    private async Task RefreshWeatherAsync(bool force = false)
    {
        if (!_appConfig.Weather.Enabled)
        {
            WeatherCard.Visibility = Visibility.Collapsed;
            return;
        }

        WeatherCard.Visibility = Visibility.Visible;
        if (WeatherService.Cached is not null && !force)
            RenderWeather(WeatherService.Cached);

        var wx = await WeatherService.GetWeatherAsync(
            _appConfig.Weather.City,
            _appConfig.Weather.RefreshMinutes,
            _appConfig.Weather.AutoLocate,
            force);

        if (wx is not null && IsVisible)
            RenderWeather(wx);
        else if (wx is null && IsVisible)
        {
            WeatherCityText.Text = _appConfig.Weather.City;
            WeatherTempText.Text = "—";
            WeatherSubText.Text = "Не удалось загрузить";
        }
    }

    private void RenderWeather(WeatherSnapshot wx)
    {
        WeatherCityText.Text = wx.CityDisplay;
        WeatherGlyphText.Text = wx.IconGlyph;
        WeatherTempText.Text = $"{(wx.TempC > 0 ? "+" : "")}{wx.TempC}°";
        WeatherSubText.Text = $"{wx.Condition} · ощущ. {(wx.ApparentTempC > 0 ? "+" : "")}{wx.ApparentTempC}° · {wx.WindKmh} км/ч";

        WeatherDaysGrid.Children.Clear();
        foreach (var d in wx.Forecast)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 1, 0, 0) };
            sp.Children.Add(new TextBlock
            {
                Text = d.DayLabel,
                FontSize = 9.5,
                Foreground = new SolidColorBrush(Color.FromArgb(0x78, 0xFF, 0xFF, 0xFF))
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"{d.TempMinC}° / {d.TempMaxC}°",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF))
            });
            WeatherDaysGrid.Children.Add(sp);
        }
    }

    private void WeatherCity_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        WeatherCityDisplay.Visibility = Visibility.Collapsed;
        WeatherCityBox.Text = _appConfig.Weather.City;
        WeatherCityBox.Visibility = Visibility.Visible;
        WeatherCityBox.Focus();
        WeatherCityBox.SelectAll();
    }

    private async void WeatherCityBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await CommitCityChangeAsync();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            WeatherCityBox.Visibility = Visibility.Collapsed;
            WeatherCityDisplay.Visibility = Visibility.Visible;
        }
    }

    private async void WeatherCityBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (WeatherCityBox.Visibility == Visibility.Visible)
            await CommitCityChangeAsync();
    }

    private async Task CommitCityChangeAsync()
    {
        var newCity = WeatherCityBox.Text.Trim();
        WeatherCityBox.Visibility = Visibility.Collapsed;
        WeatherCityDisplay.Visibility = Visibility.Visible;

        if (string.IsNullOrWhiteSpace(newCity) ||
            string.Equals(newCity, _appConfig.Weather.City, StringComparison.OrdinalIgnoreCase))
            return;

        _appConfig.Weather.City = newCity;
        try { _appConfig.Save(); } catch { }
        WeatherSubText.Text = "Поиск города…";
        await RefreshWeatherAsync(force: true);
    }

    private string _rawLocalIp = "—";
    private string _rawPublicIp = "—";

    private void PopulateSystemInfo()
    {
        var info = SystemInfoService.GetSnapshot();
        _rawLocalIp = info.LocalIp;
        _rawPublicIp = info.PublicIp;

        LocalIpText.Text = info.LocalIp;
        PublicIpText.Text = info.PublicIp;
        UptimeText.Text = SystemInfoService.FormatUptime(info.Uptime);
        HostNameText.Text = info.HostName;
        OsBuildText.Text = info.OsBuild;

        DisksPanel.Children.Clear();
        foreach (var d in info.Disks)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 2) };
            g.Children.Add(new TextBlock
            {
                Text = d.Label,
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF))
            });
            g.Children.Add(new TextBlock
            {
                Text = $"{d.FreeGb:0} / {d.TotalGb:0} ГБ свободно",
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right
            });
            DisksPanel.Children.Add(g);
        }
    }

    private async Task RefreshPublicIpAsync(bool force = false)
    {
        var ip = await SystemInfoService.RefreshPublicIpAsync(force);
        _rawPublicIp = ip;
        if (IsVisible)
            PublicIpText.Text = ip;
    }

    private void LocalIp_Click(object sender, MouseButtonEventArgs e)
    {
        CopyWithHint(LocalIpText, _rawLocalIp);
    }

    private void PublicIp_Click(object sender, MouseButtonEventArgs e)
    {
        CopyWithHint(PublicIpText, _rawPublicIp);
    }

    private static async void CopyWithHint(TextBlock target, string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value is "—" or "…" or "офлайн")
            return;

        try
        {
            System.Windows.Clipboard.SetText(value);
            var orig = target.Text;
            target.Text = "Скопировано";
            await Task.Delay(1100);
            target.Text = orig;
        }
        catch
        {
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_suppressDeactivate || _isClosingForDeactivate) return;
        _isClosingForDeactivate = true;
        _lastDeactivatedUtc = DateTime.UtcNow;
        Hide();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Hide();
    }

    private void OpenConfig_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        App.OpenConfigFile();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _onRefreshRequested();
        _ = RefreshPublicIpAsync(force: true);
        _ = RefreshWeatherAsync(force: true);
    }

    private void TaskMgr_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { }
    }

    private void AdminTerminal_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "wt.exe",
                Verb = "runas",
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
                    Verb = "runas",
                    UseShellExecute = true
                });
            }
            catch
            {
            }
        }
    }

    private void WinSettings_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        try { Process.Start(new ProcessStartInfo("ms-settings:") { UseShellExecute = true }); } catch { }
    }

    public void OpenSettingsTab()
    {
        PopulateSettingsUi();
        LauncherPane.Visibility = Visibility.Collapsed;
        SettingsPane.Visibility = Visibility.Visible;
    }

    private void ToggleSettings_Click(object sender, RoutedEventArgs e)
    {
        bool showSettings = SettingsPane.Visibility != Visibility.Visible;
        if (showSettings)
        {
            PopulateSettingsUi();
            LauncherPane.Visibility = Visibility.Collapsed;
            SettingsPane.Visibility = Visibility.Visible;
        }
        else
        {
            SettingsPane.Visibility = Visibility.Collapsed;
            LauncherPane.Visibility = Visibility.Visible;
        }
    }

    private void PopulateSettingsUi()
    {
        ChkAutostart.IsChecked = App.IsAutostartEnabled();
        ChkHideFullscreen.IsChecked = _appConfig.HideWhenFullscreen;
        ChkAutoLocate.IsChecked = _appConfig.Weather.AutoLocate;
        ChkShowCpuTemp.IsChecked = _appConfig.ShowCpuTemp;
        ChkShowGpuTemp.IsChecked = _appConfig.ShowGpuTemp;

        TxtWeatherCity.Text = _appConfig.Weather.City;
        TxtLeftOffset.Text = _appConfig.LeftOffsetDip.ToString("0");
        SelectComboByTag(CmbMenuSize, _appConfig.MenuSize);
        SelectComboByTag(CmbLayoutStyle, _appConfig.LayoutStyle);
        SelectComboByTag(CmbHwInterval, _appConfig.HardwareIntervalMs.ToString());
        SelectComboByTag(CmbWeatherRefresh, _appConfig.Weather.RefreshMinutes.ToString());
        SelectComboByTag(CmbServerInterval, _appConfig.ServerIntervalSeconds.ToString());
        SelectComboByTag(CmbServerTimeout, _appConfig.ServerTimeoutMs.ToString());

        TxtGooglePath.Text = _appConfig.Launcher.GoogleDrivePath;
        TxtProtonPath.Text = _appConfig.Launcher.ProtonDrivePath;
        TxtDevPath.Text = _appConfig.Launcher.DevPath;

        RebuildSettingsBlocksList();
        RebuildSettingsServersList();
        RebuildShortcutFoldersList();
    }

    private void RebuildSettingsBlocksList()
    {
        AppConfig.NormalizeBlockOrder(_appConfig);
        SettingsBlocksList.Children.Clear();

        for (int i = 0; i < _appConfig.BlockOrder.Count; i++)
        {
            int idx = i;
            string key = _appConfig.BlockOrder[i];
            string label = key switch
            {
                "Servers" => "Серверы (пинг)",
                "Cpu" => "CPU (процессор)",
                "Gpu" => "GPU (видеокарта)",
                "Ram" => "RAM (память)",
                "RecycleBin" => "Корзина",
                "Weather" => "Погода",
                _ => key
            };

            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var chk = new System.Windows.Controls.CheckBox
            {
                Content = label,
                IsChecked = GetBlockVisible(key),
                Foreground = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            chk.Click += (_, _) =>
            {
                SetBlockVisible(key, chk.IsChecked == true);
                SaveAndApplyConfig();
            };
            Grid.SetColumn(chk, 0);

            var upBtn = new System.Windows.Controls.Button
            {
                Content = "↑",
                Width = 22,
                Height = 20,
                Padding = new Thickness(0),
                IsEnabled = idx > 0,
                Style = (Style)FindResource("ActionBtn"),
                Margin = new Thickness(4, 0, 3, 0)
            };
            upBtn.Click += (_, _) => MoveBlock(idx, -1);
            Grid.SetColumn(upBtn, 1);

            var downBtn = new System.Windows.Controls.Button
            {
                Content = "↓",
                Width = 22,
                Height = 20,
                Padding = new Thickness(0),
                IsEnabled = idx < _appConfig.BlockOrder.Count - 1,
                Style = (Style)FindResource("ActionBtn")
            };
            downBtn.Click += (_, _) => MoveBlock(idx, +1);
            Grid.SetColumn(downBtn, 2);

            row.Children.Add(chk);
            row.Children.Add(upBtn);
            row.Children.Add(downBtn);
            SettingsBlocksList.Children.Add(row);
        }
    }

    private bool GetBlockVisible(string key) => key switch
    {
        "Servers" => _appConfig.ShowServers,
        "Cpu" => _appConfig.ShowCpu,
        "Gpu" => _appConfig.ShowGpu,
        "Ram" => _appConfig.ShowRam,
        "RecycleBin" => _appConfig.ShowRecycleBin,
        "Weather" => _appConfig.Weather.Enabled,
        _ => true
    };

    private void SetBlockVisible(string key, bool val)
    {
        switch (key)
        {
            case "Servers": _appConfig.ShowServers = val; break;
            case "Cpu": _appConfig.ShowCpu = val; break;
            case "Gpu": _appConfig.ShowGpu = val; break;
            case "Ram": _appConfig.ShowRam = val; break;
            case "RecycleBin": _appConfig.ShowRecycleBin = val; break;
            case "Weather": _appConfig.Weather.Enabled = val; break;
        }
    }

    private void MoveBlock(int index, int delta)
    {
        int target = index + delta;
        if (target < 0 || target >= _appConfig.BlockOrder.Count) return;
        (_appConfig.BlockOrder[index], _appConfig.BlockOrder[target]) =
            (_appConfig.BlockOrder[target], _appConfig.BlockOrder[index]);
        RebuildSettingsBlocksList();
        SaveAndApplyConfig();
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox cmb, string tag)
    {
        foreach (var item in cmb.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                cmb.SelectedItem = item;
                return;
            }
        }
        if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;
    }

    private static int GetSelectedTagInt(System.Windows.Controls.ComboBox cmb, int fallback)
    {
        if (cmb.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int val))
            return val;
        return fallback;
    }

    private void RebuildSettingsServersList()
    {
        SettingsServersList.Children.Clear();
        foreach (var srv in _appConfig.Servers.ToList())
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new TextBlock
            {
                Text = $"{srv.Name} · {srv.Host} ({srv.Mode})",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(0xDD, 0xFF, 0xFF, 0xFF)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(info, 0);

            var barChk = new System.Windows.Controls.CheckBox
            {
                Content = "Панель",
                IsChecked = srv.ShowOnBar,
                Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)),
                FontSize = 10,
                Margin = new Thickness(6, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            barChk.Click += (_, _) =>
            {
                srv.ShowOnBar = barChk.IsChecked == true;
                SaveAndApplyConfig();
            };
            Grid.SetColumn(barChk, 1);

            var delBtn = new System.Windows.Controls.Button
            {
                Content = "×",
                Width = 22,
                Height = 20,
                Padding = new Thickness(0),
                Style = (Style)FindResource("ActionBtn"),
                ToolTip = "Удалить сервер"
            };
            delBtn.Click += (_, _) =>
            {
                _appConfig.Servers.Remove(srv);
                RebuildSettingsServersList();
                SaveAndApplyConfig();
            };
            Grid.SetColumn(delBtn, 2);

            row.Children.Add(info);
            row.Children.Add(barChk);
            row.Children.Add(delBtn);
            SettingsServersList.Children.Add(row);
        }
    }

    private void RebuildShortcutFoldersList()
    {
        SettingsShortcutFoldersList.Children.Clear();
        foreach (var dir in _appConfig.Launcher.ShortcutFolders.ToList())
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = dir,
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var delBtn = new System.Windows.Controls.Button
            {
                Content = "×",
                Width = 22,
                Height = 20,
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(0),
                Style = (Style)FindResource("ActionBtn")
            };
            delBtn.Click += (_, _) =>
            {
                _appConfig.Launcher.ShortcutFolders.Remove(dir);
                RebuildShortcutFoldersList();
                SaveAndApplyConfig();
            };
            Grid.SetColumn(delBtn, 1);
            row.Children.Add(delBtn);
            SettingsShortcutFoldersList.Children.Add(row);
        }
    }

    private void SettingsTab_Changed(object sender, RoutedEventArgs e)
    {
        if (SettingsGeneralTab is null || SettingsBlocksTab is null || SettingsServersTab is null || SettingsPathsTab is null)
            return;

        SettingsGeneralTab.Visibility = TabGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsBlocksTab.Visibility = TabBlocks.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsServersTab.Visibility = TabServers.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPathsTab.Visibility = TabPaths.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CloseSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsPane.Visibility = Visibility.Collapsed;
        LauncherPane.Visibility = Visibility.Visible;
    }

    private void SettingChanged_Click(object sender, RoutedEventArgs e)
    {
        App.SetAutostart(ChkAutostart.IsChecked == true);
        _appConfig.HideWhenFullscreen = ChkHideFullscreen.IsChecked == true;
        _appConfig.Weather.AutoLocate = ChkAutoLocate.IsChecked == true;
        _appConfig.ShowCpuTemp = ChkShowCpuTemp.IsChecked == true;
        _appConfig.ShowGpuTemp = ChkShowGpuTemp.IsChecked == true;
        SaveAndApplyConfig();
    }

    private async void DetectCity_Click(object sender, RoutedEventArgs e)
    {
        var detected = await WeatherService.DetectCityAsync();
        if (!string.IsNullOrWhiteSpace(detected))
        {
            TxtWeatherCity.Text = detected;
            _appConfig.Weather.City = detected;
            SaveAndApplyConfig();
        }
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        App.SetAutostart(ChkAutostart.IsChecked == true);
        _appConfig.HideWhenFullscreen = ChkHideFullscreen.IsChecked == true;
        _appConfig.Weather.AutoLocate = ChkAutoLocate.IsChecked == true;
        _appConfig.ShowCpuTemp = ChkShowCpuTemp.IsChecked == true;
        _appConfig.ShowGpuTemp = ChkShowGpuTemp.IsChecked == true;

        _appConfig.Weather.City = TxtWeatherCity.Text.Trim();
        _appConfig.MenuSize = (CmbMenuSize.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "normal";
        _appConfig.LayoutStyle = (CmbLayoutStyle.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "grid2";

        if (double.TryParse(TxtLeftOffset.Text.Trim(), out double offset))
            _appConfig.LeftOffsetDip = Math.Clamp(offset, 0, 800);

        _appConfig.HardwareIntervalMs = GetSelectedTagInt(CmbHwInterval, _appConfig.HardwareIntervalMs);
        _appConfig.Weather.RefreshMinutes = GetSelectedTagInt(CmbWeatherRefresh, _appConfig.Weather.RefreshMinutes);
        _appConfig.ServerIntervalSeconds = GetSelectedTagInt(CmbServerInterval, _appConfig.ServerIntervalSeconds);
        _appConfig.ServerTimeoutMs = GetSelectedTagInt(CmbServerTimeout, _appConfig.ServerTimeoutMs);

        _appConfig.Launcher.GoogleDrivePath = TxtGooglePath.Text.Trim();
        _appConfig.Launcher.ProtonDrivePath = TxtProtonPath.Text.Trim();
        _appConfig.Launcher.DevPath = TxtDevPath.Text.Trim();

        SaveAndApplyConfig();
        PopulateLauncher();
        SettingsPane.Visibility = Visibility.Collapsed;
        LauncherPane.Visibility = Visibility.Visible;
    }

    private void AddShortcutFile_Click(object sender, RoutedEventArgs e)
    {
        _suppressDeactivate = true;
        Topmost = false;
        try
        {
            using var dlg = new System.Windows.Forms.OpenFileDialog
            {
                Title = "Добавить программу или ярлык в Tasukuba",
                Filter = "Программы и ярлыки|*.exe;*.lnk;*.url;*.cmd;*.bat|Все файлы|*.*",
                Multiselect = true,
                DereferenceLinks = false
            };

            var owner = new System.Windows.Forms.NativeWindow();
            owner.AssignHandle(new WindowInteropHelper(this).Handle);
            try
            {
                if (dlg.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK)
                {
                    var targetDir = _launcherConfig.ShortcutFolders.FirstOrDefault() ?? LauncherService.TasukubaShortcutsDir;
                    bool added = false;
                    foreach (var f in dlg.FileNames)
                    {
                        if (LauncherService.AddShortcutFromPath(f, targetDir))
                            added = true;
                    }
                    if (added)
                        PopulateShortcuts();
                }
            }
            finally
            {
                owner.ReleaseHandle();
            }
        }
        finally
        {
            Topmost = true;
            _suppressDeactivate = false;
            Activate();
        }
    }

    private void SaveAndApplyConfig()
    {
        try { _appConfig.Save(); } catch { }
        _onConfigChanged?.Invoke(_appConfig);
        _ = RefreshWeatherAsync(force: true);
    }

    private void AddServer_Click(object sender, RoutedEventArgs e)
    {
        var name = TxtNewSrvName.Text.Trim();
        var host = TxtNewSrvHost.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(host))
            return;

        string mode = (CmbNewSrvMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "auto";
        int port = int.TryParse(TxtNewSrvPort.Text.Trim(), out int p) && p is > 0 and <= 65535 ? p : 443;
        var url = TxtNewSrvUrl.Text.Trim();

        _appConfig.Servers.Add(new ServerEntry
        {
            Name = name,
            Host = host,
            Mode = mode,
            Url = string.IsNullOrWhiteSpace(url) ? null : url,
            TcpPort = port,
            ShowOnBar = true
        });

        TxtNewSrvName.Clear();
        TxtNewSrvHost.Clear();
        TxtNewSrvUrl.Clear();
        RebuildSettingsServersList();
        SaveAndApplyConfig();
    }

    private string? PickFolder(string initialPath)
    {
        _suppressDeactivate = true;
        try
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                InitialDirectory = LauncherService.ResolvePath(initialPath)
            };
            return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
        }
        finally
        {
            _suppressDeactivate = false;
            Activate();
        }
    }

    private void BrowseGoogle_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder(TxtGooglePath.Text) is string p) TxtGooglePath.Text = p;
    }

    private void BrowseProton_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder(TxtProtonPath.Text) is string p) TxtProtonPath.Text = p;
    }

    private void BrowseDev_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder(TxtDevPath.Text) is string p) TxtDevPath.Text = p;
    }

    private void AddShortcutFolder_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder(LauncherService.TasukubaShortcutsDir) is string p &&
            !_appConfig.Launcher.ShortcutFolders.Contains(p, StringComparer.OrdinalIgnoreCase))
        {
            _appConfig.Launcher.ShortcutFolders.Add(p);
            RebuildShortcutFoldersList();
            SaveAndApplyConfig();
        }
    }

    private void OpenInstallDir_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        var dir = AppContext.BaseDirectory;
        try { Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true }); } catch { }
    }

    private void PowerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PowerMenu is null) return;
        PowerMenu.PlacementTarget = PowerBtn;
        PowerMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        PowerMenu.IsOpen = true;
    }

    private void PowerSleep_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        System.Windows.Forms.Application.SetSuspendState(
            System.Windows.Forms.PowerState.Suspend, false, false);
    }

    private void PowerLock_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        NativeMethods.LockWorkStation();
    }

    private void PowerRestart_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        try { Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
    }

    private void PowerShutdown_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        try { Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
    }

    private void AdminRestart_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        App.RestartAsAdmin();
    }

    private void GoogleDrive_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        LauncherService.Launch(LauncherService.ResolvePath(_launcherConfig.GoogleDrivePath, @"G:\My Drive"));
    }

    private void ProtonDrive_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        LauncherService.Launch(LauncherService.ResolvePath(_launcherConfig.ProtonDrivePath, @"%USERPROFILE%\Proton Drive"));
    }

    private void DevFolder_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        LauncherService.Launch(LauncherService.ResolvePath(_launcherConfig.DevPath));
    }

    private void OpenShortcutsDir_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        LauncherService.EnsureShortcutsFolder();
        LauncherService.Launch(LauncherService.TasukubaShortcutsDir);
    }
}
