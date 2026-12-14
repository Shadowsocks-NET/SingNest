using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views.Pages;

public sealed class HomePage : PageBase
{
    private readonly TextBlock _stateTitle;
    private readonly TextBlock _stateSub;
    private readonly StackPanel _stateBadge;
    private readonly Button _connectBtn;
    private readonly ComboBox _profileCombo;
    private readonly ToggleSwitch _proxySwitch;
    private readonly ToggleSwitch _tunSwitch;
    private readonly TextBlock _upValue, _downValue, _upTotal, _downTotal;
    private readonly TextBlock _connValue, _connSub;
    private readonly TextBlock _uptimeValue, _uptimeSub;
    private readonly TextBlock _detailName, _detailNodes, _detailChain, _detailRules, _detailPort, _detailCore, _detailPath;
    private readonly TextBox _logBox;
    private readonly DispatcherTimer _timer;

    private readonly List<string> _logLines = new();
    private readonly object _logGate = new();
    private List<string> _profileIds = new();
    private bool _logDirty;
    private TrafficSample _sample;
    private long _uploadTotal;
    private long _downloadTotal;
    private bool _busy;
    private bool _pollingConnections;
    private bool _suppressSwitches;
    private bool _suppressProfileChange;

    public HomePage(MainWindow host) : base(host)
    {
        _stateTitle = Ui.T(L.T("已停止", "Stopped"), 21, Palette.TextPrimary, FontWeight.SemiBold);
        _stateSub = Ui.T(L.T("选择配置后点击连接", "Pick a profile and connect"), 12.5, Palette.TextSecondary);
        _stateBadge = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };

        _profileCombo = Ui.Combo(Array.Empty<string>(), 0);
        _profileCombo.Width = 280;
        _profileCombo.SelectionChanged += (_, _) => OnProfileChanged();

        _connectBtn = Ui.Btn(L.T("连接", "Connect"), (Action?)null, "primary", "play");
        _connectBtn.Width = 150;
        _connectBtn.Height = 44;
        _connectBtn.FontSize = 14;
        _connectBtn.Click += async (_, _) => await ToggleConnectionAsync();

        _tunSwitch = Ui.Switch(App.Settings.Current.EnableTun, v =>
        {
            if (_suppressSwitches) return;
            App.Settings.Update(s => s.EnableTun = v);
        });
        _tunSwitch.Content = Ui.T(L.T("TUN 模式", "TUN mode"), 11.5, Palette.TextMuted);

        _proxySwitch = Ui.Switch(App.Settings.Current.SystemProxy, v =>
        {
            if (_suppressSwitches) return;
            Host.SetSystemProxy(v);
        });
        _proxySwitch.Content = Ui.T(L.T("系统代理", "System proxy"), 11.5, Palette.TextMuted);

        var hero = BuildHero();

        var stats = BuildStats(out _upValue, out _upTotal, out _downValue, out _downTotal,
            out _connValue, out _connSub, out _uptimeValue, out _uptimeSub);

        var logCard = BuildLogCard(out _logBox);
        var detailCard = BuildDetailCard(out _detailName, out _detailNodes, out _detailChain, out _detailRules,
            out _detailPort, out _detailCore, out _detailPath);

        var mainRow = new Grid { ColumnDefinitions = new ColumnDefinitions("1.5*,*") };
        mainRow.Children.Add(logCard);
        var detailWrap = new Border { Margin = new Thickness(16, 0, 0, 0), Child = detailCard };
        Grid.SetColumn(detailWrap, 1);
        mainRow.Children.Add(detailWrap);

        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(hero);
        body.Children.Add(stats);
        body.Children.Add(mainRow);

        Content = Layout(
            Header(L.T("概览", "Overview"), L.T("连接状态、实时流量与内核日志", "Connection status, live traffic and core logs")),
            Scroll(body));

        App.Core.StateChanged += OnCoreState;
        App.Core.OutputLine += OnCoreOutput;
        App.Clash.Traffic += OnTraffic;
        App.Settings.Changed += OnSettingsChanged;
        App.Profiles.Changed += OnProfilesChanged;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        _timer.Tick += OnTick;
        _timer.Start();

        RefreshProfiles();
        RefreshState();
        RefreshDetails();
    }

    // ---------------------------------------------------------------- build

    private Control BuildHero()
    {
        var left = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_stateBadge);
        left.Children.Add(_stateTitle);
        left.Children.Add(_stateSub);

        var profileRow = Ui.Row(8, _profileCombo, Ui.Btn(L.T("管理配置", "Manage"), () => Host.Navigate("profiles"), "ghost", null, true));
        profileRow.Margin = new Thickness(0, 8, 0, 0);
        left.Children.Add(profileRow);

        var right = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(_connectBtn);
        right.Children.Add(Ui.Row(14, _tunSwitch, _proxySwitch));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        return Ui.Card(grid, 22);
    }

    private static Control BuildStats(out TextBlock upValue, out TextBlock upTotal,
        out TextBlock downValue, out TextBlock downTotal, out TextBlock connValue, out TextBlock connSub,
        out TextBlock uptimeValue, out TextBlock uptimeSub)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };

        upValue = Ui.T("0 B/s", 18, Palette.TextPrimary, FontWeight.SemiBold);
        upTotal = Ui.Muted(L.T("累计 0 B", "Total 0 B"));
        downValue = Ui.T("0 B/s", 18, Palette.TextPrimary, FontWeight.SemiBold);
        downTotal = Ui.Muted(L.T("累计 0 B", "Total 0 B"));
        connValue = Ui.T("0", 18, Palette.TextPrimary, FontWeight.SemiBold);
        connSub = Ui.Muted(L.T("活动连接", "Active"));
        uptimeValue = Ui.T("—", 18, Palette.TextPrimary, FontWeight.SemiBold);
        uptimeSub = Ui.Muted(L.T("本次运行", "Since start"));

        Control Card(string icon, string label, IBrush iconColor, Control value, Control sub, int column)
        {
            var inner = new StackPanel { Spacing = 3 };
            inner.Children.Add(Ui.Row(6, Ui.Icon(icon, 13, iconColor), Ui.T(label, 11.5, Palette.TextMuted, FontWeight.Medium)));
            inner.Children.Add(value);
            inner.Children.Add(sub);
            var border = Ui.Card(inner, 15);
            border.Margin = new Thickness(column == 0 ? 0 : 12, 0, 0, 0);
            Grid.SetColumn(border, column);
            return border;
        }

        grid.Children.Add(Card("swap", L.T("上行速率", "Upload"), Palette.Warning, upValue, upTotal, 0));
        grid.Children.Add(Card("download", L.T("下行速率", "Download"), Palette.Accent, downValue, downTotal, 1));
        grid.Children.Add(Card("link", L.T("连接数", "Connections"), Palette.Success, connValue, connSub, 2));
        grid.Children.Add(Card("timer", L.T("运行时长", "Uptime"), Palette.TextSecondary, uptimeValue, uptimeSub, 3));
        return grid;
    }

    private Control BuildLogCard(out TextBox box)
    {
        var title = Ui.H2(L.T("内核日志", "Core log"));
        var live = Ui.Badge("LIVE", Palette.Success, Palette.SuccessSoft);
        var copy = Ui.IconBtn("link", L.T("复制日志", "Copy"), async () =>
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard is not null)
                await top.Clipboard.SetTextAsync(string.Join('\n', _logLines));
        });
        var clear = Ui.IconBtn("trash", L.T("清空日志", "Clear"), () =>
        {
            lock (_logGate) _logLines.Clear();
            _logDirty = true;
        });
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var left = Ui.Row(8, title, live);
        head.Children.Add(left);
        var actions = Ui.Row(4, copy, clear);
        Grid.SetColumn(actions, 1);
        head.Children.Add(actions);

        box = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = Ui.MonoFont,
            FontSize = 11.5,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0, 8, 0, 0),
            Foreground = Palette.TextSecondary,
            Height = 300,
            VerticalContentAlignment = VerticalAlignment.Top,
            PlaceholderText = L.T("内核输出会显示在这里。", "Core output appears here.")
        };
        box.Text = "";

        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(head);
        panel.Children.Add(box);
        return Ui.Card(panel, 18);
    }

    private Control BuildDetailCard(out TextBlock name, out TextBlock nodes, out TextBlock chain, out TextBlock rules,
        out TextBlock port, out TextBlock core, out TextBlock path)
    {
        name = Ui.T("—", 14, Palette.TextPrimary, FontWeight.SemiBold);
        nodes = Ui.T("—", 12.5, Palette.TextSecondary);
        chain = Ui.T("—", 12.5, Palette.TextSecondary);
        chain.TextTrimming = TextTrimming.CharacterEllipsis;
        rules = Ui.T("—", 12.5, Palette.TextSecondary);
        port = Ui.T("—", 12.5, Palette.TextSecondary);
        core = Ui.T("—", 12.5, Palette.TextSecondary);
        path = Ui.Muted("—");
        path.TextWrapping = TextWrapping.NoWrap;
        path.TextTrimming = TextTrimming.CharacterEllipsis;

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Ui.H2(L.T("当前配置", "Current profile")));
        panel.Children.Add(DetailRow(L.T("名称", "Name"), name));
        panel.Children.Add(Ui.Divider());
        panel.Children.Add(DetailRow(L.T("节点 / 组", "Nodes / groups"), nodes));
        panel.Children.Add(DetailRow(L.T("当前链路", "Active chain"), chain));
        panel.Children.Add(DetailRow(L.T("路由规则", "Route rules"), rules));
        panel.Children.Add(DetailRow(L.T("本地端口", "Local port"), port));
        panel.Children.Add(DetailRow(L.T("内核版本", "Core"), core));
        panel.Children.Add(Ui.Divider());
        panel.Children.Add(Ui.T(L.T("配置路径", "Config path"), 11.5, Palette.TextMuted));
        panel.Children.Add(path);

        var verify = Ui.Btn(L.T("校验配置", "Validate"), async () => await ValidateAsync(), "secondary", "check", true);
        var edit = Ui.Btn(L.T("编辑配置", "Edit"), () => Host.Navigate("profiles"), "ghost", "edit", true);
        var buttons = Ui.Row(8, verify, edit);
        buttons.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(buttons);

        return Ui.Card(panel, 18);
    }

    private static Control DetailRow(string label, Control value)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var l = Ui.T(label, 12, Palette.TextMuted);
        l.Margin = new Thickness(0, 0, 14, 0);
        grid.Children.Add(l);
        Grid.SetColumn(value, 1);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(value);
        return grid;
    }

    // ---------------------------------------------------------------- state

    private void RefreshProfiles()
    {
        var profiles = App.Profiles.Profiles;
        _suppressProfileChange = true;
        try
        {
            _profileIds = profiles.Select(p => p.Id).ToList();
            var names = profiles.Select(p => p.Name).ToList();
            _profileCombo.ItemsSource = names;
            var current = App.CurrentProfile;
            var index = current is null ? -1 : _profileIds.IndexOf(current.Id);
            _profileCombo.SelectedIndex = index >= 0 ? index : (names.Count > 0 ? 0 : -1);
        }
        finally
        {
            _suppressProfileChange = false;
        }
    }

    private void OnProfilesChanged() => Dispatcher.UIThread.Post(() =>
    {
        RefreshProfiles();
        RefreshDetails();
    });

    private void OnProfileChanged()
    {
        if (_suppressProfileChange) return;
        var index = _profileCombo.SelectedIndex;
        if (index < 0 || index >= _profileIds.Count) return;
        var profile = App.Profiles.Get(_profileIds[index]);
        if (profile is null) return;
        if (App.Settings.Current.LastProfileId == profile.Id) return;

        App.Settings.Update(s => s.LastProfileId = profile.Id);
        RefreshDetails();

        if (App.Core.State == CoreState.Running)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    var ok = await Dialogs.ConfirmAsync(Host, L.T("切换配置", "Switch profile"),
                        L.T("内核正在运行，是否使用新配置重启？", "The core is running. Restart with the new profile?"),
                        L.T("重启", "Restart"), false);
                    if (ok)
                    {
                        await Host.StopCurrentAsync();
                        await Host.StartCurrentAsync(_tunSwitch.IsChecked == true);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"切换配置重启失败：{ex}");
                }
            });
        }
    }

    private void RefreshState()
    {
        var state = App.Core.State;
        var running = state == CoreState.Running;

        _stateBadge.Children.Clear();
        var (color, text) = state switch
        {
            CoreState.Running => (Palette.Success, L.T("运行中", "Running")),
            CoreState.Starting => (Palette.Warning, L.T("启动中", "Starting")),
            CoreState.Stopping => (Palette.Warning, L.T("停止中", "Stopping")),
            CoreState.Error => (Palette.Danger, L.T("异常", "Error")),
            _ => (Palette.TextMuted, L.T("已停止", "Stopped"))
        };
        _stateBadge.Children.Add(Ui.Badge(text, color, state switch
        {
            CoreState.Running => Palette.SuccessSoft,
            CoreState.Error => Palette.DangerSoft,
            CoreState.Stopped => Palette.HoverBg,
            _ => Palette.WarningSoft
        }));

        _stateTitle.Text = state switch
        {
            CoreState.Running => L.T("已连接", "Connected"),
            CoreState.Starting => L.T("正在启动内核…", "Starting core…"),
            CoreState.Stopping => L.T("正在停止…", "Stopping…"),
            CoreState.Error => L.T("内核启动失败", "Core failed"),
            _ => L.T("未连接", "Not connected")
        };
        _stateSub.Text = state switch
        {
            CoreState.Running => L.T($"已运行 {Format.Duration(DateTime.Now - (App.Core.StartedAt ?? DateTime.Now))}", "Core is running"),
            CoreState.Error => App.Core.LastError ?? L.T("请查看日志", "Check the log"),
            _ => L.T("选择配置后点击连接", "Pick a profile and connect")
        };

        _connectBtn.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            Children =
            {
                Ui.Icon(running ? "stop" : "play", 15, running ? Palette.Danger : Palette.White),
                Ui.T(running ? L.T("断开", "Disconnect") : L.T("连接", "Connect"), 14,
                    running ? Palette.Danger : Palette.White, FontWeight.SemiBold)
            }
        };
        _connectBtn.Background = running ? Palette.DangerSoft : Palette.Accent;
        _connectBtn.Resources["ButtonBackgroundPointerOver"] = running ? Palette.DangerSoft : Palette.AccentHover;
        _connectBtn.Resources["ButtonBackgroundPressed"] = running ? Palette.DangerSoft : Palette.AccentPressed;
        _connectBtn.IsEnabled = !_busy && !(state is CoreState.Starting or CoreState.Stopping);

        if (!running)
        {
            _upValue.Text = "0 B/s";
            _downValue.Text = "0 B/s";
            _uptimeValue.Text = "—";
            _connValue.Text = "0";
        }
    }

    private async Task ToggleConnectionAsync()
    {
        if (_busy) return;
        _busy = true;
        RefreshState();
        try
        {
            if (App.Core.State == CoreState.Running)
                await Host.StopCurrentAsync();
            else
                await Host.StartCurrentAsync(_tunSwitch.IsChecked == true);
        }
        finally
        {
            _busy = false;
            RefreshState();
            RefreshDetails();
        }
    }

    private void OnCoreState(CoreState state) => Dispatcher.UIThread.Post(() =>
    {
        RefreshState();
        RefreshDetails();
    });

    private void OnSettingsChanged() => Dispatcher.UIThread.Post(() =>
    {
        _suppressSwitches = true;
        _proxySwitch.IsChecked = App.Settings.Current.SystemProxy;
        _tunSwitch.IsChecked = App.Settings.Current.EnableTun;
        _suppressSwitches = false;
    });

    private void OnCoreOutput(string line)
    {
        lock (_logGate)
        {
            _logLines.Add(line);
            if (_logLines.Count > Math.Max(200, App.Settings.Current.MaxLogLines))
                _logLines.RemoveRange(0, _logLines.Count - Math.Max(200, App.Settings.Current.MaxLogLines));
            _logDirty = true;
        }
    }

    private void OnTraffic(TrafficSample sample) => _sample = sample;

    private void OnTick(object? sender, EventArgs e)
    {
        if (App.Core.State == CoreState.Running)
        {
            _upValue.Text = Format.Speed(_sample.Up);
            _downValue.Text = Format.Speed(_sample.Down);
            _upTotal.Text = L.T("累计 ", "Total ") + Format.Bytes(_uploadTotal);
            _downTotal.Text = L.T("累计 ", "Total ") + Format.Bytes(_downloadTotal);
            _uptimeValue.Text = Format.Duration(DateTime.Now - (App.Core.StartedAt ?? DateTime.Now));
            _stateSub.Text = L.T(
                $"已运行 {Format.Duration(DateTime.Now - (App.Core.StartedAt ?? DateTime.Now))}",
                $"Running for {Format.Duration(DateTime.Now - (App.Core.StartedAt ?? DateTime.Now))}");
        }

        if (_logDirty)
        {
            string text;
            lock (_logGate)
            {
                _logDirty = false;
                text = string.Join('\n', _logLines);
            }
            _logBox.Text = text;
            _logBox.CaretIndex = text.Length;
        }

        if (App.Core.State == CoreState.Running)
            _ = RefreshConnectionsAsync();
    }

    private async Task RefreshConnectionsAsync()
    {
        if (_pollingConnections) return;
        _pollingConnections = true;
        try
        {
            var summary = await App.Clash.GetConnectionsAsync();
            if (summary is null) return;
            _uploadTotal = summary.UploadTotal;
            _downloadTotal = summary.DownloadTotal;
            _connValue.Text = summary.ActiveCount.ToString();
            _connSub.Text = L.T("活动连接", "Active");
        }
        finally
        {
            _pollingConnections = false;
        }
    }

    private void RefreshDetails()
    {
        var profile = App.CurrentProfile;
        if (profile is null)
        {
            _detailName.Text = "—";
            _detailNodes.Text = "—";
            _detailChain.Text = "—";
            _detailRules.Text = "—";
            _detailPort.Text = "—";
            _detailCore.Text = App.Core.CoreVersion ?? "—";
            _detailPath.Text = "—";
            return;
        }

        try
        {
            var config = App.Profiles.ReadConfig(profile.Id);
            var outbounds = ConfigFactory.Outbounds(config).OfType<System.Text.Json.Nodes.JsonObject>().ToList();
            var builtin = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "direct", "block", "dns" };
            var groupTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "selector", "urltest" };
            var nodes = outbounds.Count(o =>
            {
                var type = (string?)o["type"] ?? "";
                return !builtin.Contains(type) && !groupTypes.Contains(type);
            });
            var groups = outbounds.Count(o => (string?)o["type"] is "selector" or "urltest");
            var rules = (config["route"]?["rules"] as System.Text.Json.Nodes.JsonArray)?.Count ?? 0;

            _detailName.Text = profile.Name;
            _detailNodes.Text = $"{nodes} / {groups}";
            var activeTag = ConfigFactory.ActiveOutboundTag(config);
            if (string.IsNullOrWhiteSpace(activeTag))
            {
                _detailChain.Text = "—";
            }
            else
            {
                var chain = ConfigFactory.DetourChain(config, activeTag);
                _detailChain.Text = chain is null
                    ? L.T("链路存在循环", "Detour loop")
                    : string.Join(" → ", chain);
                ToolTip.SetTip(_detailChain, _detailChain.Text);
            }
            _detailRules.Text = rules.ToString();
            _detailPort.Text = App.GetMixedPort(profile.Id).ToString();
            _detailCore.Text = App.Core.CoreVersion ?? L.T("未找到", "Not found");
            _detailPath.Text = profile.FilePath;
            _detailPath.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(_detailPath, profile.FilePath);
        }
        catch (Exception ex)
        {
            _detailName.Text = profile.Name;
            _detailPath.Text = ex.Message;
        }
    }

    private async Task ValidateAsync()
    {
        var profile = App.CurrentProfile;
        if (profile is null) return;
        var (ok, message) = await App.Core.CheckFileAsync(profile.FilePath);
        await Dialogs.MessageAsync(Host, ok ? L.T("配置有效", "Config OK") : L.T("配置有误", "Config invalid"),
            message, !ok);
    }

    public override void Dispose()
    {
        _timer.Stop();
        App.Core.StateChanged -= OnCoreState;
        App.Core.OutputLine -= OnCoreOutput;
        App.Clash.Traffic -= OnTraffic;
        App.Settings.Changed -= OnSettingsChanged;
        App.Profiles.Changed -= OnProfilesChanged;
    }
}
