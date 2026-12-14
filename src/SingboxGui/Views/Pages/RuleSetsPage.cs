using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SingboxGui.Models;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views.Pages;

public sealed class RuleSetsPage : PageBase
{
    private static readonly (string name, string url)[] Presets =
    {
        ("geosite-cn", "https://fastly.jsdelivr.net/gh/SagerNet/sing-geosite@rule-set/geosite-cn.srs"),
        ("geoip-cn", "https://fastly.jsdelivr.net/gh/SagerNet/sing-geoip@rule-set/geoip-cn.srs"),
        ("geosite-geolocation-!cn", "https://fastly.jsdelivr.net/gh/SagerNet/sing-geosite@rule-set/geosite-geolocation-!cn.srs")
    };

    private readonly StackPanel _list = new() { Spacing = 12 };
    private readonly TextBlock _status;

    public RuleSetsPage(MainWindow host) : base(host)
    {
        _status = Ui.Muted("");

        var header = Header(L.T("规则集", "Rule sets"),
            L.T("管理远程 .srs 与本地 source 规则集，并挂载到配置的路由中", "Manage remote .srs and local source rule-sets"),
            Ui.Btn(L.T("新建本地", "New local"), async () => await AddLocalAsync(), "primary", "plus", true),
            Ui.Btn(L.T("添加远程", "Add remote"), async () => await AddRemoteAsync(), "secondary", "link", true));

        var presetCard = Ui.Card(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Ui.Row(8, Ui.Icon("bolt", 15, Palette.Warning), Ui.T(L.T("常用规则集", "Common rule-sets"), 14, Palette.TextPrimary, FontWeight.SemiBold)),
                Ui.Muted(L.T("一键下载官方 sing-geosite / sing-geoip 规则集到本地。", "Download official sing-geosite / sing-geoip rule-sets.")),
                Ui.Row(8, Presets.Select(p => (Control)Ui.Btn(p.name, async () => await AddPresetAsync(p.name, p.url), "ghost", "download", true)).ToArray()),
                _status
            }
        }, 16);

        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(presetCard);
        body.Children.Add(_list);

        Content = Layout(header, Scroll(body));

        App.RuleSets.Changed += OnChanged;
        Rebuild();
    }

    private void OnChanged() => Dispatcher.UIThread.Post(Rebuild);

    private void Rebuild()
    {
        _list.Children.Clear();
        var items = App.RuleSets.Items;
        if (items.Count == 0)
        {
            _list.Children.Add(Ui.Card(Ui.EmptyState("rules",
                L.T("还没有规则集", "No rule-sets"),
                L.T("添加本地规则或下载常用规则集，然后在配置中引用。", "Add a local rule-set or download a common one."),
                Ui.Btn(L.T("新建本地规则集", "New local rule-set"), async () => await AddLocalAsync(), "primary", "plus", true)), 24));
            return;
        }

        foreach (var entry in items) _list.Children.Add(BuildCard(entry));
    }

    private Control BuildCard(RuleSetEntry entry)
    {
        var kindColor = entry.Kind == "remote" ? Palette.Warning : Palette.Success;
        var kindBg = entry.Kind == "remote" ? Palette.WarningSoft : Palette.SuccessSoft;
        var title = Ui.Row(8,
            Ui.T(entry.Name, 14.5, Palette.TextPrimary, FontWeight.SemiBold),
            Ui.Badge(entry.Kind == "remote" ? L.T("远程", "Remote") : L.T("本地", "Local"), kindColor, kindBg),
            Ui.Badge(entry.Format, Palette.Accent, Palette.AccentSoft));

        var info = new StackPanel { Spacing = 4, Children = { title } };
        var location = entry.Kind == "remote" ? entry.Url : entry.FullPath;
        info.Children.Add(Ui.Ellipsis(location, 11, Palette.TextMuted));
        var meta = new List<string>();
        if (entry.RuleCount > 0) meta.Add(L.T($"{entry.RuleCount} 条规则", $"{entry.RuleCount} rules"));
        meta.Add(L.T("更新于 ", "Updated ") + Format.Ago(entry.UpdatedAt));
        info.Children.Add(Ui.Muted(string.Join(" · ", meta)));

        var actions = new List<Control>();
        if (entry.Kind == "local" && entry.Format == "source")
            actions.Add(Ui.Btn(L.T("编辑", "Edit"), async () => await EditLocalAsync(entry), "secondary", "edit", true));
        if (!string.IsNullOrWhiteSpace(entry.Url))
            actions.Add(Ui.Btn(L.T("下载", "Download"), async () => await DownloadAsync(entry), "ghost", "download", true));
        if (entry.Kind == "local" && entry.Format == "source")
            actions.Add(Ui.Btn(L.T("编译", "Compile"), async () => await CompileAsync(entry), "ghost", "bolt", true));
        actions.Add(Ui.Btn(L.T("应用", "Apply"), async () => await ApplyAsync(entry), "ghost", "check", true));
        actions.Add(Ui.IconBtn("trash", L.T("删除", "Delete"), async () => await DeleteAsync(entry), true));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(info);
        var row = Ui.Row(6, actions.ToArray());
        Grid.SetColumn(row, 1);
        row.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(row);

        return Ui.Card(grid, 16);
    }

    private async Task AddLocalAsync()
    {
        var name = await Dialogs.PromptAsync(Host, L.T("新建本地规则集", "New local rule-set"),
            L.T("名称", "Name"), L.T("我的规则", "My rules"));
        if (string.IsNullOrWhiteSpace(name)) return;
        var entry = App.RuleSets.AddLocal(name);
        await EditLocalAsync(entry);
    }

    private async Task EditLocalAsync(RuleSetEntry entry)
    {
        var text = App.RuleSets.ReadLocalText(entry.Id);
        var hint = L.T(
            "每行一条规则：domain:example.com / suffix:example.com / keyword:ads / regexp:^ad\\. / 1.2.3.0/24",
            "One rule per line: domain: / suffix: / keyword: / regexp: / CIDR");
        var result = await Dialogs.TextEditorAsync(Host, L.T("编辑规则集 · ", "Edit · ") + entry.Name, text, hint);
        if (result is null) return;
        var (count, warnings) = App.RuleSets.SaveLocalText(entry.Id, result);
        _status.Text = L.T($"已保存，共 {count} 条规则。", $"Saved, {count} rules.");
        if (warnings.Count > 0)
            await Dialogs.MessageAsync(Host, L.T("部分内容被忽略", "Some lines ignored"), string.Join('\n', warnings.Take(20)));
    }

    private async Task AddRemoteAsync()
    {
        var dialog = new RemoteRuleDialog();
        var result = await dialog.ShowDialog<(string name, string url, string format)?>(Host);
        if (result is null) return;
        var entry = App.RuleSets.AddRemote(result.Value.name, result.Value.url, result.Value.format);
        _status.Text = L.T("已添加，可点击“下载”缓存到本地。", "Added. Use Download to cache locally.");
    }

    private async Task AddPresetAsync(string name, string url)
    {
        if (App.RuleSets.Items.Any(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            await Dialogs.MessageAsync(Host, L.T("已存在", "Already exists"), L.T($"{name} 已经在规则集库中。", $"{name} already exists."));
            return;
        }
        var entry = App.RuleSets.AddRemote(name, url, "binary");
        _status.Text = L.T($"正在下载 {name}…", $"Downloading {name}…");
        var (ok, message) = await App.RuleSets.DownloadAsync(entry.Id);
        _status.Text = message;
        if (!ok) await Dialogs.MessageAsync(Host, L.T("下载失败", "Download failed"), message, true);
    }

    private async Task DownloadAsync(RuleSetEntry entry)
    {
        _status.Text = L.T($"正在下载 {entry.Name}…", $"Downloading {entry.Name}…");
        var (ok, message) = await App.RuleSets.DownloadAsync(entry.Id);
        _status.Text = message;
        if (!ok) await Dialogs.MessageAsync(Host, L.T("下载失败", "Download failed"), message, true);
    }

    private async Task CompileAsync(RuleSetEntry entry)
    {
        var (ok, message) = await App.RuleSets.CompileAsync(entry.Id, App.Core);
        _status.Text = message;
        if (!ok) await Dialogs.MessageAsync(Host, L.T("编译失败", "Compile failed"), message, true);
    }

    private async Task ApplyAsync(RuleSetEntry entry)
    {
        var profiles = App.Profiles.Profiles;
        if (profiles.Count == 0)
        {
            await Dialogs.MessageAsync(Host, L.T("没有配置", "No profiles"), L.T("请先创建配置。", "Create a profile first."), true);
            return;
        }
        var picker = new ProfilePickerDialog(profiles.Select(p => p.Name).ToList(), App.CurrentProfile?.Name);
        var profileName = await picker.ShowDialog<string?>(Host);
        if (profileName is null) return;
        var profile = profiles.FirstOrDefault(p => p.Name == profileName);
        if (profile is null) return;

        try
        {
            var tag = App.RuleSets.ApplyToProfile(entry.Id, App.Profiles, profile.Id);
            var createRule = await Dialogs.ConfirmAsync(Host, L.T("规则集已挂载", "Rule-set attached"),
                L.T($"已把“{entry.Name}”加入配置“{profile.Name}”的 route.rule_set（tag: {tag}）。\n是否同时创建一条引用它的路由规则？",
                    $"Attached to \"{profile.Name}\" as tag {tag}. Create a route rule for it?"),
                L.T("创建规则", "Create rule"), false);
            if (createRule)
            {
                var config = App.Profiles.ReadConfig(profile.Id);
                var route = ConfigFactory.Route(config);
                var rules = route["rules"] as System.Text.Json.Nodes.JsonArray;
                if (rules is null)
                {
                    rules = new System.Text.Json.Nodes.JsonArray();
                    route["rules"] = rules;
                }
                var final = (string?)route["final"] ?? "proxy";
                rules.Add(new System.Text.Json.Nodes.JsonObject
                {
                    ["rule_set"] = new System.Text.Json.Nodes.JsonArray(tag),
                    ["action"] = "route",
                    ["outbound"] = final
                });
                App.Profiles.WriteConfig(profile.Id, config);
            }
            _status.Text = L.T("已应用。", "Applied.");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(Host, L.T("应用失败", "Apply failed"), ex.Message, true);
        }
    }

    private async Task DeleteAsync(RuleSetEntry entry)
    {
        if (App.Settings.Current.ConfirmDelete)
        {
            var ok = await Dialogs.ConfirmAsync(Host, L.T("删除规则集", "Delete rule-set"),
                L.T($"确定删除“{entry.Name}”吗？已引用它的配置不会自动修改。", $"Delete \"{entry.Name}\"?"),
                L.T("删除", "Delete"));
            if (!ok) return;
        }
        App.RuleSets.Remove(entry.Id);
    }

    public override void Dispose()
    {
        App.RuleSets.Changed -= OnChanged;
    }

    private sealed class RemoteRuleDialog : Window
    {
        public RemoteRuleDialog()
        {
            Title = L.T("添加远程规则集", "Add remote rule-set");
            Width = 540;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            Background = Palette.Bg;
            FontFamily = Ui.UiFont;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            if (SingboxGui.App.MainWindow is { Icon: not null } mw) Icon = mw.Icon;

            var name = Ui.Input(L.T("例如：geosite-cn", "e.g. geosite-cn"));
            var url = Ui.Input("https://example.com/rules.srs", null, multiline: true, height: 64);
            var format = Ui.Combo(new[] { "binary", "source" });
            var error = Ui.T("", 12, Palette.Danger);
            error.IsVisible = false;

            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(22) };
            panel.Children.Add(Ui.T(L.T("添加远程规则集", "Add remote rule-set"), 16, Palette.TextPrimary, FontWeight.SemiBold));
            panel.Children.Add(Ui.Field(L.T("名称", "Name"), name));
            panel.Children.Add(Ui.Field(L.T("地址", "URL"), url, L.T("支持 .srs（binary）或 source JSON", ".srs (binary) or source JSON")));
            panel.Children.Add(Ui.Field(L.T("格式", "Format"), format));
            panel.Children.Add(error);

            var ok = Ui.Btn(L.T("添加", "Add"), (Action?)null, "primary");
            var cancel = Ui.Btn(L.T("取消", "Cancel"), (Action?)null, "secondary");
            var footer = Ui.Row(8, cancel, ok);
            footer.HorizontalAlignment = HorizontalAlignment.Right;
            panel.Children.Add(footer);
            Content = panel;

            ok.Click += (_, _) =>
            {
                var n = name.Text?.Trim() ?? "";
                var u = url.Text?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(u))
                {
                    error.Text = L.T("请填写地址。", "URL is required.");
                    error.IsVisible = true;
                    return;
                }
                if (string.IsNullOrWhiteSpace(n)) n = "ruleset-" + DateTime.Now.ToString("HHmmss");
                Close((n, u, format.SelectedItem as string ?? "binary"));
            };
            cancel.Click += (_, _) => Close(null);
        }
    }

    private sealed class ProfilePickerDialog : Window
    {
        public ProfilePickerDialog(IReadOnlyList<string> profiles, string? current)
        {
            Title = L.T("选择配置", "Choose profile");
            Width = 400;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            Background = Palette.Bg;
            FontFamily = Ui.UiFont;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            if (SingboxGui.App.MainWindow is { Icon: not null } mw) Icon = mw.Icon;

            var combo = Ui.Combo(profiles, Math.Max(0, profiles.ToList().IndexOf(current ?? "")));
            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(22) };
            panel.Children.Add(Ui.T(L.T("应用到哪个配置？", "Apply to which profile?"), 15, Palette.TextPrimary, FontWeight.SemiBold));
            panel.Children.Add(combo);

            var ok = Ui.Btn(L.T("确定", "OK"), (Action?)null, "primary");
            var cancel = Ui.Btn(L.T("取消", "Cancel"), (Action?)null, "secondary");
            var footer = Ui.Row(8, cancel, ok);
            footer.HorizontalAlignment = HorizontalAlignment.Right;
            panel.Children.Add(footer);
            Content = panel;

            ok.Click += (_, _) => Close(combo.SelectedItem as string);
            cancel.Click += (_, _) => Close(null);
        }
    }
}
