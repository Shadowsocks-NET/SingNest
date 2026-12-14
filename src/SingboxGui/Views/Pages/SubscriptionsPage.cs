using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views.Pages;

public sealed class SubscriptionsPage : PageBase
{
    private readonly StackPanel _list = new() { Spacing = 12 };
    private readonly TextBlock _status;
    private bool _busy;

    public SubscriptionsPage(MainWindow host) : base(host)
    {
        _status = Ui.Muted("");

        var header = Header(L.T("订阅", "Subscriptions"),
            L.T("支持 Clash YAML、sing-box JSON、Base64 节点列表与分享链接", "Clash YAML, sing-box JSON, base64 lists and share links"),
            Ui.Btn(L.T("添加订阅", "Add"), async () => await AddAsync(), "primary", "plus", true),
            Ui.Btn(L.T("全部更新", "Update all"), async () => await UpdateAllAsync(), "secondary", "refresh", true));

        var body = new StackPanel { Spacing = 14 };
        var infoGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        infoGrid.Children.Add(Ui.T(L.T("订阅导入后会转换为一份标准 sing-box 配置，可随时导入为配置使用。", "Subscriptions are converted into sing-box configs."), 12.5, Palette.TextSecondary));
        Grid.SetColumn(_status, 1);
        _status.Margin = new Thickness(12, 0, 0, 0);
        infoGrid.Children.Add(_status);
        body.Children.Add(Ui.Card(infoGrid, 14));
        body.Children.Add(_list);

        var scroll = Scroll(body);
        Content = Layout(header, scroll);

        App.Subscriptions.Changed += OnChanged;
        Rebuild();
    }

    private void OnChanged() => Dispatcher.UIThread.Post(Rebuild);

    private void Rebuild()
    {
        _list.Children.Clear();
        var items = App.Subscriptions.Items;
        if (items.Count == 0)
        {
            _list.Children.Add(Ui.Card(Ui.EmptyState("globe",
                L.T("还没有订阅", "No subscriptions"),
                L.T("添加机场订阅或节点列表，自动转换为 sing-box 配置。", "Add a subscription to convert it into a sing-box profile."),
                Ui.Btn(L.T("添加订阅", "Add subscription"), async () => await AddAsync(), "primary", "plus", true)), 24));
            return;
        }

        foreach (var item in items) _list.Children.Add(BuildCard(item));
    }

    private Control BuildCard(SubscriptionInfo item)
    {
        var titleRow = Ui.Row(8,
            Ui.T(item.Name, 15, Palette.TextPrimary, FontWeight.SemiBold),
            Ui.Badge(string.IsNullOrWhiteSpace(item.Format) ? "—" : item.Format, Palette.Accent, Palette.AccentSoft),
            Ui.Badge(L.T($"{item.NodeCount} 节点", $"{item.NodeCount} nodes"), Palette.TextSecondary, Palette.HoverBg));

        var url = Ui.Ellipsis(item.Url, 11.5, Palette.TextMuted);
        var meta = Ui.Muted(L.T("更新于 ", "Updated ") + Format.Ago(item.LastUpdated));

        var info = new StackPanel { Spacing = 5, Children = { titleRow, url, meta } };
        if (!string.IsNullOrWhiteSpace(item.LastError))
        {
            var err = Ui.T(item.LastError, 11.5, Palette.Danger);
            err.MaxWidth = 760;
            info.Children.Add(err);
        }

        var update = Ui.Btn(L.T("更新", "Update"), async () => await UpdateAsync(item), "secondary", "refresh", true);
        var preview = Ui.Btn(L.T("节点", "Nodes"), async () => await PreviewAsync(item), "ghost", "server", true);
        var import = Ui.Btn(L.T("导入为配置", "Import"), async () => await ImportAsync(item), "ghost", "download", true);
        var delete = Ui.IconBtn("trash", L.T("删除", "Delete"), async () => await DeleteAsync(item), true);
        var actions = Ui.Row(6, preview, import, update, delete);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(info);
        Grid.SetColumn(actions, 1);
        actions.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(actions);

        return Ui.Card(grid, 16);
    }

    private async Task AddAsync()
    {
        var dialog = new SubscriptionDialog();
        var result = await dialog.ShowDialog<(string name, string url, string ua)?>(Host);
        if (result is null) return;
        var info = App.Subscriptions.Add(result.Value.name, result.Value.url, result.Value.ua);
        _status.Text = L.T("正在首次更新…", "Updating…");
        await UpdateAsync(info);
    }

    private async Task UpdateAsync(SubscriptionInfo item)
    {
        if (_busy) return;
        _busy = true;
        _status.Text = L.T($"正在更新 {item.Name}…", $"Updating {item.Name}…");
        try
        {
            var (ok, message) = await App.Subscriptions.UpdateAsync(item.Id);
            _status.Text = message;
            if (!ok) await Dialogs.MessageAsync(Host, L.T("更新失败", "Update failed"), message, true);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task UpdateAllAsync()
    {
        if (_busy) return;
        _busy = true;
        _status.Text = L.T("正在更新全部订阅…", "Updating all…");
        try
        {
            foreach (var item in App.Subscriptions.Items.Where(i => i.Enabled).ToList())
            {
                _status.Text = L.T($"正在更新 {item.Name}…", $"Updating {item.Name}…");
                await App.Subscriptions.UpdateAsync(item.Id);
            }
            _status.Text = L.T("全部更新完成", "All updated");
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task PreviewAsync(SubscriptionInfo item)
    {
        var nodes = App.Subscriptions.GetPreviewNodes(item.Id);
        var dialog = new Window
        {
            Title = L.T("节点预览 · ", "Nodes · ") + item.Name,
            Width = 640,
            MinHeight = 220,
            MaxHeight = 680,
            SizeToContent = SizeToContent.Height,
            Background = Palette.Bg,
            FontFamily = Ui.UiFont,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape) dialog.Close();
        };
        if (SingboxGui.App.MainWindow is { Icon: not null } mw) dialog.Icon = mw.Icon;

        var panel = new StackPanel { Spacing = 8 };
        if (nodes.Count == 0)
        {
            panel.Children.Add(Ui.EmptyState("server", L.T("没有节点", "No nodes"),
                L.T("请先更新订阅。", "Update the subscription first.")));
        }
        else
        {
            panel.Children.Add(Ui.T(L.T($"共 {nodes.Count} 个节点", $"{nodes.Count} nodes"), 12, Palette.TextMuted));
            foreach (var node in nodes.Take(500))
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                var col = new StackPanel { Spacing = 2 };
                col.Children.Add(Ui.T(node.Tag, 12.5, Palette.TextPrimary, FontWeight.Medium));
                col.Children.Add(Ui.Muted(node.Endpoint));
                row.Children.Add(col);
                var badge = Ui.Badge(node.Type, Palette.Accent, Palette.AccentSoft);
                Grid.SetColumn(badge, 1);
                row.Children.Add(badge);
                panel.Children.Add(new Border
                {
                    Padding = new Thickness(10, 6),
                    CornerRadius = new CornerRadius(7),
                    Background = Palette.CardBg,
                    BorderBrush = Palette.CardBorder,
                    BorderThickness = new Thickness(1),
                    Child = row
                });
            }
        }

        if (item.Warnings.Count > 0)
        {
            panel.Children.Add(Ui.T(L.T("转换提示", "Warnings"), 13, Palette.Warning, FontWeight.SemiBold));
            foreach (var warning in item.Warnings.Take(20))
                panel.Children.Add(Ui.T("• " + warning, 11.5, Palette.TextMuted));
        }

        dialog.Content = new ScrollViewer
        {
            Content = panel,
            Margin = new Thickness(20),
            MaxHeight = 580,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
        await dialog.ShowDialog(Host);
    }

    private async Task ImportAsync(SubscriptionInfo item)
    {
        try
        {
            var profile = App.Subscriptions.ImportAsProfile(item.Id, App.Profiles);
            var go = await Dialogs.ConfirmAsync(Host, L.T("导入成功", "Imported"),
                L.T($"已创建配置“{profile.Name}”。是否前往配置页？", $"Profile \"{profile.Name}\" created. Open profiles?"),
                L.T("前往", "Open"), false);
            if (go) Host.Navigate("profiles");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(Host, L.T("导入失败", "Import failed"), ex.Message, true);
        }
    }

    private async Task DeleteAsync(SubscriptionInfo item)
    {
        if (App.Settings.Current.ConfirmDelete)
        {
            var ok = await Dialogs.ConfirmAsync(Host, L.T("删除订阅", "Delete subscription"),
                L.T($"确定删除“{item.Name}”吗？已导入的配置不会被删除。", $"Delete \"{item.Name}\"?"),
                L.T("删除", "Delete"));
            if (!ok) return;
        }
        App.Subscriptions.Remove(item.Id);
    }

    public override void Dispose()
    {
        App.Subscriptions.Changed -= OnChanged;
    }

    /// <summary>添加订阅对话框。</summary>
    private sealed class SubscriptionDialog : Window
    {
        public SubscriptionDialog()
        {
            Title = L.T("添加订阅", "Add subscription");
            Width = 540;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            Background = Palette.Bg;
            FontFamily = Ui.UiFont;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            if (SingboxGui.App.MainWindow is { Icon: not null } mw) Icon = mw.Icon;

            var name = Ui.Input(L.T("例如：机场 A", "e.g. Provider A"));
            var url = Ui.Input("https://example.com/sub?token=...", null, multiline: true, height: 72);
            var ua = Ui.Input(L.T("留空使用默认 UA", "Optional"), "clash-verge/v2.0.0");
            var error = Ui.T("", 12, Palette.Danger);
            error.IsVisible = false;

            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(22) };
            panel.Children.Add(Ui.T(L.T("添加订阅", "Add subscription"), 16, Palette.TextPrimary, FontWeight.SemiBold));
            panel.Children.Add(Ui.Field(L.T("名称", "Name"), name));
            panel.Children.Add(Ui.Field(L.T("订阅地址", "URL"), url,
                L.T("支持 Clash YAML、sing-box JSON、Base64 与分享链接；也可填本地文件路径。", "Clash YAML, sing-box JSON, base64 or local file path.")));
            panel.Children.Add(Ui.Field(L.T("User-Agent", "User-Agent"), ua));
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
                    error.Text = L.T("请填写订阅地址。", "URL is required.");
                    error.IsVisible = true;
                    return;
                }
                if (string.IsNullOrWhiteSpace(n))
                    n = L.T("订阅 ", "Subscription ") + DateTime.Now.ToString("MM-dd HHmm");
                Close((n, u, ua.Text?.Trim() ?? ""));
            };
            cancel.Click += (_, _) => Close(null);
        }
    }
}
