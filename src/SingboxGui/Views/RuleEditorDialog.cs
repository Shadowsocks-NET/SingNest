using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Text.Json.Nodes;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views;

/// <summary>新增/编辑一条路由规则。</summary>
public sealed class RuleEditorDialog : Window
{
    private static readonly (string key, string label)[] Kinds =
    {
        ("domain_suffix", "域名后缀 domain_suffix"),
        ("domain", "完整域名 domain"),
        ("domain_keyword", "域名关键词 domain_keyword"),
        ("domain_regex", "域名正则 domain_regex"),
        ("ip_cidr", "IP 段 ip_cidr"),
        ("source_ip_cidr", "来源 IP 段 source_ip_cidr"),
        ("port", "目标端口 port"),
        ("source_port", "来源端口 source_port"),
        ("process_name", "进程名 process_name"),
        ("rule_set", "规则集 rule_set")
    };

    private readonly ComboBox _kind;
    private readonly TextBox _value;
    private readonly ComboBox _outbound;
    private readonly CheckBox _reject;
    private readonly TextBlock _error;

    public JsonObject? Result { get; private set; }

    public RuleEditorDialog(IEnumerable<string> outboundTags, JsonObject? existing)
    {
        Title = existing is null ? L.T("添加路由规则", "Add route rule") : L.T("编辑路由规则", "Edit route rule");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Palette.Bg;
        FontFamily = Ui.UiFont;
        if (SingboxGui.App.MainWindow is { Icon: not null } mw) Icon = mw.Icon;

        _kind = Ui.Combo(Kinds.Select(k => k.label));
        _value = Ui.Input("多个值用英文逗号分隔，例如 google.com, github.com");
        var tags = outboundTags.Distinct().ToList();
        if (!tags.Contains("direct")) tags.Add("direct");
        _outbound = Ui.Combo(tags);
        _reject = Ui.Check("直接拒绝（REJECT）", false);
        _error = Ui.T("", 12, Palette.Danger) ;
        _error.IsVisible = false;

        if (existing is not null)
        {
            foreach (var (key, _) in Kinds)
            {
                if (existing[key] is JsonArray arr && arr.Count > 0)
                {
                    var idx = Array.FindIndex(Kinds, k => k.key == key);
                    if (idx >= 0) _kind.SelectedIndex = idx;
                    _value.Text = string.Join(", ", arr.Select(x => x?.ToString() ?? ""));
                    break;
                }
            }
            var outbound = (string?)existing["outbound"];
            if (outbound is not null)
            {
                var idx = tags.IndexOf(outbound);
                if (idx >= 0) _outbound.SelectedIndex = idx;
            }
            _reject.IsChecked = (string?)existing["action"] == "reject";
        }

        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(22) };
        panel.Children.Add(Ui.T(existing is null ? L.T("添加路由规则", "Add route rule") : L.T("编辑路由规则", "Edit route rule"), 16, Palette.TextPrimary, Avalonia.Media.FontWeight.SemiBold));
        panel.Children.Add(Ui.Field("匹配类型", _kind));
        panel.Children.Add(Ui.Field("匹配值", _value));
        panel.Children.Add(Ui.Field("出站 outbound", _outbound, "命中的流量交给该出站处理"));
        panel.Children.Add(_reject);
        panel.Children.Add(_error);

        var save = Ui.Btn("保存", (Action?)null, "primary");
        var cancel = Ui.Btn("取消", (Action?)null, "secondary");
        var footer = Ui.Row(8, cancel, save);
        footer.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(footer);
        Content = panel;

        save.Click += (_, _) => Save();
        cancel.Click += (_, _) => Close();
        _reject.IsCheckedChanged += (_, _) => _outbound.IsEnabled = _reject.IsChecked != true;
    }

    private void Save()
    {
        try
        {
            var value = _value.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(value)) throw new FormatException("请填写匹配值。");
            var key = Kinds[Math.Max(0, _kind.SelectedIndex)].key;

            var rule = new JsonObject();
            if (key is "port" or "source_port")
            {
                var port = int.Parse(value);
                rule[key] = new JsonArray(port);
            }
            else
            {
                var values = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (values.Length == 0) throw new FormatException("请填写匹配值。");
                rule[key] = new JsonArray(values.Select(v => (JsonNode?)v).ToArray());
            }

            if (_reject.IsChecked == true)
            {
                rule["action"] = "reject";
            }
            else
            {
                rule["action"] = "route";
                rule["outbound"] = _outbound.SelectedItem as string ?? "direct";
            }

            Result = rule;
            Close(rule);
        }
        catch (Exception ex)
        {
            _error.Text = L.Tr(ex.Message);
            _error.IsVisible = true;
        }
    }
}
