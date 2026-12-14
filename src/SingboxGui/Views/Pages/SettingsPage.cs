using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views.Pages;

public sealed class SettingsPage : PageBase
{
    private readonly TextBox _corePath;
    private readonly TextBlock _coreInfo;
    private readonly TextBox _mixedPort;
    private readonly TextBox _clashPort;
    private readonly TextBox _clashSecret;
    private readonly TextBox _delayUrl;
    private readonly TextBlock _status;
    private readonly ComboBox _theme;
    private readonly ComboBox _language;

    public SettingsPage(MainWindow host) : base(host)
    {
        _corePath = Ui.Input(L.T("留空自动查找", "Auto-detect if empty"), App.Settings.Current.CorePath);
        _coreInfo = Ui.Muted("");
        _mixedPort = Ui.Input("2080", App.Settings.Current.MixedPort.ToString());
        _clashPort = Ui.Input("9090", App.Settings.Current.ClashPort.ToString());
        _clashSecret = Ui.Input(L.T("可选", "Optional"), App.Settings.Current.ClashSecret);
        _delayUrl = Ui.Input("https://www.gstatic.com/generate_204", App.Settings.Current.DelayTestUrl);
        _status = Ui.Muted("");

        _theme = Ui.Combo(new[] { L.T("跟随系统", "System"), L.T("浅色", "Light"), L.T("深色", "Dark") },
            App.Settings.Current.Theme switch { "light" => 1, "dark" => 2, _ => 0 });
        _language = Ui.Combo(new[] { "简体中文", "English" }, L.IsChinese ? 0 : 1);

        var header = Header(L.T("设置", "Settings"), L.T("内核、外观、启动与网络", "Core, appearance, startup and network"));

        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(BuildCoreSection());
        body.Children.Add(BuildAppearanceSection());
        body.Children.Add(BuildStartupSection());
        body.Children.Add(BuildNetworkSection());
        body.Children.Add(BuildDataSection());
        body.Children.Add(Ui.T(L.T(
            AppServices.DisplayName + " v" + AppServices.Version + " · 内置内核协议支持 ss / vmess / vless / trojan / hysteria2 / tuic / tun",
            AppServices.DisplayName + " v" + AppServices.Version + " · Protocol support: ss / vmess / vless / trojan / hysteria2 / tuic / tun"),
            11, Palette.TextMuted));

        Content = Layout(header, Scroll(body));

        App.Settings.Changed += OnSettingsChanged;
        UpdateCoreInfo();
    }

    private Control Section(string title, string subtitle, params Control[] rows)
    {
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(Ui.SectionHeader(title, subtitle));
        foreach (var row in rows) panel.Children.Add(row);
        return Ui.Card(panel, 18);
    }

    private Control ToggleRow(string title, string description, bool value, Action<bool> changed, out ToggleSwitch toggle)
    {
        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(Ui.T(title, 13, Palette.TextPrimary, FontWeight.Medium));
        left.Children.Add(Ui.Muted(description));
        toggle = Ui.Switch(value, changed);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(left);
        Grid.SetColumn(toggle, 1);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(toggle);
        return grid;
    }

    private Control ToggleRow(string title, string description, bool value, Action<bool> changed)
        => ToggleRow(title, description, value, changed, out _);

    private void SetStatus(string text, bool isError = false)
    {
        _status.Text = text;
        _status.Foreground = isError ? Palette.Danger : Palette.Success;
    }

    private void ApplyCorePath()
    {
        var value = _corePath.Text?.Trim() ?? "";
        if (string.Equals(value, App.Settings.Current.CorePath, StringComparison.Ordinal)) return;
        App.Settings.Update(s => s.CorePath = value);
        App.Core.RefreshCoreInfo();
        UpdateCoreInfo();
    }

    private Control BuildCoreSection()
    {
        var browse = Ui.Btn(L.T("浏览", "Browse"), async () =>
        {
            var files = await Host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.T("选择 sing-box 可执行文件", "Select sing-box executable"),
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("sing-box") { Patterns = new[] { "sing-box", "sing-box.exe" } },
                    new FilePickerFileType(L.T("所有文件", "All files")) { Patterns = new[] { "*" } }
                }
            });
            if (files.Count == 0) return;
            var path = files[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            App.Settings.Update(s => s.CorePath = path);
            App.Core.RefreshCoreInfo();
            UpdateCoreInfo();
        }, "secondary", null, true);

        var auto = Ui.Btn(L.T("自动", "Auto"), () =>
        {
            App.Settings.Update(s => s.CorePath = "");
            App.Core.RefreshCoreInfo();
            UpdateCoreInfo();
        }, "ghost", "refresh", true);

        var download = Ui.Btn(L.T("下载最新版", "Download"), async () =>
        {
            var ok = await Dialogs.RunWithProgressAsync(Host, L.T("下载 sing-box 内核", "Download sing-box"),
                async progress => await App.Downloader.DownloadAndInstallAsync(progress));
            if (ok)
            {
                App.Settings.Update(s => s.CorePath = "");
                App.Core.RefreshCoreInfo();
                UpdateCoreInfo();
                SetStatus(L.T("内核已安装。", "Core installed."));
            }
        }, "primary", "download", true);

        var check = Ui.Btn(L.T("检查更新", "Check update"), async () => await CheckUpdateAsync(), "ghost", "refresh", true);

        _corePath.LostFocus += (_, _) => ApplyCorePath();
        _corePath.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) ApplyCorePath();
        };

        var pathRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        pathRow.Children.Add(_corePath);
        var pathButtons = Ui.Row(6, browse, auto);
        Grid.SetColumn(pathButtons, 1);
        pathButtons.Margin = new Thickness(8, 0, 0, 0);
        pathRow.Children.Add(pathButtons);

        var actionRow = Ui.Row(8, download, check, _coreInfo);

        return Section(L.T("内核", "Core"), L.T("sing-box 可执行文件位置与版本", "sing-box executable and version"),
            Ui.Field(L.T("内核路径", "Core path"), pathRow),
            actionRow);
    }

    private Control BuildAppearanceSection()
    {
        var themeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        themeRow.Children.Add(Ui.Field(L.T("主题", "Theme"), _theme));
        var lang = Ui.Field(L.T("界面语言", "Language"), _language);
        Grid.SetColumn(lang, 1);
        lang.Margin = new Thickness(12, 0, 0, 0);
        themeRow.Children.Add(lang);

        _theme.SelectionChanged += (_, _) =>
        {
            if (App.Settings.Current.Theme == SelectedTheme()) return;
            App.Settings.Update(s => s.Theme = SelectedTheme());
            Palette.Refresh(App.Settings.Current.Theme);
            SingboxGui.App.ApplyTheme(App.Settings.Current.Theme);
            Dispatcher.UIThread.Post(() => Host.RebuildAll());
        };

        _language.SelectionChanged += (_, _) =>
        {
            var langCode = _language.SelectedIndex == 1 ? "en" : "zh";
            if (App.Settings.Current.Language == langCode) return;
            App.Settings.Update(s => s.Language = langCode);
            L.Lang = langCode;
            Dispatcher.UIThread.Post(() => Host.RebuildAll());
        };

        return Section(L.T("外观", "Appearance"), L.T("切换后界面会立即重建", "The UI reloads immediately"), themeRow);
    }

    private string SelectedTheme() => _theme.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" };

    private Control BuildStartupSection()
    {
        ToggleSwitch? launchSwitch = null;
        var suppressLaunch = false;
        var launchRow = ToggleRow(L.T("开机自动启动", "Launch at login"), L.T("写入当前用户的 Windows 启动项", "Adds a HKCU Run entry"),
            App.Settings.Current.LaunchAtLogin, v =>
            {
                if (suppressLaunch) return;
                var (ok, message) = AutostartService.Set(v);
                if (!ok)
                {
                    SetStatus(message, isError: true);
                    suppressLaunch = true;
                    if (launchSwitch is not null) launchSwitch.IsChecked = !v;
                    suppressLaunch = false;
                    App.Settings.Update(s => s.LaunchAtLogin = !v);
                    return;
                }
                App.Settings.Update(s => s.LaunchAtLogin = v);
            }, out launchSwitch);

        return Section(L.T("启动与托盘", "Startup & tray"), L.T("后台运行与登录自启", "Background behavior"),
            launchRow,
            ToggleRow(L.T("启动时最小化到托盘", "Start minimized"), L.T("带 --minimized 参数启动时隐藏窗口", "Hide window when started with --minimized"),
                App.Settings.Current.StartMinimized, v => App.Settings.Update(s => s.StartMinimized = v)),
            ToggleRow(L.T("关闭窗口时最小化到托盘", "Close to tray"), L.T("关闭按钮不退出程序", "Closing the window keeps the app running"),
                App.Settings.Current.CloseToTray, v => App.Settings.Update(s => s.CloseToTray = v)),
            ToggleRow(L.T("启用托盘图标", "Tray icon"), L.T("关闭后只能从任务栏操作", "Disable the tray icon"),
                App.Settings.Current.TrayEnabled, v =>
                {
                    App.Settings.Update(s => s.TrayEnabled = v);
                    Host.RefreshTray();
                }),
            ToggleRow(L.T("启动后自动连接", "Auto connect"), L.T("使用上次的配置自动启动内核", "Start the core with the last profile"),
                App.Settings.Current.AutoConnect, v => App.Settings.Update(s => s.AutoConnect = v)));
    }

    private Control BuildNetworkSection()
    {
        var ports = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        ports.Children.Add(Ui.Field(L.T("Mixed 端口", "Mixed port"), _mixedPort));
        var clash = Ui.Field(L.T("Clash API 端口", "Clash API port"), _clashPort);
        Grid.SetColumn(clash, 1);
        clash.Margin = new Thickness(12, 0, 0, 0);
        ports.Children.Add(clash);
        var secret = Ui.Field(L.T("Clash API 密钥", "Clash secret"), _clashSecret, L.T("可选", "Optional"));
        Grid.SetColumn(secret, 2);
        secret.Margin = new Thickness(12, 0, 0, 0);
        ports.Children.Add(secret);

        var savePorts = Ui.Btn(L.T("保存端口", "Save ports"), () =>
        {
            if (!int.TryParse(_mixedPort.Text, out var mixed) || mixed is <= 0 or > 65535)
            {
                SetStatus(L.T("Mixed 端口无效。", "Invalid mixed port."), isError: true);
                return;
            }
            if (!int.TryParse(_clashPort.Text, out var clashPort) || clashPort is <= 0 or > 65535)
            {
                SetStatus(L.T("Clash API 端口无效。", "Invalid Clash API port."), isError: true);
                return;
            }
            App.Settings.Update(s =>
            {
                s.MixedPort = mixed;
                s.ClashPort = clashPort;
                s.ClashSecret = _clashSecret.Text?.Trim() ?? "";
            });
            App.ApplyRuntimeSettings();
            SetStatus(L.T("端口设置已保存（重启内核后生效）。", "Saved. Restart the core to apply."));
        }, "secondary", "check", true);

        var delayRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        delayRow.Children.Add(_delayUrl);
        var saveDelay = Ui.Btn(L.T("保存", "Save"), () =>
        {
            App.Settings.Update(s => s.DelayTestUrl = _delayUrl.Text?.Trim() ?? s.DelayTestUrl);
            SetStatus(L.T("延迟测试地址已保存。", "Delay test URL saved."));
        }, "ghost", "check", true);
        Grid.SetColumn(saveDelay, 1);
        saveDelay.Margin = new Thickness(8, 0, 0, 0);
        delayRow.Children.Add(saveDelay);

        return Section(L.T("网络", "Network"), L.T("本地代理入口与 Clash API", "Local proxy and Clash API"),
            ports,
            Ui.Row(8, savePorts, _status),
            ToggleRow(L.T("允许局域网连接", "Allow LAN"), L.T("系统代理仍指向 127.0.0.1；新建配置时会监听 0.0.0.0", "New profiles listen on all interfaces"),
                App.Settings.Current.AllowLan, v => App.Settings.Update(s => s.AllowLan = v)),
            ToggleRow(L.T("使用系统代理", "System proxy"), L.T("由 GUI 写入 Windows Internet 设置，停止内核时自动恢复", "Managed by the GUI"),
                App.Settings.Current.SystemProxy, v => Host.SetSystemProxy(v)),
            Ui.Field(L.T("延迟测试 URL", "Delay test URL"), delayRow));
    }

    private Control BuildDataSection()
    {
        _corePath.LostFocus += (_, _) => ApplyCorePath();
        _corePath.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) ApplyCorePath();
        };

        var pathRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var pathText = Ui.Ellipsis(AppPaths.Root, 12, Palette.TextSecondary);
        pathRow.Children.Add(pathText);
        var open = Ui.Btn(L.T("打开目录", "Open folder"), () =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = AppPaths.Root, UseShellExecute = true }); } catch { }
        }, "secondary", "folder", true);
        Grid.SetColumn(open, 1);
        pathRow.Children.Add(open);

        var log = Ui.Btn(L.T("查看 GUI 日志", "GUI log"), () =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = AppPaths.GuiLogFile, UseShellExecute = true }); } catch { }
        }, "ghost", "info", true);

        var flush = Ui.Btn(L.T("立即保存设置", "Save settings"), () =>
        {
            App.Settings.Flush();
            SetStatus(L.T("设置已保存。", "Settings saved."));
        }, "ghost", "check", true);

        var reset = Ui.Btn(L.T("恢复默认设置", "Reset settings"), async () =>
        {
            var ok = await Dialogs.ConfirmAsync(Host, L.T("恢复默认", "Reset"),
                L.T("确定恢复所有界面与网络设置吗？配置、订阅与规则集不会被删除。", "Reset GUI settings? Profiles and subscriptions are kept."),
                L.T("恢复", "Reset"));
            if (!ok) return;
            if (App.Settings.Current.LaunchAtLogin) AutostartService.Set(false);
            var defaults = new Models.AppSettings { LastProfileId = App.Settings.Current.LastProfileId };
            App.Settings.Update(s =>
            {
                s.Theme = defaults.Theme;
                s.Language = defaults.Language;
                s.LogLevel = defaults.LogLevel;
                s.LaunchAtLogin = false;
                s.CloseToTray = defaults.CloseToTray;
                s.TrayEnabled = defaults.TrayEnabled;
                s.StartMinimized = defaults.StartMinimized;
                s.AutoConnect = defaults.AutoConnect;
                s.SystemProxy = false;
                s.AllowLan = defaults.AllowLan;
                s.EnableTun = defaults.EnableTun;
                s.TunAutoRoute = defaults.TunAutoRoute;
                s.TunStrictRoute = defaults.TunStrictRoute;
                s.MixedPort = defaults.MixedPort;
                s.ClashPort = defaults.ClashPort;
                s.ClashSecret = "";
                s.DelayTestUrl = defaults.DelayTestUrl;
            });
            App.Settings.Flush();
            Host.ApplySystemProxy();
            Host.RebuildAll();
        }, "danger", null, true);

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(pathRow);
        panel.Children.Add(Ui.Row(8, log, flush, reset));

        return Section(L.T("数据", "Data"), L.T("所有配置保存在本地，不上传任何服务器", "Everything stays on this machine"), panel);
    }

    private void UpdateCoreInfo()
    {
        var path = App.Core.CorePath;
        var version = App.Core.CoreVersion;
        _corePath.Text = App.Settings.Current.CorePath;
        _coreInfo.Text = path is null
            ? L.T("未找到内核", "Core not found")
            : (version ?? L.T("已找到", "Found")) + " · " + Path.GetFileName(path);
        _coreInfo.Foreground = path is null ? Palette.Danger : Palette.Success;
    }

    private async Task CheckUpdateAsync()
    {
        _coreInfo.Text = L.T("正在检查…", "Checking…");
        var latest = await App.Downloader.GetLatestVersionAsync();
        if (latest is null)
        {
            _coreInfo.Text = L.T("检查失败，请检查网络。", "Check failed.");
            _coreInfo.Foreground = Palette.Danger;
            return;
        }

        var current = Regex.Match(App.Core.CoreVersion ?? "", @"\d+\.\d+\.\d+").Value;
        if (Version.TryParse(current, out var cur) && Version.TryParse(latest, out var lat) && lat > cur)
        {
            var ok = await Dialogs.ConfirmAsync(Host, L.T("发现新版本", "Update available"),
                L.T($"当前 {current}，最新 {latest}。是否下载并安装？", $"Current {current}, latest {latest}. Download now?"),
                L.T("下载", "Download"), false);
            if (ok)
            {
                var done = await Dialogs.RunWithProgressAsync(Host, L.T("更新 sing-box 内核", "Update sing-box"),
                    async progress => await App.Downloader.DownloadAndInstallAsync(progress));
                if (done)
                {
                    App.Core.RefreshCoreInfo();
                    UpdateCoreInfo();
                }
            }
            return;
        }

        _coreInfo.Text = L.T($"已是最新：{current}", $"Up to date: {current}");
        _coreInfo.Foreground = Palette.Success;
    }

    private void OnSettingsChanged() => Dispatcher.UIThread.Post(UpdateCoreInfo);

    public override void Dispose()
    {
        App.Settings.Changed -= OnSettingsChanged;
    }
}
