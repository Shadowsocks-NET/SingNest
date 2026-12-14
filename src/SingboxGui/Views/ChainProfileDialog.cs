using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text.Json.Nodes;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views;

public enum ChainDialogOutcome
{
    CreateNewEmpty,
    CreateNewChained,
    ApplyToCurrent
}

public sealed record ChainDialogResult(
    ChainDialogOutcome Outcome,
    string ProfileName,
    IReadOnlyList<(JsonObject Outbound, string? ExistingTag)> Hops);

/// <summary>新建配置（可选标准配置或节点连节点）与已有配置的节点连节点向导。</summary>
public sealed class ChainProfileDialog : Window
{
    private sealed record NodeCandidate(
        string Display,
        JsonObject Outbound,
        string? ExistingTagInTarget,
        string SourceLabel);

    private sealed class HopEntry
    {
        public JsonObject? Outbound { get; set; }
        public string? ExistingTag { get; set; }
        public string SourceLabel { get; set; } = "";
        public int CandidateIndex { get; set; } = 0;
    }

    private readonly bool _isNewMode;
    private readonly string? _targetProfileId;
    private readonly string? _targetProfileName;
    private readonly JsonObject? _targetConfig;
    private readonly HashSet<string> _targetTags = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<NodeCandidate> _candidates = new();
    private readonly List<HopEntry> _hops = new();
    private bool _candidatesLoaded;

    private readonly TextBox? _nameBox;
    private readonly ComboBox? _modeCombo;
    private readonly Control? _emptyHintCard;
    private readonly StackPanel _chainSection;
    private readonly StackPanel _hopsPanel;
    private readonly Border _previewCard;
    private readonly TextBlock _previewText;
    private readonly TextBlock _error;
    private readonly Button _primaryBtn;

    public ChainDialogResult? Result { get; private set; }

    /// <summary>用于“新建配置”（标准 / 节点连节点选项）或“新建节点连节点配置”。</summary>
    public static ChainProfileDialog CreateNew(bool initialChained = false)
        => new(isNewMode: true, initialChained: initialChained, targetProfileId: null, targetProfileName: null, targetConfig: null);

    /// <summary>用于为当前配置设置节点连节点链路（支持应用到当前配置或另存为新配置）。</summary>
    public static ChainProfileDialog ConfigureExisting(string profileId, string profileName, JsonObject config)
        => new(isNewMode: false, initialChained: true, targetProfileId: profileId, targetProfileName: profileName, targetConfig: config);

    private ChainProfileDialog(
        bool isNewMode,
        bool initialChained,
        string? targetProfileId,
        string? targetProfileName,
        JsonObject? targetConfig)
    {
        _isNewMode = isNewMode;
        _targetProfileId = targetProfileId;
        _targetProfileName = targetProfileName;
        _targetConfig = targetConfig;

        Title = isNewMode
            ? (initialChained ? L.T("新建节点连节点配置", "New node-to-node profile") : L.T("新建配置", "New profile"))
            : L.T($"节点连节点 · {targetProfileName}", $"Node-to-node · {targetProfileName}");
        Width = 660;
        Height = isNewMode && !initialChained ? 360 : 680;
        MinWidth = 580;
        MinHeight = 320;
        CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Palette.Bg;
        FontFamily = Ui.UiFont;
        if (SingboxGui.App.MainWindow is { Icon: not null } mw) Icon = mw.Icon;

        // 已有配置或直接进入链式模式时才读取各配置与订阅节点，标准新建保持轻量
        if (!isNewMode || initialChained) EnsureCandidatesLoaded();
        InitHops(targetConfig);

        _hopsPanel = new StackPanel { Spacing = 10 };
        _previewText = Ui.T("", 12.5, Palette.TextPrimary, FontWeight.Medium);
        _previewCard = new Border
        {
            Background = Palette.AccentSoft,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 10),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    _previewText,
                    Ui.Muted(L.T(
                        "流量路径：本地入站 → 第 1 跳（前置） → … → 末跳（落地） → 目标站点",
                        "Traffic path: Inbound → Hop 1 (entry) → … → Last hop (exit) → Destination"))
                }
            }
        };

        var addHopBtn = Ui.Btn(L.T("添加一跳", "Add hop"), AddHop, "secondary", "plus", true);
        var hopsHeader = Ui.SectionHeader(
            L.T("节点链路（按顺序连接）", "Node chain (in order)"),
            L.T("可从已有配置、订阅或分享链接中选择；末跳将自动设为默认出站",
                "Pick from profiles, subscriptions or share links; the last hop becomes active"),
            addHopBtn);

        _chainSection = new StackPanel { Spacing = 12 };
        _chainSection.Children.Add(hopsHeader);
        _chainSection.Children.Add(_hopsPanel);
        _chainSection.Children.Add(_previewCard);

        var body = new StackPanel { Spacing = 14 };
        if (isNewMode)
        {
            var defaultName = initialChained
                ? L.T("链式代理配置", "Chained profile")
                : L.T("我的配置", "My profile");
            _nameBox = Ui.Input(L.T("例如：香港中转 → 美国落地", "e.g. HK -> US chain"), defaultName);
            _modeCombo = Ui.Combo(new[]
            {
                L.T("标准配置（空白）", "Standard profile (empty)"),
                L.T("节点连节点（链式代理）", "Node-to-node (chained proxy)")
            }, initialChained ? 1 : 0);

            var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            var nameField = Ui.Field(L.T("配置名称", "Profile name"), _nameBox);
            var modeField = Ui.Field(L.T("配置文件类型", "Profile type"), _modeCombo);
            Grid.SetColumn(modeField, 1);
            modeField.Margin = new Thickness(12, 0, 0, 0);
            topGrid.Children.Add(nameField);
            topGrid.Children.Add(modeField);
            body.Children.Add(topGrid);

            _emptyHintCard = Ui.Card(Ui.T(
                L.T("创建一个包含基础 DNS、Mixed 入站与默认路由规则的标准 sing-box 配置文件，可随后添加节点或订阅。",
                    "Creates a standard sing-box profile with default DNS, mixed inbound and route rules."),
                12.5, Palette.TextSecondary), 14);
            body.Children.Add(_emptyHintCard);
            body.Children.Add(_chainSection);

            _modeCombo.SelectionChanged += (_, _) =>
            {
                if (IsChainedMode) EnsureCandidatesLoaded();
                UpdateModeVisibility();
                RebuildHops();
            };
        }
        else
        {
            body.Children.Add(_chainSection);
        }

        var scroll = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 6, 0)
        };

        _error = Ui.T("", 12, Palette.Danger);
        _error.IsVisible = false;

        var cancelBtn = Ui.Btn(L.T("取消", "Cancel"), () => Close(), "secondary");
        _primaryBtn = Ui.Btn(
            isNewMode ? L.T("创建配置", "Create profile") : L.T("应用到当前配置", "Apply to profile"),
            (Action?)null, "primary", "check");
        _primaryBtn.Click += (_, _) => SubmitPrimary();

        StackPanel footerButtons;
        if (isNewMode)
        {
            footerButtons = Ui.Row(8, cancelBtn, _primaryBtn);
        }
        else
        {
            var saveAsBtn = Ui.Btn(L.T("另存为新配置", "Save as new"), async () => await SaveAsNewAsync(), "secondary", "plus");
            footerButtons = Ui.Row(8, cancelBtn, saveAsBtn, _primaryBtn);
        }

        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footerGrid.Children.Add(_error);
        Grid.SetColumn(footerButtons, 1);
        footerGrid.Children.Add(footerButtons);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(22)
        };
        var titleText = isNewMode
            ? L.T("新建配置文件", "New configuration profile")
            : L.T("节点连节点配置", "Node-to-node chain configuration");
        root.Children.Add(Ui.T(titleText, 16, Palette.TextPrimary, FontWeight.SemiBold));
        Grid.SetRow(scroll, 1);
        scroll.Margin = new Thickness(0, 14, 0, 14);
        root.Children.Add(scroll);
        Grid.SetRow(footerGrid, 2);
        root.Children.Add(footerGrid);
        Content = root;

        RebuildHops();
        UpdateModeVisibility();
    }

    private bool IsChainedMode => !_isNewMode || (_modeCombo?.SelectedIndex ?? 0) == 1;

    private void UpdateModeVisibility()
    {
        if (!_isNewMode) return;
        var chained = IsChainedMode;
        if (_emptyHintCard is not null) _emptyHintCard.IsVisible = !chained;
        _chainSection.IsVisible = chained;
        Height = chained ? 680 : 340;

        if (_nameBox is not null)
        {
            var current = _nameBox.Text?.Trim() ?? "";
            var stdDefault = L.T("我的配置", "My profile");
            var chainDefault = L.T("链式代理配置", "Chained profile");
            if (chained && (current == stdDefault || string.IsNullOrEmpty(current)))
                _nameBox.Text = chainDefault;
            else if (!chained && current == chainDefault)
                _nameBox.Text = stdDefault;
        }
        _error.IsVisible = false;
    }

    private void EnsureCandidatesLoaded()
    {
        if (_candidatesLoaded) return;
        _candidatesLoaded = true;
        LoadCandidates(_targetProfileId, _targetConfig);
    }

    private void LoadCandidates(string? targetProfileId, JsonObject? targetConfig)
    {
        _candidates.Clear();
        _targetTags.Clear();

        if (targetConfig is not null)
        {
            foreach (var ob in ConfigFactory.Outbounds(targetConfig).OfType<JsonObject>())
            {
                var tag = (string?)ob["tag"];
                if (!string.IsNullOrWhiteSpace(tag)) _targetTags.Add(tag);
                if (!ConfigFactory.IsProxyOutbound(ob) || string.IsNullOrWhiteSpace(tag)) continue;
                _candidates.Add(new NodeCandidate(
                    $"[{L.T("当前配置", "Current")}] {tag} ({ConfigFactory.DescribeOutbound(ob)})",
                    (JsonObject)ob.DeepClone(),
                    tag,
                    L.T("当前配置", "Current profile")));
            }
        }

        var app = AppServices.Current;
        foreach (var profile in app.Profiles.Profiles)
        {
            if (string.Equals(profile.Id, targetProfileId, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var cfg = app.Profiles.ReadConfig(profile.Id);
                foreach (var ob in ConfigFactory.Outbounds(cfg).OfType<JsonObject>())
                {
                    var tag = (string?)ob["tag"];
                    if (!ConfigFactory.IsProxyOutbound(ob) || string.IsNullOrWhiteSpace(tag)) continue;
                    _candidates.Add(new NodeCandidate(
                        $"[{L.T("配置", "Profile")}: {profile.Name}] {tag} ({ConfigFactory.DescribeOutbound(ob)})",
                        (JsonObject)ob.DeepClone(),
                        null,
                        $"{L.T("配置", "Profile")}: {profile.Name}"));
                }
            }
            catch { }
        }

        foreach (var sub in app.Subscriptions.Items)
        {
            foreach (var node in app.Subscriptions.GetPreviewNodes(sub.Id))
            {
                _candidates.Add(new NodeCandidate(
                    $"[{L.T("订阅", "Sub")}: {sub.Name}] {node.Tag} ({node.Type} · {node.Endpoint})",
                    (JsonObject)node.Outbound.DeepClone(),
                    null,
                    $"{L.T("订阅", "Sub")}: {sub.Name}"));
            }
        }
    }

    private void InitHops(JsonObject? targetConfig)
    {
        _hops.Clear();
        if (targetConfig is not null)
        {
            var outbounds = ConfigFactory.Outbounds(targetConfig).OfType<JsonObject>().ToList();
            var seedTag = ConfigFactory.ActiveOutboundTag(targetConfig);
            List<string>? chain = null;
            if (!string.IsNullOrWhiteSpace(seedTag))
                chain = ConfigFactory.DetourChain(targetConfig, seedTag);

            if (chain is not { Count: >= 2 })
            {
                var chainedNode = outbounds.FirstOrDefault(o =>
                    ConfigFactory.IsProxyOutbound(o) && !string.IsNullOrWhiteSpace((string?)o["detour"]));
                var tag = (string?)chainedNode?["tag"];
                if (!string.IsNullOrWhiteSpace(tag))
                    chain = ConfigFactory.DetourChain(targetConfig, tag);
            }

            if (chain is { Count: >= 2 })
            {
                var resolved = new List<HopEntry>();
                foreach (var tag in chain)
                {
                    var ob = ConfigFactory.FindOutbound(targetConfig, tag);
                    if (ob is null || !ConfigFactory.IsProxyOutbound(ob)) { resolved.Clear(); break; }
                    var candidateIdx = _candidates.FindIndex(c =>
                        string.Equals(c.ExistingTagInTarget, tag, StringComparison.OrdinalIgnoreCase));
                    resolved.Add(new HopEntry
                    {
                        Outbound = (JsonObject)ob.DeepClone(),
                        ExistingTag = tag,
                        SourceLabel = L.T("当前配置", "Current profile"),
                        CandidateIndex = candidateIdx >= 0 ? candidateIdx + 1 : 0
                    });
                }
                if (resolved.Count >= 2)
                {
                    _hops.AddRange(resolved);
                    return;
                }
            }
        }

        _hops.Add(new HopEntry());
        _hops.Add(new HopEntry());
    }

    private void RebuildHops()
    {
        _hopsPanel.Children.Clear();
        var options = new List<string> { L.T("从已有配置 / 订阅选择节点…", "Pick from profiles / subscriptions…") };
        options.AddRange(_candidates.Select(c => c.Display));

        for (var i = 0; i < _hops.Count; i++)
        {
            var index = i;
            var hop = _hops[i];
            var roleText = i == 0
                ? L.T($"第 {i + 1} 跳 · 前置 / 入口节点", $"Hop {i + 1} · Entry / upstream")
                : i == _hops.Count - 1
                    ? L.T($"第 {i + 1} 跳 · 落地 / 出口节点", $"Hop {i + 1} · Exit / landing")
                    : L.T($"第 {i + 1} 跳 · 中继节点", $"Hop {i + 1} · Relay");

            var roleBadge = Ui.Badge(roleText, i == 0 ? Palette.Success : Palette.Accent,
                i == 0 ? Palette.SuccessSoft : Palette.AccentSoft);

            var moveUp = Ui.Btn("↑", () => MoveHop(index, -1), "ghost", null, true);
            moveUp.IsEnabled = index > 0;
            ToolTip.SetTip(moveUp, L.T("上移", "Move up"));

            var moveDown = Ui.Btn("↓", () => MoveHop(index, 1), "ghost", null, true);
            moveDown.IsEnabled = index < _hops.Count - 1;
            ToolTip.SetTip(moveDown, L.T("下移", "Move down"));

            var removeBtn = Ui.IconBtn("trash", L.T("移除此跳", "Remove hop"), () => RemoveHop(index), true);
            removeBtn.IsVisible = _hops.Count > 2;

            var topLeft = Ui.Row(8, roleBadge);
            if (index > 0)
                topLeft.Children.Add(Ui.Muted(L.T($"经由第 {index} 跳连接", $"Via hop {index}")));

            var topRight = Ui.Row(4, moveUp, moveDown, removeBtn);
            var headerRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            headerRow.Children.Add(topLeft);
            Grid.SetColumn(topRight, 1);
            headerRow.Children.Add(topRight);

            var combo = Ui.Combo(options, Math.Clamp(hop.CandidateIndex, 0, options.Count - 1));
            combo.HorizontalAlignment = HorizontalAlignment.Stretch;
            combo.SelectionChanged += (_, _) =>
            {
                var sel = combo.SelectedIndex;
                if (sel <= 0 || sel - 1 >= _candidates.Count) return;
                var picked = _candidates[sel - 1];
                hop.Outbound = (JsonObject)picked.Outbound.DeepClone();
                hop.ExistingTag = picked.ExistingTagInTarget;
                hop.SourceLabel = picked.SourceLabel;
                hop.CandidateIndex = sel;
                RebuildHops();
            };

            var linkBtn = Ui.Btn(L.T("链接", "Link"), async () => await PasteLinkForHopAsync(index), "secondary", "link", true);
            ToolTip.SetTip(linkBtn, L.T("粘贴分享链接（ss / vmess / vless / trojan / hy2 / tuic / socks / http）", "Paste share link"));

            var editBtn = Ui.Btn(hop.Outbound is null ? L.T("手动新建", "Manual") : L.T("编辑", "Edit"),
                async () => await EditHopAsync(index), "secondary", "edit", true);

            var pickRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            pickRow.Children.Add(combo);
            Grid.SetColumn(linkBtn, 1);
            linkBtn.Margin = new Thickness(8, 0, 0, 0);
            pickRow.Children.Add(linkBtn);
            Grid.SetColumn(editBtn, 2);
            editBtn.Margin = new Thickness(6, 0, 0, 0);
            pickRow.Children.Add(editBtn);

            Control summaryRow;
            if (hop.Outbound is null)
            {
                summaryRow = Ui.Muted(L.T("尚未选择节点：可从下拉框选取、粘贴分享链接或手动新建。",
                    "No node selected yet: pick from list, paste a link, or create manually."));
            }
            else
            {
                var tag = (string?)hop.Outbound["tag"] ?? L.T("未命名", "Unnamed");
                var desc = ConfigFactory.DescribeOutbound(hop.Outbound);
                var parts = Ui.Row(8,
                    Ui.T(tag, 13, Palette.TextPrimary, FontWeight.SemiBold),
                    Ui.Badge(desc, Palette.TextSecondary, Palette.HoverBg));
                if (!string.IsNullOrWhiteSpace(hop.SourceLabel))
                    parts.Children.Add(Ui.Muted(hop.SourceLabel));
                summaryRow = parts;
            }

            var cardContent = new StackPanel { Spacing = 8 };
            cardContent.Children.Add(headerRow);
            cardContent.Children.Add(pickRow);
            cardContent.Children.Add(summaryRow);

            _hopsPanel.Children.Add(Ui.Card(cardContent, 12));
        }

        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (_hops.All(h => h.Outbound is not null))
        {
            var labels = _hops.Select(h =>
            {
                var tag = (string?)h.Outbound!["tag"] ?? "?";
                var type = (string?)h.Outbound["type"] ?? "?";
                return $"{tag} ({type})";
            });
            _previewText.Text = L.T("链路预览：", "Chain preview: ") + string.Join("  →  ", labels);
            _previewText.Foreground = Palette.Accent;
        }
        else
        {
            var ready = _hops.Count(h => h.Outbound is not null);
            _previewText.Text = L.T(
                $"链路预览：已配置 {ready} / {_hops.Count} 跳，请补全全部节点。",
                $"Chain preview: {ready} / {_hops.Count} hops configured.");
            _previewText.Foreground = Palette.TextSecondary;
        }
    }

    private void AddHop()
    {
        _hops.Add(new HopEntry());
        RebuildHops();
    }

    private void RemoveHop(int index)
    {
        if (_hops.Count <= 2 || index < 0 || index >= _hops.Count) return;
        _hops.RemoveAt(index);
        RebuildHops();
    }

    private void MoveHop(int index, int delta)
    {
        var target = index + delta;
        if (target < 0 || target >= _hops.Count) return;
        (_hops[index], _hops[target]) = (_hops[target], _hops[index]);
        RebuildHops();
    }

    private async Task PasteLinkForHopAsync(int index)
    {
        var raw = await Dialogs.PromptAsync(this,
            L.T("粘贴节点分享链接", "Paste share link"),
            L.T("分享链接", "Share link"),
            "",
            "vless://... / ss://... / trojan://... / hy2://...",
            L.T("支持 ss / vmess / vless / trojan / hysteria2 / tuic / socks / http",
                "Supports ss / vmess / vless / trojan / hysteria2 / tuic / socks / http"));
        if (string.IsNullOrWhiteSpace(raw)) return;

        try
        {
            var parsed = LinkParser.Parse(raw);
            _hops[index].Outbound = parsed.Outbound;
            _hops[index].ExistingTag = null;
            _hops[index].SourceLabel = L.T("分享链接", "Share link");
            _hops[index].CandidateIndex = 0;
            _error.IsVisible = false;
            RebuildHops();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private async Task EditHopAsync(int index)
    {
        var hop = _hops[index];
        var existingTags = new HashSet<string>(_targetTags, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(hop.ExistingTag))
            existingTags.Remove(hop.ExistingTag);

        var dialog = new NodeEditorDialog(
            hop.Outbound is null ? null : (JsonObject)hop.Outbound.DeepClone(),
            existingTags,
            detourTargets: null,
            showDetour: false);
        var edited = await dialog.ShowDialog<JsonObject?>(this);
        if (edited is null) return;

        edited.Remove("detour");
        hop.Outbound = edited;
        hop.SourceLabel = string.IsNullOrWhiteSpace(hop.ExistingTag)
            ? L.T("手动配置", "Manual")
            : L.T("当前配置（已修改）", "Current profile (edited)");
        hop.CandidateIndex = 0;
        _error.IsVisible = false;
        RebuildHops();
    }

    private List<(JsonObject Outbound, string? ExistingTag)> ValidateHops(bool clearExistingTags)
    {
        if (_hops.Count < 2)
            throw new InvalidOperationException(L.T("节点连节点至少需要 2 跳。", "Node chaining requires at least 2 hops."));

        var seenExisting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(JsonObject Outbound, string? ExistingTag)>(_hops.Count);

        for (var i = 0; i < _hops.Count; i++)
        {
            var hop = _hops[i];
            if (hop.Outbound is null)
                throw new InvalidOperationException(L.T($"请先选择或配置第 {i + 1} 跳节点。", $"Please configure hop {i + 1} first."));

            if (!clearExistingTags && !string.IsNullOrWhiteSpace(hop.ExistingTag) && !seenExisting.Add(hop.ExistingTag))
                throw new InvalidOperationException(L.T(
                    $"链路中不能重复使用同一个节点“{hop.ExistingTag}”。",
                    $"Cannot reuse the same node \"{hop.ExistingTag}\" multiple times in the chain."));

            list.Add(((JsonObject)hop.Outbound.DeepClone(), clearExistingTags ? null : hop.ExistingTag));
        }

        return list;
    }

    private void SubmitPrimary()
    {
        try
        {
            if (_isNewMode)
            {
                var name = _nameBox?.Text?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(name))
                    throw new InvalidOperationException(L.T("请填写配置名称。", "Please enter a profile name."));

                if (!IsChainedMode)
                {
                    Result = new ChainDialogResult(ChainDialogOutcome.CreateNewEmpty, name, Array.Empty<(JsonObject, string?)>());
                    Close(Result);
                    return;
                }

                var hops = ValidateHops(clearExistingTags: true);
                Result = new ChainDialogResult(ChainDialogOutcome.CreateNewChained, name, hops);
                Close(Result);
            }
            else
            {
                var hops = ValidateHops(clearExistingTags: false);
                Result = new ChainDialogResult(ChainDialogOutcome.ApplyToCurrent, _targetProfileName ?? "", hops);
                Close(Result);
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private async Task SaveAsNewAsync()
    {
        try
        {
            var hops = ValidateHops(clearExistingTags: true);
            var suggested = string.IsNullOrWhiteSpace(_targetProfileName)
                ? L.T("链式代理配置", "Chained profile")
                : _targetProfileName + L.T(" 链式", " Chain");
            var name = await Dialogs.PromptAsync(this,
                L.T("另存为新配置", "Save as new profile"),
                L.T("新配置名称", "New profile name"),
                suggested);
            if (string.IsNullOrWhiteSpace(name)) return;

            Result = new ChainDialogResult(ChainDialogOutcome.CreateNewChained, name, hops);
            Close(Result);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string message)
    {
        _error.Text = L.Tr(message);
        _error.IsVisible = true;
    }
}
