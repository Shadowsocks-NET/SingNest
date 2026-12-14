using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SingboxGui.Services;
using SingboxGui.UiKit;
using SingboxGui.Views.Pages;

namespace SingboxGui.Views;

public class MainWindow : Window
{
    private static readonly (string key, string icon, string zh, string en)[] NavItems =
    {
        ("home", "home", "概览", "Overview"),
        ("profiles", "layers", "配置", "Profiles"),
        ("subscriptions", "globe", "订阅", "Subscriptions"),
        ("rulesets", "rules", "规则集", "Rule sets"),
        ("settings", "settings", "设置", "Settings")
    };

    private readonly AppServices _app;
    private ContentControl _content = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private StackPanel _navPanel = new() { Spacing = 3 };
    private StackPanel _statusHost = new() { Spacing = 4 };
    private Control? _current;
    private string _currentKey = "home";
    private TrayIcon? _tray;
    private bool _reallyClose;
    private bool _suppressProxy;

    public MainWindow(AppServices app)
    {
        _app = app;
        Title = AppServices.DisplayName;
        Width = 1220;
        Height = 800;
        MinWidth = 860;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Palette.Bg;
        FontFamily = UiFont;
        Icon = Branding.CreateIcon();

        BuildShell();
        UpdateStatus();
        Navigate("home");

        _app.Core.StateChanged += OnCoreStateChanged;
        _app.Settings.Changed += OnSettingsChanged;
        _app.Profiles.Changed += OnProfilesChanged;

        Closing += OnClosing;
        Opened += OnOpened;
        SetupTray();
    }

    private static FontFamily UiFont => Ui.UiFont;

    // ---------------------------------------------------------------- shell

    private void BuildShell()
    {
        // RebuildAll 会重建整个窗口；这些控件不能复用，否则仍挂在旧的可视树上。
        _content = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        _navPanel = new StackPanel { Spacing = 3 };
        _statusHost = new StackPanel { Spacing = 4 };

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("248,*")
        };

        var sidebar = new Border
        {
            Background = Palette.SidebarBg,
            BorderBrush = Palette.CardBorder,
            BorderThickness = new Thickness(0, 0, 1, 0)
        };
        var sidebarGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        sidebarGrid.Children.Add(BuildBrand());
        Grid.SetRow(_navPanel, 1);
        _navPanel.Margin = new Thickness(12, 6, 12, 12);
        sidebarGrid.Children.Add(_navPanel);
        Grid.SetRow(_statusHost, 2);
        _statusHost.Margin = new Thickness(12, 0, 12, 14);
        sidebarGrid.Children.Add(_statusHost);
        sidebar.Child = sidebarGrid;
        root.Children.Add(sidebar);

        var contentBorder = new Border { Background = Palette.Bg };
        contentBorder.Child = _content;
        Grid.SetColumn(contentBorder, 1);
        root.Children.Add(contentBorder);

        Content = root;
        RebuildNav();
    }

    private Control BuildBrand()
    {
        var logo = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(11),
            Background = Palette.AccentGradient(),
            Child = new TextBlock
            {
                Text = "S",
                FontSize = 22,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontFamily = new FontFamily("Segoe UI, Inter")
            }
        };

        var title = Ui.T(AppServices.DisplayName, 15.5, Palette.TextPrimary, FontWeight.SemiBold);
        var subtitle = Ui.T(L.T("sing-box 图形客户端 · v", "sing-box GUI · v") + AppServices.Version, 10.5, Palette.TextMuted);
        var textCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } };

        return new Border
        {
            Padding = new Thickness(20, 20, 18, 18),
            Child = Ui.Row(11, logo, textCol)
        };
    }

    private void RebuildNav()
    {
        _navPanel.Children.Clear();
        foreach (var (key, icon, zh, en) in NavItems)
        {
            _navPanel.Children.Add(BuildNavItem(key, icon, L.T(zh, en)));
        }
    }

    private Control BuildNavItem(string key, string icon, string label)
    {
        var selected = key == _currentKey;
        var border = new Border
        {
            Height = 42,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 0, 10, 0),
            Background = selected ? Palette.AccentSoft : Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand)
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*,4") };
        grid.Children.Add(Ui.Icon(icon, 17, selected ? Palette.Accent : Palette.TextSecondary));
        var text = Ui.T(label, 13, selected ? Palette.Accent : Palette.TextPrimary, selected ? FontWeight.SemiBold : FontWeight.Normal);
        Grid.SetColumn(text, 1);
        text.Margin = new Thickness(10, 0, 0, 0);
        grid.Children.Add(text);
        if (selected)
        {
            var dot = new Border
            {
                Width = 4,
                Height = 16,
                CornerRadius = new CornerRadius(2),
                Background = Palette.Accent,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(dot, 2);
            grid.Children.Add(dot);
        }
        border.Child = grid;

        border.PointerPressed += (_, _) => Navigate(key);
        border.PointerEntered += (_, _) => { if (key != _currentKey) border.Background = Palette.HoverBg; };
        border.PointerExited += (_, _) => { if (key != _currentKey) border.Background = Brushes.Transparent; };
        return border;
    }

    private void UpdateStatus()
    {
        _statusHost.Children.Clear();
        var state = _app.Core.State;
        var (color, text) = state switch
        {
            CoreState.Running => (Palette.Success, L.T("内核运行中", "Core running")),
            CoreState.Starting => (Palette.Warning, L.T("正在启动…", "Starting…")),
            CoreState.Stopping => (Palette.Warning, L.T("正在停止…", "Stopping…")),
            CoreState.Error => (Palette.Danger, L.T("内核异常", "Core error")),
            _ => (Palette.TextMuted, L.T("内核未运行", "Core stopped"))
        };

        var top = Ui.Row(8, Ui.Dot(color, 8), Ui.T(text, 12.5, Palette.TextPrimary, FontWeight.Medium));
        var sub = Ui.T(
            _app.Core.CoreVersion ?? (_app.Core.CorePath is null ? L.T("未找到内核", "Core not found") : L.T("已找到内核", "Core found")),
            10.5, Palette.TextMuted);
        sub.TextTrimming = TextTrimming.CharacterEllipsis;

        var card = new Border
        {
            Background = Palette.Bg,
            BorderBrush = Palette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(11, 9),
            Child = new StackPanel { Spacing = 4, Children = { top, sub } }
        };
        _statusHost.Children.Add(card);
    }

    private void OnProfilesChanged() => Dispatcher.UIThread.Post(() =>
    {
        UpdateStatus();
        RebuildTrayMenu();
    });

    // ---------------------------------------------------------------- navigation

    public void Navigate(string key)
    {
        _currentKey = key;
        RebuildNav();

        if (_current is IDisposable disposable) disposable.Dispose();
        _current = key switch
        {
            "profiles" => new ProfilesPage(this),
            "subscriptions" => new SubscriptionsPage(this),
            "rulesets" => new RuleSetsPage(this),
            "settings" => new SettingsPage(this),
            _ => new HomePage(this)
        };
        _content.Content = _current;
    }

    public void RebuildAll()
    {
        if (_current is IDisposable d) d.Dispose();
        _current = null;
        Content = null;
        BuildShell();
        UpdateStatus();
        Navigate(_currentKey);
        SetupTray();
        RebuildTrayMenu();
    }

    // ---------------------------------------------------------------- lifecycle

    private void OnOpened(object? sender, EventArgs e)
    {
        var minimized = App.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) ||
                        _app.Settings.Current.StartMinimized;
        if (minimized && _app.Settings.Current.TrayEnabled) Hide();

        if (_app.Settings.Current.AutoConnect && _app.Core.State == CoreState.Stopped)
            _ = StartCurrentAsync();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_reallyClose && _app.Settings.Current.CloseToTray && _app.Settings.Current.TrayEnabled)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        Shutdown();
    }

    public void Shutdown()
    {
        if (_reallyClose) return;
        _reallyClose = true;
        _app.Core.StateChanged -= OnCoreStateChanged;
        _app.Settings.Changed -= OnSettingsChanged;
        _app.Profiles.Changed -= OnProfilesChanged;
        if (_current is IDisposable disposable)
        {
            try { disposable.Dispose(); } catch { }
            _current = null;
        }
        try { _tray?.Dispose(); TrayIcon.SetIcons(Application.Current!, new TrayIcons()); } catch { }
        if (_app.Settings.Current.SystemProxy) SystemProxyService.Disable();
        _app.Settings.Flush();
        _app.Dispose();
        Log.Shutdown();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
        else
            Close();
    }

    public void ShowMain()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    // ---------------------------------------------------------------- core / proxy

    public async Task StartCurrentAsync(bool? useTun = null)
    {
        var profile = _app.CurrentProfile;
        if (profile is null)
        {
            await Dialogs.MessageAsync(this, L.T("没有配置", "No profile"), L.T("请先在“配置”页创建一个配置。", "Create a profile first."), true);
            return;
        }

        var tun = useTun ?? _app.Settings.Current.EnableTun;
        if (tun && !AdminHelper.IsElevated())
        {
            if (OperatingSystem.IsWindows())
            {
                var elevate = await Dialogs.ConfirmAsync(this, L.T("需要管理员权限", "Administrator required"),
                    L.T("TUN 模式需要管理员权限。是否以管理员身份重启？", "TUN requires administrator rights. Restart elevated?"),
                    L.T("重启", "Restart"), false);
                if (elevate && AdminHelper.RestartElevated(Array.Empty<string>())) Shutdown();
            }
            else
            {
                await Dialogs.MessageAsync(this, L.T("需要 root 权限", "Root privileges required"),
                    L.T("TUN 模式需要 root 权限，请使用 sudo 启动应用。", "TUN requires root privileges. Please launch the app with sudo."),
                    true);
            }
            return;
        }

        _app.Settings.Update(s => s.LastProfileId = profile.Id);
        try
        {
            await _app.Core.StartAsync(profile.Id, tun);
            ApplySystemProxy();
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, L.T("启动失败", "Failed to start"), ex.Message, true);
        }
    }

    public async Task StopCurrentAsync()
    {
        await _app.Core.StopAsync();
        if (_app.Settings.Current.SystemProxy) SystemProxyService.Disable();
    }

    public void ApplySystemProxy()
    {
        if (_suppressProxy) return;
        if (_app.Core.State != CoreState.Running)
        {
            if (_app.Settings.Current.SystemProxy) SystemProxyService.Disable();
            return;
        }

        if (_app.Settings.Current.SystemProxy)
        {
            var port = _app.GetMixedPort(_app.Core.RunningProfileId);
            var host = _app.Settings.Current.AllowLan ? "0.0.0.0" : "127.0.0.1";
            if (host == "0.0.0.0") host = "127.0.0.1";
            var (ok, message) = SystemProxyService.Enable(host, port);
            if (!ok)
            {
                Log.Warn(message);
                _suppressProxy = true;
                _app.Settings.Update(s => s.SystemProxy = false);
                _suppressProxy = false;
            }
        }
        else
        {
            SystemProxyService.Disable();
        }
    }

    public void SetSystemProxy(bool enabled)
    {
        _suppressProxy = true;
        _app.Settings.Update(s => s.SystemProxy = enabled);
        _suppressProxy = false;
        ApplySystemProxy();
    }

    private void OnSettingsChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (_suppressProxy) return;
        ApplySystemProxy();
        UpdateStatus();
        RebuildTrayMenu();
    });

    private void OnCoreStateChanged(CoreState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            UpdateStatus();
            RebuildTrayMenu();

            if (state == CoreState.Running)
            {
                var profile = _app.Core.RunningProfileId ?? _app.CurrentProfile?.Id;
                try
                {
                    if (profile is not null)
                    {
                        var config = ConfigFactory.BuildRuntimeConfig(_app.Profiles.ReadConfig(profile), _app.Settings.Current);
                        var (host, port, secret) = ConfigFactory.ReadClashApi(config, _app.Settings.Current);
                        _app.Clash.Configure(host, port, secret);
                    }
                }
                catch { }
                _app.Clash.StartTraffic();
                ApplySystemProxy();
            }
            else if (state is CoreState.Stopped or CoreState.Error)
            {
                _app.Clash.StopTraffic();
                if (_app.Settings.Current.SystemProxy) SystemProxyService.Disable();
            }
            RebuildTrayMenu();
        });
    }

    // ---------------------------------------------------------------- tray

    private void SetupTray()
    {
        if (!_app.Settings.Current.TrayEnabled)
        {
            RemoveTray();
            return;
        }
        if (_tray is not null) return;

        using var stream = Branding.IconStream();
        if (stream is null) return;
        _tray = new TrayIcon
        {
            Icon = new WindowIcon(stream),
            ToolTipText = AppServices.DisplayName,
            IsVisible = true
        };
        _tray.Clicked += (_, _) => ShowMain();
        RebuildTrayMenu();
        try
        {
            TrayIcon.SetIcons(Application.Current!, new TrayIcons { _tray });
        }
        catch (Exception ex)
        {
            Log.Warn($"创建托盘图标失败：{ex.Message}");
        }
    }

    private void RemoveTray()
    {
        try { _tray?.Dispose(); } catch { }
        _tray = null;
        try { TrayIcon.SetIcons(Application.Current!, new TrayIcons()); } catch { }
    }

    /// <summary>设置页切换托盘开关后调用。</summary>
    public void RefreshTray()
    {
        if (_app.Settings.Current.TrayEnabled) SetupTray();
        else RemoveTray();
    }

    private void RebuildTrayMenu()
    {
        if (_tray is null) return;
        var menu = new NativeMenu();

        var show = new NativeMenuItem(L.T("显示主窗口", "Show window"));
        show.Click += (_, _) => ShowMain();
        menu.Add(show);
        menu.Add(new NativeMenuItemSeparator());

        if (_app.Core.State == CoreState.Running)
        {
            var stop = new NativeMenuItem(L.T("断开连接", "Disconnect"));
            stop.Click += (_, _) => Dispatcher.UIThread.Post(async () =>
            {
                try { await StopCurrentAsync(); } catch (Exception ex) { Log.Error($"托盘断开失败：{ex}"); }
            });
            menu.Add(stop);
        }
        else
        {
            var start = new NativeMenuItem(L.T("连接", "Connect"));
            start.Click += (_, _) => Dispatcher.UIThread.Post(async () =>
            {
                try { await StartCurrentAsync(); } catch (Exception ex) { Log.Error($"托盘连接失败：{ex}"); }
            });
            menu.Add(start);
        }

        var proxy = new NativeMenuItem(
            L.T("系统代理：", "System proxy: ") + (_app.Settings.Current.SystemProxy ? L.T("开", "on") : L.T("关", "off")));
        proxy.Click += (_, _) => Dispatcher.UIThread.Post(() => SetSystemProxy(!_app.Settings.Current.SystemProxy));
        menu.Add(proxy);
        menu.Add(new NativeMenuItemSeparator());

        var exit = new NativeMenuItem(L.T("退出", "Exit"));
        exit.Click += (_, _) => Dispatcher.UIThread.Post(Shutdown);
        menu.Add(exit);

        _tray.Menu = menu;
    }
}
