using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SingboxGui.Models;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views.Pages;

public sealed class ProfilesPage : PageBase
{
    private readonly StackPanel _listPanel = new() { Spacing = 3 };
    private readonly TextBox _search;
    private readonly TextBlock _listCount;
    private readonly ContentControl _detailHost = new();
    private readonly TextBlock _profileName = Ui.T("—", 18, Palette.TextPrimary, FontWeight.SemiBold);
    private readonly TextBlock _profilePath = Ui.Muted("");
    private readonly StackPanel _badgeHost = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Button _startBtn;

    private readonly StackPanel _nodePanel = new() { Spacing = 8 };
    private readonly StackPanel _groupPanel = new() { Spacing = 8 };
    private readonly StackPanel _rulePanel = new() { Spacing = 8 };
    private readonly StackPanel _inboundPanel = new() { Spacing = 8 };
    private readonly ComboBox _finalCombo;
    private readonly TextBox _jsonBox;
    private readonly TextBlock _jsonStatus;
    private readonly TabControl _tabs;

    private readonly Dictionary<string, TextBlock> _latency = new(StringComparer.OrdinalIgnoreCase);

    private ProfileInfo? _selected;
    private JsonObject? _config;
    private bool _loading;
    private bool _busy;

    public ProfilesPage(MainWindow host) : base(host)
    {
        _search = Ui.Input(L.T("搜索配置…", "Search…"));
        _search.TextChanged += (_, _) => RebuildList();
        _listCount = Ui.Muted("");

        _startBtn = Ui.Btn(L.T("启动", "Start"), async () => await ToggleStartAsync(), "primary", "play", true);
        _finalCombo = Ui.Combo(Array.Empty<string>(), 0);
        _finalCombo.Width = 220;
        _finalCombo.SelectionChanged += (_, _) => OnFinalChanged();
        _jsonBox = Ui.Input(null, "", multiline: true);
        _jsonBox.FontFamily = Ui.MonoFont;
        _jsonBox.FontSize = 11.5;
        _jsonBox.AcceptsTab = true;
        _jsonStatus = Ui.Muted("");

        _tabs = new TabControl();
        _tabs.Items.Add(new TabItem { Header = L.T("节点", "Nodes"), Content = BuildNodesTab() });
        _tabs.Items.Add(new TabItem { Header = L.T("路由", "Routing"), Content = BuildRoutingTab() });
        _tabs.Items.Add(new TabItem { Header = L.T("入站", "Inbounds"), Content = BuildInboundsTab() });
        _tabs.Items.Add(new TabItem { Header = L.T("JSON", "JSON"), Content = BuildJsonTab() });

        _detailHost.Content = BuildDetailShell();

        var header = Header(L.T("配置", "Profiles"), L.T("管理 sing-box 配置、节点、路由与入站", "Manage sing-box profiles, nodes, routing and inbounds"),
            Ui.Btn(L.T("新建", "New"), async () => await NewProfileAsync(false), "primary", "plus", true),
            Ui.Btn(L.T("节点连节点", "Node chain"), async () => await NewProfileAsync(true), "secondary", "swap", true),
            Ui.Btn(L.T("导入", "Import"), async () => await ImportAsync(), "secondary", "download", true));

        var left = BuildLeftPanel();
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("286,*") };
        body.Children.Add(left);
        var right = new Border { Margin = new Thickness(16, 0, 0, 0), Child = _detailHost };
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        Content = Layout(header, body);

        App.Profiles.Changed += OnProfilesChanged;
        App.Core.StateChanged += OnCoreState;
        App.Settings.Changed += OnSettingsChanged;

        RebuildList();
        SelectFirst();
    }

    // ---------------------------------------------------------------- left

    private Control BuildLeftPanel()
    {
        var searchWrap = new Border { Child = _search };
        var top = new StackPanel { Spacing = 8 };
        top.Children.Add(searchWrap);

        var listHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        listHeader.Children.Add(Ui.T(L.T("配置列表", "Profiles"), 11.5, Palette.TextMuted, FontWeight.SemiBold));
        Grid.SetColumn(_listCount, 1);
        listHeader.Children.Add(_listCount);
        top.Children.Add(listHeader);

        var scroll = new ScrollViewer
        {
            Content = _listPanel,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };

        var footer = Ui.Row(4,
            Ui.IconBtn("swap", L.T("复制", "Duplicate"), async () => await DuplicateAsync()),
            Ui.IconBtn("edit", L.T("重命名", "Rename"), async () => await RenameAsync()),
            Ui.IconBtn("trash", L.T("删除", "Delete"), async () => await DeleteAsync(), true));

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 8 };
        grid.Children.Add(top);
        Grid.SetRow(scroll, 2);
        grid.Children.Add(scroll);
        Grid.SetRow(footer, 3);
        footer.Margin = new Thickness(0, 8, 0, 0);
        footer.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(footer);

        return Ui.Card(grid, 12);
    }

    private void RebuildList()
    {
        _listPanel.Children.Clear();
        var filter = _search.Text?.Trim() ?? "";
        var list = App.Profiles.Profiles
            .Where(p => filter.Length == 0 || p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.UpdatedAt)
            .ToList();
        _listCount.Text = list.Count.ToString();

        foreach (var profile in list)
        {
            var selected = _selected?.Id == profile.Id;
            var item = new Border
            {
                Height = 54,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6),
                Background = selected ? Palette.AccentSoft : Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var col = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(Ui.Ellipsis(profile.Name, 13, selected ? Palette.Accent : Palette.TextPrimary));
            col.Children.Add(Ui.Muted(Format.Ago(profile.UpdatedAt)));
            grid.Children.Add(col);
            if (App.Settings.Current.LastProfileId == profile.Id)
            {
                var dot = Ui.Badge(L.T("当前", "Active"), Palette.Success, Palette.SuccessSoft);
                Grid.SetColumn(dot, 1);
                grid.Children.Add(dot);
            }
            item.Child = grid;
            item.PointerPressed += (_, _) => SelectProfile(profile);
            item.PointerEntered += (_, _) => { if (!selected) item.Background = Palette.HoverBg; };
            item.PointerExited += (_, _) => { if (!selected) item.Background = Brushes.Transparent; };
            _listPanel.Children.Add(item);
        }
    }

    private void SelectFirst()
    {
        var profile = App.CurrentProfile ?? App.Profiles.Profiles.FirstOrDefault();
        if (profile is not null) SelectProfile(profile);
        else ShowEmpty();
    }

    private void SelectProfile(ProfileInfo profile)
    {
        _selected = profile;
        App.Settings.Update(s => s.LastProfileId = profile.Id);
        RebuildList();
        ReloadConfig();
    }

    private void ShowEmpty()
    {
        _selected = null;
        _detailHost.Content = Ui.Card(Ui.EmptyState("layers",
            L.T("还没有配置", "No profiles yet"),
            L.T("新建一份配置，或从 JSON 文件导入。", "Create a profile or import a JSON file."),
            Ui.Btn(L.T("新建配置", "New profile"), async () => await NewProfileAsync(), "primary", "plus", true)), 24);
        _profileName.Text = "—";
        _profilePath.Text = "";
    }

    // ---------------------------------------------------------------- right

    private Control BuildDetailShell()
    {
        var info = new StackPanel { Spacing = 3 };
        info.Children.Add(Ui.Row(8, _profileName, _badgeHost));
        info.Children.Add(_profilePath);

        var actions = Ui.Row(8, _startBtn,
            Ui.IconBtn("refresh", L.T("重新载入", "Reload"), () => ReloadConfig()));
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(info);
        Grid.SetColumn(actions, 1);
        actions.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(actions);

        var tabBorder = new Border
        {
            Margin = new Thickness(0, 14, 0, 0),
            Child = _tabs
        };

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var headBorder = Ui.Card(head, 16);
        grid.Children.Add(headBorder);
        Grid.SetRow(tabBorder, 1);
        grid.Children.Add(tabBorder);
        return grid;
    }

    private Control BuildNodesTab()
    {
        var toolbar = Ui.Row(8,
            Ui.Btn(L.T("添加节点", "Add node"), async () => await AddNodeAsync(), "primary", "plus", true),
            Ui.Btn(L.T("节点连节点", "Node chain"), async () => await ConfigureChainAsync(), "secondary", "swap", true),
            Ui.Btn(L.T("从链接导入", "Import links"), async () => await ImportLinksAsync(), "secondary", "link", true),
            Ui.Btn(L.T("测试全部延迟", "Test all"), async () => await TestAllAsync(), "ghost", "timer", true));

        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(toolbar);
        panel.Children.Add(Ui.Muted(L.T(
            "链式代理：点击「节点连节点」快速组建多跳链路（支持跨配置/订阅选节点），或在节点编辑器里选择「经由」；保存后会自动切换到该链路。",
            "Chaining: click \"Node chain\" to build a multi-hop chain across profiles/subscriptions, or pick \"Via\" in the node editor.")));
        panel.Children.Add(Ui.SectionHeader(L.T("节点", "Nodes"), L.T("出站代理节点，可单独测试延迟", "Outbound proxies")));
        panel.Children.Add(_nodePanel);
        panel.Children.Add(Ui.SectionHeader(L.T("代理组", "Groups"), L.T("selector / urltest 组，运行时可切换", "Selector / urltest groups")));
        panel.Children.Add(_groupPanel);
        return Scroll(panel);
    }

    private Control BuildRoutingTab()
    {
        var finalRow = Ui.Row(10,
            Ui.T(L.T("默认出站 final", "Final outbound"), 12.5, Palette.TextSecondary, FontWeight.Medium),
            _finalCombo,
            Ui.Muted(L.T("未匹配任何规则时使用", "Used when no rule matches")));

        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(Ui.Card(finalRow, 14));
        panel.Children.Add(Ui.SectionHeader(L.T("路由规则", "Route rules"),
            L.T("按顺序匹配；嗅探与 DNS 劫持由 GUI 自动保留", "Rules are matched in order"),
            Ui.Btn(L.T("添加规则", "Add rule"), async () => await AddRuleAsync(), "secondary", "plus", true)));
        panel.Children.Add(_rulePanel);
        return Scroll(panel);
    }

    private Control BuildInboundsTab()
    {
        var toolbar = Ui.Row(8,
            Ui.Btn(L.T("添加 Mixed 入站", "Add mixed"), async () => await AddMixedAsync(), "primary", "plus", true),
            Ui.Btn(L.T("添加 TUN 入站", "Add TUN"), async () => await AddTunAsync(), "secondary", "plus", true));

        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(Ui.Card(Ui.T(
            L.T("Mixed 入站同时提供 HTTP 与 SOCKS，是最常用的本地代理入口；TUN 需要管理员权限。",
                "Mixed provides HTTP + SOCKS locally. TUN requires administrator privileges."), 12.5, Palette.TextSecondary), 14));
        panel.Children.Add(toolbar);
        panel.Children.Add(Ui.SectionHeader(L.T("入站", "Inbounds"), null));
        panel.Children.Add(_inboundPanel);
        return Scroll(panel);
    }

    private Control BuildJsonTab()
    {
        var toolbar = Ui.Row(8,
            Ui.Btn(L.T("格式化", "Format"), () => FormatJson(), "secondary", null, true),
            Ui.Btn(L.T("校验", "Validate"), async () => await ValidateJsonAsync(), "secondary", "check", true),
            Ui.Btn(L.T("保存", "Save"), () => SaveJson(), "primary", "check", true),
            Ui.Btn(L.T("重新载入", "Reload"), () => ReloadConfig(), "ghost", "refresh", true));

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(_jsonStatus);
        Grid.SetColumn(toolbar, 1);
        head.Children.Add(toolbar);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var headBorder = new Border { Margin = new Thickness(0, 0, 0, 8), Child = head };
        grid.Children.Add(headBorder);
        Grid.SetRow(_jsonBox, 1);
        _jsonBox.MinHeight = 380;
        grid.Children.Add(_jsonBox);

        var wrapper = new Border { Margin = new Thickness(4, 12, 4, 4), Child = grid };
        return wrapper;
    }

    // ---------------------------------------------------------------- config load

    private void ReloadConfig()
    {
        if (_selected is null) return;
        _loading = true;
        try
        {
            _config = App.Profiles.ReadConfig(_selected.Id);
            _profileName.Text = _selected.Name;
            _profilePath.Text = _selected.FilePath;
            _profilePath.TextTrimming = TextTrimming.CharacterEllipsis;

            _badgeHost.Children.Clear();
            if (App.Core.State == CoreState.Running && App.Core.RunningProfileId == _selected.Id)
                _badgeHost.Children.Add(Ui.Badge(L.T("运行中", "Running"), Palette.Success, Palette.SuccessSoft));
            if (App.Settings.Current.LastProfileId == _selected.Id)
                _badgeHost.Children.Add(Ui.Badge(L.T("当前", "Active"), Palette.Accent, Palette.AccentSoft));
            if (ConfigFactory.HasDetourChain(_config))
                _badgeHost.Children.Add(Ui.Badge(L.T("链式", "Chained"), Palette.Success, Palette.SuccessSoft));

            _startBtn.Content = Ui.T(
                App.Core.State == CoreState.Running && App.Core.RunningProfileId == _selected.Id
                    ? L.T("停止", "Stop") : L.T("启动", "Start"),
                12, Palette.White, FontWeight.Medium);
            _startBtn.IsEnabled = !_busy;

            RebuildNodes();
            RebuildGroups();
            RebuildRules();
            RebuildInbounds();
            _jsonBox.Text = _config.ToJsonString(ProfileService.ConfigJsonOptions);
            _jsonStatus.Text = "";
        }
        catch (Exception ex)
        {
            _jsonBox.Text = "";
            _jsonStatus.Text = ex.Message;
            _jsonStatus.Foreground = Palette.Danger;
        }
        finally
        {
            _loading = false;
        }
    }

    private void SaveConfig()
    {
        if (_selected is null || _config is null) return;
        try
        {
            App.Profiles.WriteConfig(_selected.Id, _config);
            ReloadConfig();
            RebuildList();
        }
        catch (Exception ex)
        {
            _jsonStatus.Text = ex.Message;
            _jsonStatus.Foreground = Palette.Danger;
        }
    }

    private List<JsonObject> Outbounds() => _config is null
        ? new List<JsonObject>()
        : ConfigFactory.Outbounds(_config).OfType<JsonObject>().ToList();

    /// <summary>可作为「经由」的具体节点，排除内置出站与代理组。</summary>
    private List<string> DetourTargets(string? selfTag)
    {
        return Outbounds()
            .Where(ConfigFactory.IsProxyOutbound)
            .Select(o => (string?)o["tag"])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Where(t => !string.Equals(t, selfTag, StringComparison.OrdinalIgnoreCase))
            .Select(t => t!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void RebuildNodes()
    {
        _nodePanel.Children.Clear();
        _latency.Clear();
        var nodes = Outbounds().Where(ConfigFactory.IsProxyOutbound).ToList();
        if (nodes.Count == 0)
        {
            _nodePanel.Children.Add(Ui.EmptyState("server", L.T("还没有节点", "No nodes yet"),
                L.T("添加一个节点或从分享链接导入。", "Add a node or import share links.")));
            return;
        }

        foreach (var node in nodes) _nodePanel.Children.Add(BuildNodeRow(node));
    }

    private Control BuildNodeRow(JsonObject node)
    {
        var tag = (string?)node["tag"] ?? "";
        var type = (string?)node["type"] ?? "";
        var server = (string?)node["server"] ?? "";
        var port = node["server_port"]?.ToString() ?? "";

        var latency = Ui.T("—", 11.5, Palette.TextMuted);
        _latency[tag] = latency;

        var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Ui.Row(7, Ui.T(tag, 13, Palette.TextPrimary, FontWeight.SemiBold),
            Ui.Badge(type, Palette.Accent, Palette.AccentSoft)));

        var serverLine = Ui.Row(8, Ui.Muted($"{server}:{port}"));
        var detour = (string?)node["detour"];
        if (!string.IsNullOrWhiteSpace(detour))
        {
            serverLine.Children.Add(Ui.Badge(L.T($"经 {detour}", $"via {detour}"), Palette.Accent, Palette.AccentSoft));
            var chain = _config is null ? null : ConfigFactory.DetourChain(_config, tag);
            ToolTip.SetTip(serverLine, chain is null
                ? L.T("链路存在循环", "Detour loop")
                : string.Join(" → ", chain));
        }
        left.Children.Add(serverLine);

        var actions = Ui.Row(2,
            latency,
            Ui.IconBtn("timer", L.T("测试延迟", "Test latency"), async () => await TestNodeAsync(node)),
            Ui.IconBtn("edit", L.T("编辑", "Edit"), async () => await EditNodeAsync(node)),
            Ui.IconBtn("trash", L.T("删除", "Delete"), async () => await DeleteNodeAsync(node), true));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(left);
        Grid.SetColumn(actions, 1);
        actions.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(actions);

        return new Border
        {
            Background = Palette.CardBg,
            BorderBrush = Palette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(13, 9),
            Child = grid
        };
    }

    private void RebuildGroups()
    {
        _groupPanel.Children.Clear();
        var groups = Outbounds().Where(o => (string?)o["type"] is "selector" or "urltest").ToList();
        if (groups.Count == 0)
        {
            _groupPanel.Children.Add(Ui.Muted(L.T("没有代理组。", "No groups.")));
            return;
        }

        var isThisRunning = App.Core.State == CoreState.Running && App.Core.RunningProfileId == _selected?.Id;
        foreach (var group in groups)
        {
            var tag = (string?)group["tag"] ?? "";
            var type = (string?)group["type"] ?? "";
            var memberList = (group["outbounds"] as JsonArray)?
                .Select(m => (string?)m)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => m!)
                .ToList() ?? new List<string>();
            var now = (string?)group["default"] ?? (memberList.Count > 0 ? memberList[0] : "");

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            var col = new StackPanel { Spacing = 2 };
            col.Children.Add(Ui.Row(7, Ui.T(tag, 13, Palette.TextPrimary, FontWeight.SemiBold),
                Ui.Badge(type, Palette.TextSecondary, Palette.HoverBg)));
            col.Children.Add(Ui.Muted(L.T($"{memberList.Count} 个成员", $"{memberList.Count} members")));
            grid.Children.Add(col);

            if (type == "selector" && memberList.Count > 0)
            {
                var idx = memberList.FindIndex(m => string.Equals(m, now, StringComparison.OrdinalIgnoreCase));
                var selectorCombo = Ui.Combo(memberList, idx >= 0 ? idx : 0, 170);
                selectorCombo.Margin = new Thickness(0, 0, 6, 0);
                var suppressGroupSelect = false;
                selectorCombo.SelectionChanged += async (_, _) =>
                {
                    if (suppressGroupSelect || _loading) return;
                    if (selectorCombo.SelectedItem is not string chosen || string.IsNullOrWhiteSpace(chosen)) return;
                    if (string.Equals((string?)group["default"], chosen, StringComparison.Ordinal) && !isThisRunning) return;
                    try
                    {
                        group["default"] = chosen;
                        if (App.Core.State == CoreState.Running && App.Core.RunningProfileId == _selected?.Id)
                            await App.Clash.SelectAsync(tag, chosen);
                        SaveConfig();
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"切换代理组失败：{ex.Message}");
                    }
                };
                Grid.SetColumn(selectorCombo, 1);
                grid.Children.Add(selectorCombo);

                if (isThisRunning)
                {
                    _ = LoadSelectorSelectionAsync(tag, memberList, selectorCombo, v => suppressGroupSelect = v);
                }
            }
            else
            {
                var active = Ui.T(string.IsNullOrWhiteSpace(now) ? "" : L.T("当前：", "Now: ") + now, 11.5, Palette.Success);
                active.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(active, 1);
                grid.Children.Add(active);
                if (isThisRunning)
                {
                    _ = LoadGroupSelectionAsync(tag, active);
                }
            }

            var target = Ui.IconBtn("edit", L.T("查看 JSON", "View JSON"), async () =>
            {
                await Dialogs.TextEditorAsync(Host, tag, group.ToJsonString(ProfileService.ConfigJsonOptions), null, true);
            });
            Grid.SetColumn(target, 2);
            grid.Children.Add(target);

            _groupPanel.Children.Add(new Border
            {
                Background = Palette.CardBg,
                BorderBrush = Palette.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(13, 9),
                Child = grid
            });
        }
    }

    private async Task LoadGroupSelectionAsync(string tag, TextBlock target)
    {
        var proxies = await App.Clash.GetProxiesAsync();
        if (proxies is not null && proxies.TryGetValue(tag, out var info) && info.Now is not null)
            Dispatcher.UIThread.Post(() => target.Text = L.T("当前：", "Now: ") + info.Now);
    }

    private async Task LoadSelectorSelectionAsync(string tag, List<string> memberList, ComboBox combo, Action<bool> setSuppress)
    {
        var proxies = await App.Clash.GetProxiesAsync();
        if (proxies is not null && proxies.TryGetValue(tag, out var info) && info.Now is not null)
        {
            var idx = memberList.FindIndex(m => string.Equals(m, info.Now, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    setSuppress(true);
                    try { combo.SelectedIndex = idx; }
                    finally { setSuppress(false); }
                });
            }
        }
    }

    private void RebuildRules()
    {
        _rulePanel.Children.Clear();
        if (_config is null) return;
        var route = ConfigFactory.Route(_config);
        var rules = route["rules"] as JsonArray;
        var tags = Outbounds().Select(o => (string?)o["tag"]).Where(t => t is not null).Select(t => t!).ToList();

        var currentFinal = (string?)route["final"] ?? "";
        _finalCombo.ItemsSource = tags;
        var idx = tags.IndexOf(currentFinal);
        _finalCombo.SelectedIndex = idx >= 0 ? idx : (tags.Count > 0 ? 0 : -1);

        if (rules is null || rules.Count == 0)
        {
            _rulePanel.Children.Add(Ui.EmptyState("rules", L.T("没有路由规则", "No route rules"),
                L.T("所有流量将使用默认出站。", "All traffic uses the final outbound.")));
            return;
        }

        for (var i = 0; i < rules.Count; i++)
        {
            if (rules[i] is not JsonObject rule) continue;
            var index = i;
            var (title, detail, accent) = DescribeRule(rule);
            var left = new StackPanel { Spacing = 3 };
            left.Children.Add(Ui.Row(7, Ui.Badge(title, accent, Palette.AccentSoft), Ui.T(detail, 12.5, Palette.TextSecondary)));
            var summary = Ui.Ellipsis(SummarizeRule(rule), 11.5, Palette.TextMuted);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var col = new StackPanel { Spacing = 3, Children = { left, summary } };
            grid.Children.Add(col);
            var del = Ui.IconBtn("trash", L.T("删除规则", "Delete rule"), async () => await DeleteRuleAsync(index), true);
            Grid.SetColumn(del, 1);
            grid.Children.Add(del);

            _rulePanel.Children.Add(new Border
            {
                Background = Palette.CardBg,
                BorderBrush = Palette.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(13, 9),
                Child = grid
            });
        }
    }

    private static (string title, string detail, IBrush accent) DescribeRule(JsonObject rule)
    {
        var action = (string?)rule["action"] ?? "";
        if (action == "sniff") return ("SNIFF", L.Tr("协议嗅探"), Palette.Success);
        if (action == "hijack-dns") return ("DNS", L.Tr("DNS 劫持"), Palette.Success);
        if (action == "reject") return ("REJECT", L.Tr("拒绝连接"), Palette.Danger);
        if ((string?)rule["type"] == "logical") return ("LOGIC", L.Tr("逻辑规则"), Palette.Warning);
        return ("ROUTE", (string?)rule["outbound"] ?? L.Tr("路由"), Palette.Accent);
    }

    private static string SummarizeRule(JsonObject rule)
    {
        var parts = new List<string>();
        string[] fields = { "domain_suffix", "domain", "domain_keyword", "domain_regex", "ip_cidr", "source_ip_cidr", "port", "source_port", "process_name", "rule_set", "protocol", "inbound" };
        foreach (var field in fields)
        {
            if (rule[field] is JsonArray arr && arr.Count > 0)
            {
                var values = string.Join(", ", arr.Take(3).Select(v => v?.ToString()));
                if (arr.Count > 3) values += " …";
                parts.Add($"{field}: {values}");
            }
        }
        if (rule["ip_is_private"]?.GetValue<bool>() == true) parts.Add("ip_is_private");
        if (rule["action"] is JsonNode action && action.ToString() is "route") parts.Add("→ " + (string?)rule["outbound"]);
        else if (rule["action"] is not null) parts.Add("→ " + rule["action"]!.ToString());
        return parts.Count > 0 ? string.Join("  ·  ", parts) : JsonSerializerShim(rule);
    }

    private static string JsonSerializerShim(JsonObject rule) => rule.ToJsonString().Replace("\n", " ");

    private void RebuildInbounds()
    {
        _inboundPanel.Children.Clear();
        var inbounds = _config is null ? new List<JsonObject>() : ConfigFactory.Inbounds(_config).OfType<JsonObject>().ToList();
        if (inbounds.Count == 0)
        {
            _inboundPanel.Children.Add(Ui.EmptyState("server", L.T("没有入站", "No inbounds"),
                L.T("至少需要一个 Mixed 入站才能本地代理。", "Add a mixed inbound for local proxying.")));
            return;
        }

        foreach (var inbound in inbounds)
        {
            var type = (string?)inbound["type"] ?? "";
            var tag = (string?)inbound["tag"] ?? "";
            var listen = (string?)inbound["listen"] ?? "::";
            var port = inbound["listen_port"]?.ToString() ?? "—";
            var detail = type == "tun" ? L.T("TUN 模式", "TUN mode") : $"{listen}:{port}";

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var col = new StackPanel { Spacing = 2 };
            col.Children.Add(Ui.Row(7, Ui.T(tag, 13, Palette.TextPrimary, FontWeight.SemiBold),
                Ui.Badge(type, Palette.Accent, Palette.AccentSoft)));
            col.Children.Add(Ui.Muted(detail));
            grid.Children.Add(col);

            var del = Ui.IconBtn("trash", L.T("删除入站", "Delete inbound"), async () => await DeleteInboundAsync(inbound));
            Grid.SetColumn(del, 1);
            grid.Children.Add(del);

            _inboundPanel.Children.Add(new Border
            {
                Background = Palette.CardBg,
                BorderBrush = Palette.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(13, 9),
                Child = grid
            });
        }
    }

    // ---------------------------------------------------------------- node actions

    private async Task AddNodeAsync()
    {
        if (_config is null) return;
        var tags = Outbounds().Select(o => (string?)o["tag"]).Where(t => t is not null).Select(t => t!) ;
        var dialog = new NodeEditorDialog(null, tags, DetourTargets(null));
        var result = await dialog.ShowDialog<JsonObject?>(Host);
        if (result is null) return;
        ConfigFactory.AddOutbound(_config, result);
        if (!await EnsureDetoursValidAsync()) return;
        if (ConfigFactory.GetDetour(result) is { Length: > 0 })
            ConfigFactory.ActivateOutbound(_config, (string?)result["tag"] ?? "");
        SaveConfig();
    }

    private async Task EditNodeAsync(JsonObject node)
    {
        if (_config is null) return;
        var tags = Outbounds().Select(o => (string?)o["tag"]).Where(t => t is not null).Select(t => t!) ;
        var dialog = new NodeEditorDialog((JsonObject)node.DeepClone(), tags, DetourTargets((string?)node["tag"]));
        var result = await dialog.ShowDialog<JsonObject?>(Host);
        if (result is null) return;

        var oldTag = (string?)node["tag"] ?? "";
        var newTag = (string?)result["tag"] ?? oldTag;
        var array = ConfigFactory.Outbounds(_config);
        var index = array.IndexOf(node);
        if (index >= 0) array[index] = result;

        ConfigFactory.RenameOutboundReferences(_config, oldTag, newTag);
        if (!await EnsureDetoursValidAsync()) return;
        if (ConfigFactory.GetDetour(result) is { Length: > 0 })
            ConfigFactory.ActivateOutbound(_config, newTag);
        SaveConfig();
    }

    /// <summary>保存前校验链路；有问题时丢弃未保存的改动并提示。</summary>
    private async Task<bool> EnsureDetoursValidAsync()
    {
        if (_config is null) return false;
        var issues = ConfigFactory.ValidateDetours(_config);
        if (issues.Count == 0) return true;

        ReloadConfig();
        await Dialogs.MessageAsync(Host, L.T("链路配置有问题", "Invalid detour chain"),
            string.Join("\n", issues), true);
        return false;
    }

    private async Task DeleteNodeAsync(JsonObject node)
    {
        if (_config is null) return;
        var tag = (string?)node["tag"] ?? "";
        if (App.Settings.Current.ConfirmDelete)
        {
            var ok = await Dialogs.ConfirmAsync(Host, L.T("删除节点", "Delete node"),
                L.T($"确定删除“{tag}”吗？相关组与规则引用会一并清理。", $"Delete \"{tag}\"? References will be cleaned up."),
                L.T("删除", "Delete"));
            if (!ok) return;
        }

        var array = ConfigFactory.Outbounds(_config);
        array.Remove(node);
        ConfigFactory.RemoveOutboundReferences(_config, tag);
        SaveConfig();
    }

    private async Task TestNodeAsync(JsonObject node)
    {
        var tag = (string?)node["tag"] ?? "";
        if (!_latency.TryGetValue(tag, out var label)) return;
        label.Text = "…";
        label.Foreground = Palette.TextMuted;

        if (App.Core.State == CoreState.Running && App.Core.RunningProfileId == _selected?.Id)
        {
            var (delay, error) = await App.Clash.GetDelayAsync(tag, App.Settings.Current.DelayTestUrl, App.Settings.Current.DelayTimeoutMs);
            if (delay > 0)
            {
                label.Text = $"{delay} ms";
                label.Foreground = delay < 300 ? Palette.Success : delay < 800 ? Palette.Warning : Palette.Danger;
            }
            else
            {
                label.Text = L.T("失败", "Failed");
                label.Foreground = Palette.Danger;
                ToolTip.SetTip(label, error);
            }
            return;
        }

        var server = (string?)node["server"] ?? "";
        var port = int.TryParse(node["server_port"]?.ToString(), out var p) ? p : 0;
        var ms = await TcpPingAsync(server, port, 3000);
        label.Text = ms > 0 ? $"{ms} ms (TCP)" : L.T("不可达", "Unreachable");
        label.Foreground = ms > 0 ? (ms < 300 ? Palette.Success : Palette.Warning) : Palette.Danger;
        ToolTip.SetTip(label, L.T("内核未运行，仅测试 TCP 连通性", "Core not running; TCP ping only"));
    }

    private async Task TestAllAsync()
    {
        if (_config is null) return;
        foreach (var node in Outbounds().Where(ConfigFactory.IsProxyOutbound).ToList())
        {
            await TestNodeAsync(node);
            await Task.Delay(80);
        }
    }

    private static async Task<long> TcpPingAsync(string host, int port, int timeoutMs)
    {
        if (string.IsNullOrWhiteSpace(host) || port <= 0) return -1;
        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = new CancellationTokenSource(timeoutMs);
            await client.ConnectAsync(host, port, cts.Token);
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }
        catch
        {
            return -1;
        }
    }

    private async Task ImportLinksAsync()
    {
        if (_config is null) return;
        var text = await Dialogs.TextEditorAsync(Host, L.T("从分享链接导入", "Import share links"), "",
            L.T("每行一个链接，支持 ss:// vmess:// vless:// trojan:// hysteria2:// tuic://", "One link per line"));
        if (string.IsNullOrWhiteSpace(text)) return;

        var nodes = LinkParser.ParseMany(text, out var errors);
        if (nodes.Count == 0)
        {
            await Dialogs.MessageAsync(Host, L.T("导入失败", "Import failed"),
                errors.Count > 0 ? string.Join('\n', errors) : L.T("没有识别到有效链接。", "No valid links."), true);
            return;
        }

        foreach (var node in nodes)
        {
            var ob = (JsonObject)node.Outbound.DeepClone();
            ob["tag"] = ConfigFactory.UniqueTag(_config, node.Tag);
            ConfigFactory.AddOutbound(_config, ob);
        }
        SaveConfig();
        await Dialogs.MessageAsync(Host, L.T("导入完成", "Imported"),
            L.T($"已导入 {nodes.Count} 个节点。" + (errors.Count > 0 ? $"\n跳过 {errors.Count} 条无法解析的链接。" : ""),
                $"Imported {nodes.Count} nodes."));
    }

    // ---------------------------------------------------------------- route actions

    private void OnFinalChanged()
    {
        if (_loading || _config is null) return;
        var tag = _finalCombo.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(tag)) return;
        var route = ConfigFactory.Route(_config);
        if ((string?)route["final"] == tag) return;
        route["final"] = tag;
        SaveConfig();
    }

    private async Task AddRuleAsync()
    {
        if (_config is null) return;
        var tags = Outbounds().Select(o => (string?)o["tag"]).Where(t => t is not null).Select(t => t!) ;
        var dialog = new RuleEditorDialog(tags, null);
        var result = await dialog.ShowDialog<JsonObject?>(Host);
        if (result is null) return;
        var route = ConfigFactory.Route(_config);
        var rules = route["rules"] as JsonArray ?? new JsonArray();
        if (route["rules"] is null) route["rules"] = rules;
        rules.Add(result);
        SaveConfig();
    }

    private async Task DeleteRuleAsync(int index)
    {
        if (_config is null) return;
        var route = ConfigFactory.Route(_config);
        if (route["rules"] is not JsonArray rules || index < 0 || index >= rules.Count) return;
        if (App.Settings.Current.ConfirmDelete)
        {
            var ok = await Dialogs.ConfirmAsync(Host, L.T("删除规则", "Delete rule"),
                L.T("确定删除这条路由规则吗？", "Delete this route rule?"), L.T("删除", "Delete"));
            if (!ok) return;
        }
        rules.RemoveAt(index);
        SaveConfig();
    }

    // ---------------------------------------------------------------- inbound actions

    private async Task AddMixedAsync()
    {
        if (_config is null) return;
        var suggested = ConfigFactory.SuggestPort(_config, App.Settings.Current.MixedPort);
        var text = await Dialogs.PromptAsync(Host, L.T("添加 Mixed 入站", "Add mixed inbound"),
            L.T("监听端口", "Listen port"), suggested.ToString());
        if (!int.TryParse(text, out var port) || port is <= 0 or > 65535) return;

        var inbounds = ConfigFactory.Inbounds(_config);
        if (_config["inbounds"] is null) _config["inbounds"] = inbounds;
        var tag = "mixed-in";
        var i = 2;
        while (inbounds.OfType<JsonObject>().Any(o => (string?)o["tag"] == tag)) tag = $"mixed-in-{i++}";
        var listen = App.Settings.Current.AllowLan ? "0.0.0.0" : "127.0.0.1";
        var inbound = ConfigFactory.MixedInbound(port, listen);
        inbound["tag"] = tag;
        inbounds.Add(inbound);
        SaveConfig();
    }

    private async Task AddTunAsync()
    {
        if (_config is null) return;
        if (!AdminHelper.IsElevated())
        {
            if (OperatingSystem.IsWindows())
            {
                var elevate = await Dialogs.ConfirmAsync(Host, L.T("需要管理员权限", "Administrator required"),
                    L.T("TUN 模式需要管理员权限。是否以管理员身份重启？", "TUN requires administrator rights. Restart elevated?"),
                    L.T("重启", "Restart"), false);
                if (elevate && AdminHelper.RestartElevated(Array.Empty<string>())) Host.Shutdown();
            }
            else
            {
                await Dialogs.MessageAsync(Host, L.T("需要 root 权限", "Root privileges required"),
                    L.T("TUN 模式需要 root 权限，请使用 sudo 启动应用。", "TUN requires root privileges. Please launch the app with sudo."),
                    true);
            }
            return;
        }

        var inbounds = ConfigFactory.Inbounds(_config);
        if (_config["inbounds"] is null) _config["inbounds"] = inbounds;
        if (inbounds.OfType<JsonObject>().Any(o => (string?)o["type"] == "tun"))
        {
            await Dialogs.MessageAsync(Host, L.T("已存在 TUN", "TUN already exists"),
                L.T("当前配置已经包含 TUN 入站。", "This profile already has a TUN inbound."));
            return;
        }
        inbounds.Add(ConfigFactory.TunInbound(App.Settings.Current.TunAutoRoute, App.Settings.Current.TunStrictRoute));
        SaveConfig();
    }

    private async Task DeleteInboundAsync(JsonObject inbound)
    {
        if (_config is null) return;
        var tag = (string?)inbound["tag"] ?? "";
        var ok = await Dialogs.ConfirmAsync(Host, L.T("删除入站", "Delete inbound"),
            L.T($"确定删除入站“{tag}”吗？", $"Delete inbound \"{tag}\"?"), L.T("删除", "Delete"));
        if (!ok) return;
        ConfigFactory.Inbounds(_config).Remove(inbound);
        SaveConfig();
    }

    // ---------------------------------------------------------------- json actions

    private void FormatJson()
    {
        try
        {
            var node = JsonNode.Parse(_jsonBox.Text ?? "") ?? throw new FormatException("内容为空。");
            _jsonBox.Text = node.ToJsonString(ProfileService.ConfigJsonOptions);
            _jsonStatus.Text = L.T("已格式化", "Formatted");
            _jsonStatus.Foreground = Palette.Success;
        }
        catch (Exception ex)
        {
            _jsonStatus.Text = ex.Message;
            _jsonStatus.Foreground = Palette.Danger;
        }
    }

    private async Task ValidateJsonAsync()
    {
        var (ok, message) = await App.Core.CheckTextAsync(_jsonBox.Text ?? "");
        _jsonStatus.Text = message;
        _jsonStatus.Foreground = ok ? Palette.Success : Palette.Danger;
    }

    private void SaveJson()
    {
        if (_selected is null) return;
        try
        {
            var config = JsonNode.Parse(_jsonBox.Text ?? "") as JsonObject ?? throw new FormatException("根节点必须是 JSON 对象。");
            App.Profiles.WriteConfig(_selected.Id, config);
            _config = config;
            _jsonStatus.Text = L.T("已保存", "Saved");
            _jsonStatus.Foreground = Palette.Success;
            ReloadConfig();
            RebuildList();
        }
        catch (Exception ex)
        {
            _jsonStatus.Text = ex.Message;
            _jsonStatus.Foreground = Palette.Danger;
        }
    }

    // ---------------------------------------------------------------- profile actions

    private async Task NewProfileAsync(bool initialChained = false)
    {
        var dialog = ChainProfileDialog.CreateNew(initialChained);
        var result = await dialog.ShowDialog<ChainDialogResult?>(Host);
        if (result is null) return;
        await ApplyChainDialogResultAsync(result);
    }

    private async Task ConfigureChainAsync()
    {
        if (_selected is null || _config is null) return;
        var dialog = ChainProfileDialog.ConfigureExisting(_selected.Id, _selected.Name, _config);
        var result = await dialog.ShowDialog<ChainDialogResult?>(Host);
        if (result is null) return;
        await ApplyChainDialogResultAsync(result);
    }

    private async Task ApplyChainDialogResultAsync(ChainDialogResult result)
    {
        var listen = App.Settings.Current.AllowLan ? "0.0.0.0" : "127.0.0.1";
        switch (result.Outcome)
        {
            case ChainDialogOutcome.CreateNewEmpty:
            {
                var config = ConfigFactory.CreateDefault(
                    App.Settings.Current.MixedPort,
                    App.Settings.Current.ClashPort,
                    App.Settings.Current.ClashSecret,
                    listen);
                var profile = App.Profiles.Create(result.ProfileName, config);
                SelectProfile(profile);
                break;
            }
            case ChainDialogOutcome.CreateNewChained:
            {
                var hops = result.Hops.Select(h => h.Outbound).ToList();
                var config = ConfigFactory.CreateChainedProfile(
                    hops,
                    App.Settings.Current.MixedPort,
                    App.Settings.Current.ClashPort,
                    App.Settings.Current.ClashSecret,
                    listen);
                var issues = ConfigFactory.ValidateDetours(config);
                if (issues.Count > 0)
                {
                    await Dialogs.MessageAsync(Host, L.T("链路配置有问题", "Invalid detour chain"),
                        string.Join("\n", issues), true);
                    return;
                }
                var profile = App.Profiles.Create(result.ProfileName, config);
                SelectProfile(profile);
                break;
            }
            case ChainDialogOutcome.ApplyToCurrent:
            {
                if (_config is null) return;
                ConfigFactory.ApplyChainToProfile(_config, result.Hops);
                if (!await EnsureDetoursValidAsync()) return;
                SaveConfig();
                break;
            }
        }
    }

    private async Task ImportAsync()
    {
        var files = await Host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L.T("导入 sing-box 配置", "Import sing-box config"),
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } }
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var profile = App.Profiles.Import(path);
            SelectProfile(profile);
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(Host, L.T("导入失败", "Import failed"), ex.Message, true);
        }
    }

    private async Task DuplicateAsync()
    {
        if (_selected is null) return;
        var profile = App.Profiles.Duplicate(_selected.Id);
        SelectProfile(profile);
    }

    private async Task RenameAsync()
    {
        if (_selected is null) return;
        var name = await Dialogs.PromptAsync(Host, L.T("重命名", "Rename"), L.T("新名称", "New name"), _selected.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        App.Profiles.Rename(_selected.Id, name);
        RebuildList();
        ReloadConfig();
    }

    private async Task DeleteAsync()
    {
        if (_selected is null) return;
        if (App.Settings.Current.ConfirmDelete)
        {
            var ok = await Dialogs.ConfirmAsync(Host, L.T("删除配置", "Delete profile"),
                L.T($"确定删除“{_selected.Name}”吗？此操作不可撤销。", $"Delete \"{_selected.Name}\"? This cannot be undone."),
                L.T("删除", "Delete"));
            if (!ok) return;
        }
        if (App.Core.RunningProfileId == _selected.Id) await Host.StopCurrentAsync();
        var id = _selected.Id;
        App.Profiles.Delete(id);
        _selected = null;
        SelectFirst();
        RebuildList();
    }

    private async Task ToggleStartAsync()
    {
        if (_selected is null || _busy) return;
        _busy = true;
        _startBtn.IsEnabled = false;
        try
        {
            if (App.Core.State == CoreState.Running)
            {
                await Host.StopCurrentAsync();
            }
            else
            {
                await Host.StartCurrentAsync();
            }
        }
        finally
        {
            _busy = false;
            ReloadConfig();
        }
    }

    // ---------------------------------------------------------------- events

    private void OnProfilesChanged() => Dispatcher.UIThread.Post(() =>
    {
        RebuildList();
        if (_selected is not null && App.Profiles.Get(_selected.Id) is null)
        {
            _selected = null;
            SelectFirst();
        }
        else if (_selected is not null)
        {
            _profileName.Text = _selected.Name;
            _profilePath.Text = _selected.FilePath;
        }
    });

    private void OnCoreState(CoreState state) => Dispatcher.UIThread.Post(() =>
    {
        if (_selected is not null) ReloadConfig();
    });

    private void OnSettingsChanged() => Dispatcher.UIThread.Post(RebuildList);

    public override void Dispose()
    {
        App.Profiles.Changed -= OnProfilesChanged;
        App.Core.StateChanged -= OnCoreState;
        App.Settings.Changed -= OnSettingsChanged;
    }
}
