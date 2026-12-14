using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text.Json.Nodes;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views;

/// <summary>节点（outbound）编辑对话框，按协议动态生成字段。</summary>
public sealed class NodeEditorDialog : Window
{
    private static readonly string[] Types =
    {
        "shadowsocks", "vmess", "vless", "trojan", "hysteria2", "tuic", "socks", "http"
    };

    private readonly JsonObject? _existing;
    private readonly HashSet<string> _existingTags;
    private readonly List<string> _detourTargets;
    private readonly bool _showDetour;
    private readonly ComboBox _typeCombo;
    private readonly StackPanel _form;
    private readonly TextBlock _error;
    private readonly Dictionary<string, Control> _fields = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _detourItems = new();

    public JsonObject? Result { get; private set; }

    public NodeEditorDialog(JsonObject? existing, IEnumerable<string> existingTags, IEnumerable<string>? detourTargets = null, bool showDetour = true)
    {
        _existing = existing;
        _existingTags = new HashSet<string>(existingTags, StringComparer.OrdinalIgnoreCase);
        _detourTargets = (detourTargets ?? Array.Empty<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        _showDetour = showDetour;

        Title = existing is null ? L.T("添加节点", "Add node") : L.T("编辑节点", "Edit node");
        Width = 580;
        Height = 680;
        CanResize = true;
        MinWidth = 520;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Palette.Bg;
        FontFamily = Ui.UiFont;
        if (SingboxGui.App.MainWindow is { Icon: not null } mw) Icon = mw.Icon;

        _typeCombo = Ui.Combo(Types, 0);
        _form = new StackPanel { Spacing = 14 };
        _error = Ui.T("", 12, Palette.Danger);
        _error.IsVisible = false;

        var scroll = new ScrollViewer
        {
            Content = _form,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 8, 0)
        };

        var save = Ui.Btn("保存节点", (Action?)null, "primary", "check");
        var cancel = Ui.Btn("取消", (Action?)null, "secondary");
        var footer = Ui.Row(10, _error, cancel, save);
        footer.HorizontalAlignment = HorizontalAlignment.Right;

        var header = Ui.Row(12, Ui.T(L.T("协议", "Protocol"), 12, Palette.TextSecondary, FontWeight.Medium), _typeCombo);
        header.Margin = new Thickness(0, 0, 0, 4);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(22)
        };
        root.Children.Add(header);
        Grid.SetRow(scroll, 1);
        scroll.Margin = new Thickness(0, 12, 0, 12);
        root.Children.Add(scroll);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;

        var existingType = (string?)_existing?["type"];
        var index = Array.IndexOf(Types, existingType ?? "");
        _typeCombo.SelectedIndex = index >= 0 ? index : 0;
        _typeCombo.SelectionChanged += (_, _) => Rebuild();

        save.Click += (_, _) => Save();
        cancel.Click += (_, _) => Close();

        Rebuild();
    }

    private string SelectedType => _typeCombo.SelectedItem as string ?? "shadowsocks";

    private void Rebuild()
    {
        _fields.Clear();
        _form.Children.Clear();
        _error.IsVisible = false;

        var type = SelectedType;
        var editingSameType = string.Equals((string?)_existing?["type"], type, StringComparison.OrdinalIgnoreCase);

        var tagBox = Ui.Input("例如：香港-01", editingSameType ? (string?)_existing?["tag"] ?? "" : "");
        var serverBox = Ui.Input("域名或 IP", editingSameType ? (string?)_existing?["server"] ?? "" : "");
        var portBox = Ui.Input("443", editingSameType ? _existing?["server_port"]?.ToString() ?? "" : "443");

        AddRaw("tag", tagBox);
        Add("标签 tag", tagBox, "在路由、组与规则中引用此名称");

        var serverRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,140") };
        serverRow.Children.Add(Ui.Field("服务器地址", serverBox));
        var portField = Ui.Field("端口", portBox);
        Grid.SetColumn(portField, 1);
        portField.Margin = new Thickness(12, 0, 0, 0);
        serverRow.Children.Add(portField);
        _form.Children.Add(serverRow);
        AddRaw("server", serverBox);
        AddRaw("server_port", portBox);

        if (_showDetour)
        {
            // 链式代理：经由某个节点建立到当前节点的连接
            var items = new List<string> { L.T("无（直连）", "None (direct)") };
            items.AddRange(_detourTargets);
            var currentDetour = (string?)_existing?["detour"] ?? "";
            if (!string.IsNullOrWhiteSpace(currentDetour) &&
                !_detourTargets.Contains(currentDetour, StringComparer.OrdinalIgnoreCase))
                items.Add(currentDetour);
            var detourIndex = 0;
            if (!string.IsNullOrWhiteSpace(currentDetour))
            {
                var found = items.FindIndex(i => string.Equals(i, currentDetour, StringComparison.OrdinalIgnoreCase));
                if (found > 0) detourIndex = found;
            }
            _detourItems = items;
            var detourCombo = Ui.Combo(items, detourIndex);
            Add("经由（前置节点）", detourCombo, "流量先经由该节点，再由它连接当前节点");
            AddRaw("detour", detourCombo);
        }

        switch (type)
        {
            case "shadowsocks":
                BuildShadowsocks(editingSameType);
                break;
            case "vmess":
                BuildVmess(editingSameType);
                break;
            case "vless":
                BuildVless(editingSameType);
                break;
            case "trojan":
                BuildTrojan(editingSameType);
                break;
            case "hysteria2":
                BuildHysteria2(editingSameType);
                break;
            case "tuic":
                BuildTuic(editingSameType);
                break;
            case "socks":
                BuildSocks(editingSameType);
                break;
            case "http":
                BuildHttp(editingSameType);
                break;
        }
    }

    private void BuildShadowsocks(bool existing)
    {
        var method = Ui.Combo(new[]
        {
            "2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm", "2022-blake3-chacha20-poly1305",
            "aes-128-gcm", "aes-256-gcm", "chacha20-ietf-poly1305", "xchacha20-ietf-poly1305", "none"
        });
        if (existing && _existing?["method"]?.ToString() is { Length: > 0 } m)
        {
            var items = (method.ItemsSource as List<string>)!;
            var idx = items.IndexOf(m);
            if (idx >= 0) method.SelectedIndex = idx;
        }
        var password = Ui.Input("密码", existing ? (string?)_existing?["password"] ?? "" : "");
        var plugin = Ui.Combo(new[] { L.T("不使用插件", "None"), "obfs-local", "v2ray-plugin" });
        if (existing && _existing?["plugin"]?.ToString() is { Length: > 0 } p)
        {
            var idx = (plugin.ItemsSource as List<string>)!.IndexOf(p);
            if (idx >= 0) plugin.SelectedIndex = idx;
        }
        var pluginOpts = Ui.Input("obfs=http;obfs-host=example.com", existing ? (string?)_existing?["plugin_opts"] ?? "" : "");
        AddRaw("method", method);
        AddRaw("password", password);
        AddRaw("plugin", plugin);
        AddRaw("plugin_opts", pluginOpts);

        _form.Children.Add(Ui.Field("加密方式", method));
        _form.Children.Add(Ui.Field("密码", password));
        _form.Children.Add(Ui.Field("插件", plugin, "obfs-local 或 v2ray-plugin"));
        _form.Children.Add(Ui.Field("插件参数", pluginOpts, "留空表示不使用"));
    }

    private void BuildVmess(bool existing)
    {
        var uuid = Ui.Input("UUID", existing ? (string?)_existing?["uuid"] ?? "" : "");
        var alterId = Ui.Input("0", existing ? _existing?["alter_id"]?.ToString() ?? "0" : "0");
        var security = Ui.Combo(new[] { "auto", "none", "zero", "aes-128-gcm", "chacha20-poly1305" });
        if (existing && _existing?["security"]?.ToString() is { Length: > 0 } s)
        {
            var idx = (security.ItemsSource as List<string>)!.IndexOf(s);
            if (idx >= 0) security.SelectedIndex = idx;
        }
        AddRaw("uuid", uuid);
        AddRaw("alter_id", alterId);
        AddRaw("security", security);
        _form.Children.Add(Ui.Field("UUID", uuid));
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        row.Children.Add(Ui.Field("Alter ID", alterId));
        var sec = Ui.Field("加密", security);
        Grid.SetColumn(sec, 1);
        sec.Margin = new Thickness(12, 0, 0, 0);
        row.Children.Add(sec);
        _form.Children.Add(row);
        BuildTlsAndTransport(existing, defaultTls: false);
    }

    private void BuildVless(bool existing)
    {
        var uuid = Ui.Input("UUID", existing ? (string?)_existing?["uuid"] ?? "" : "");
        var flow = Ui.Combo(new[] { L.T("无", "None"), "xtls-rprx-vision" });
        if (existing && _existing?["flow"]?.ToString() is { Length: > 0 } f)
        {
            var idx = (flow.ItemsSource as List<string>)!.IndexOf(f);
            if (idx >= 0) flow.SelectedIndex = idx;
        }
        AddRaw("uuid", uuid);
        AddRaw("flow", flow);
        _form.Children.Add(Ui.Field("UUID", uuid));
        _form.Children.Add(Ui.Field("Flow", flow));

        var security = Ui.Combo(new[] { "none", "tls", "reality" });
        var currentTls = _existing?["tls"] as JsonObject;
        var defaultTls = existing && currentTls is not null;
        if (defaultTls)
        {
            var idx = currentTls?["reality"] is JsonObject ? 2 : 1;
            security.SelectedIndex = idx;
        }
        AddRaw("security_mode", security);
        _form.Children.Add(Ui.Field("传输安全", security, "reality 需要公钥与 short id"));

        BuildTlsAndTransport(existing, defaultTls, security);
    }

    private void BuildTrojan(bool existing)
    {
        var password = Ui.Input("密码", existing ? (string?)_existing?["password"] ?? "" : "");
        AddRaw("password", password);
        _form.Children.Add(Ui.Field("密码", password));
        BuildTlsAndTransport(existing, defaultTls: true);
    }

    private void BuildHysteria2(bool existing)
    {
        var password = Ui.Input("密码", existing ? (string?)_existing?["password"] ?? "" : "");
        AddRaw("password", password);
        _form.Children.Add(Ui.Field("密码", password));

        var sni = Ui.Input("sni", existing ? (string?)_existing?["tls"]?["server_name"] ?? "" : "");
        var insecure = Ui.Check("跳过证书验证", existing && _existing?["tls"]?["insecure"]?.GetValue<bool>() == true);
        AddRaw("sni", sni);
        AddRaw("insecure", insecure);
        _form.Children.Add(Ui.Field("SNI", sni, "留空则使用服务器地址"));
        _form.Children.Add(insecure);

        var obfs = Ui.Combo(new[] { L.T("无", "None"), "salamander" });
        if (existing && _existing?["obfs"]?["type"]?.ToString() is { Length: > 0 } ob)
        {
            var idx = (obfs.ItemsSource as List<string>)!.IndexOf(ob);
            if (idx >= 0) obfs.SelectedIndex = idx;
        }
        var obfsPassword = Ui.Input("混淆密码", existing ? (string?)_existing?["obfs"]?["password"] ?? "" : "");
        AddRaw("obfs", obfs);
        AddRaw("obfs_password", obfsPassword);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        row.Children.Add(Ui.Field("混淆", obfs));
        var op = Ui.Field("混淆密码", obfsPassword);
        Grid.SetColumn(op, 1);
        op.Margin = new Thickness(12, 0, 0, 0);
        row.Children.Add(op);
        _form.Children.Add(row);
    }

    private void BuildTuic(bool existing)
    {
        var uuid = Ui.Input("UUID", existing ? (string?)_existing?["uuid"] ?? "" : "");
        var password = Ui.Input("密码", existing ? (string?)_existing?["password"] ?? "" : "");
        var sni = Ui.Input("sni", existing ? (string?)_existing?["tls"]?["server_name"] ?? "" : "");
        var insecure = Ui.Check("跳过证书验证", existing && _existing?["tls"]?["insecure"]?.GetValue<bool>() == true);
        var congestion = Ui.Combo(new[] { "bbr", "cubic", "new_reno" });
        if (existing && _existing?["congestion_control"]?.ToString() is { Length: > 0 } cc)
        {
            var idx = (congestion.ItemsSource as List<string>)!.IndexOf(cc);
            if (idx >= 0) congestion.SelectedIndex = idx;
        }
        AddRaw("uuid", uuid);
        AddRaw("password", password);
        AddRaw("sni", sni);
        AddRaw("insecure", insecure);
        AddRaw("congestion", congestion);
        _form.Children.Add(Ui.Field("UUID", uuid));
        _form.Children.Add(Ui.Field("密码", password));
        _form.Children.Add(Ui.Field("SNI", sni));
        _form.Children.Add(Ui.Field("拥塞控制", congestion));
        _form.Children.Add(insecure);
    }

    private void BuildSocks(bool existing)
    {
        var user = Ui.Input("用户名（可选）", existing ? (string?)_existing?["username"] ?? "" : "");
        var pass = Ui.Input("密码（可选）", existing ? (string?)_existing?["password"] ?? "" : "");
        AddRaw("username", user);
        AddRaw("password", pass);
        _form.Children.Add(Ui.Field("用户名", user));
        _form.Children.Add(Ui.Field("密码", pass));
    }

    private void BuildHttp(bool existing)
    {
        var user = Ui.Input("用户名（可选）", existing ? (string?)_existing?["username"] ?? "" : "");
        var pass = Ui.Input("密码（可选）", existing ? (string?)_existing?["password"] ?? "" : "");
        var tls = Ui.Check("启用 TLS", existing && _existing?["tls"]?["enabled"]?.GetValue<bool>() == true);
        var sni = Ui.Input("sni", existing ? (string?)_existing?["tls"]?["server_name"] ?? "" : "");
        AddRaw("username", user);
        AddRaw("password", pass);
        AddRaw("tls", tls);
        AddRaw("sni", sni);
        _form.Children.Add(Ui.Field("用户名", user));
        _form.Children.Add(Ui.Field("密码", pass));
        _form.Children.Add(tls);
        _form.Children.Add(Ui.Field("SNI", sni));
    }

    private void BuildTlsAndTransport(bool existing, bool defaultTls, ComboBox? securityMode = null)
    {
        var tlsSwitch = Ui.Check("启用 TLS", defaultTls);
        tlsSwitch.Tag = "tls_switch";
        var sni = Ui.Input("sni", existing ? (string?)_existing?["tls"]?["server_name"] ?? "" : "");
        var insecure = Ui.Check("跳过证书验证", existing && _existing?["tls"]?["insecure"]?.GetValue<bool>() == true);
        var fingerprint = Ui.Input("chrome", existing ? (string?)_existing?["tls"]?["utls"]?["fingerprint"] ?? "" : "");
        var pbk = Ui.Input("reality 公钥", existing ? (string?)_existing?["tls"]?["reality"]?["public_key"] ?? "" : "");
        var sid = Ui.Input("reality short id", existing ? (string?)_existing?["tls"]?["reality"]?["short_id"] ?? "" : "");
        AddRaw("tls_switch", tlsSwitch);
        AddRaw("sni", sni);
        AddRaw("insecure", insecure);
        AddRaw("fingerprint", fingerprint);
        AddRaw("pbk", pbk);
        AddRaw("sid", sid);

        var transport = Ui.Combo(new[] { "tcp", "ws", "grpc", "http" });
        if (existing && _existing?["transport"]?["type"]?.ToString() is { Length: > 0 } t)
        {
            var idx = (transport.ItemsSource as List<string>)!.IndexOf(t);
            if (idx >= 0) transport.SelectedIndex = idx;
        }
        var existingPath = (string?)_existing?["transport"]?["path"] ?? (string?)_existing?["transport"]?["service_name"] ?? "";
        var path = Ui.Input("/", existing ? existingPath : "");
        var host = Ui.Input("Host（可选）", existing ? (string?)_existing?["transport"]?["headers"]?["Host"] ?? "" : "");
        AddRaw("transport", transport);
        AddRaw("path", path);
        AddRaw("host", host);

        _form.Children.Add(new Border { Height = 1, Background = Palette.CardBorder, Margin = new Thickness(0, 4) });
        _form.Children.Add(tlsSwitch);
        _form.Children.Add(Ui.Field("SNI", sni));
        _form.Children.Add(insecure);
        _form.Children.Add(Ui.Field("uTLS 指纹", fingerprint, "例如 chrome，留空不启用"));

        if (securityMode is not null)
        {
            _form.Children.Add(Ui.Field("Reality 公钥", pbk));
            _form.Children.Add(Ui.Field("Reality short id", sid));
            securityMode.SelectionChanged += (_, _) =>
            {
                tlsSwitch.IsChecked = securityMode.SelectedIndex != 0;
            };
            if (securityMode.SelectedIndex > 0) tlsSwitch.IsChecked = true;
        }

        _form.Children.Add(new Border { Height = 1, Background = Palette.CardBorder, Margin = new Thickness(0, 4) });
        _form.Children.Add(Ui.Field("传输方式", transport));
        _form.Children.Add(Ui.Field("路径 / service name", path));
        _form.Children.Add(Ui.Field("Host 头", host));
    }

    private void Add(string label, Control control, string? hint = null)
        => _form.Children.Add(Ui.Field(label, control, hint));

    private void AddRaw(string key, Control control) => _fields[key] = control;

    private string Text(string key) => (_fields.TryGetValue(key, out var c) && c is TextBox tb ? tb.Text?.Trim() : null) ?? "";
    private string ComboText(string key) => (_fields.TryGetValue(key, out var c) && c is ComboBox cb ? cb.SelectedItem as string : null) ?? "";
    private int ComboIndex(string key) => _fields.TryGetValue(key, out var c) && c is ComboBox cb ? cb.SelectedIndex : -1;
    private bool Checked(string key) => _fields.TryGetValue(key, out var c) && c is CheckBox cb && cb.IsChecked == true;

    private void Save()
    {
        try
        {
            var type = SelectedType;
            var tag = Text("tag");
            var server = Text("server");
            var portText = Text("server_port");
            if (string.IsNullOrWhiteSpace(tag)) throw new FormatException("请填写标签。");
            if (string.IsNullOrWhiteSpace(server)) throw new FormatException("请填写服务器地址。");
            if (!int.TryParse(portText, out var port) || port is <= 0 or > 65535) throw new FormatException("端口无效。");
            var originalTag = (string?)_existing?["tag"];
            var tagChanged = _existing is null || !string.Equals(tag, originalTag, StringComparison.OrdinalIgnoreCase);
            if (tagChanged && _existingTags.Contains(tag))
                throw new FormatException("标签已存在，请换一个。");
            if (tag is "direct" or "block" or "proxy" or "auto") throw new FormatException("标签不能使用保留名称。");

            var ob = new JsonObject
            {
                ["type"] = type,
                ["tag"] = tag,
                ["server"] = server,
                ["server_port"] = port
            };

            switch (type)
            {
                case "shadowsocks":
                {
                    ob["method"] = ComboText("method");
                    ob["password"] = Text("password");
                    var plugin = ComboText("plugin");
                    if (ComboIndex("plugin") > 0)
                    {
                        ob["plugin"] = plugin;
                        if (Text("plugin_opts") is { Length: > 0 } opts) ob["plugin_opts"] = opts;
                    }
                    break;
                }
                case "vmess":
                {
                    RequireUuid(Text("uuid"));
                    ob["uuid"] = Text("uuid");
                    ob["security"] = ComboText("security");
                    ob["alter_id"] = int.TryParse(Text("alter_id"), out var aid) ? aid : 0;
                    ApplyTls(ob, type);
                    ApplyTransport(ob);
                    break;
                }
                case "vless":
                {
                    RequireUuid(Text("uuid"));
                    ob["uuid"] = Text("uuid");
                    var flow = ComboText("flow");
                    if (ComboIndex("flow") > 0) ob["flow"] = flow;
                    ApplyTls(ob, type);
                    ApplyTransport(ob);
                    break;
                }
                case "trojan":
                {
                    if (string.IsNullOrWhiteSpace(Text("password"))) throw new FormatException("请填写密码。");
                    ob["password"] = Text("password");
                    ApplyTls(ob, type);
                    ApplyTransport(ob);
                    break;
                }
                case "hysteria2":
                {
                    if (string.IsNullOrWhiteSpace(Text("password"))) throw new FormatException("请填写密码。");
                    ob["password"] = Text("password");
                    var tls = new JsonObject { ["enabled"] = true };
                    if (Text("sni") is { Length: > 0 } sni) tls["server_name"] = sni;
                    if (Checked("insecure")) tls["insecure"] = true;
                    ob["tls"] = tls;
                    var obfs = ComboText("obfs");
                    if (ComboIndex("obfs") > 0)
                    {
                        var o = new JsonObject { ["type"] = obfs };
                        if (Text("obfs_password") is { Length: > 0 } op) o["password"] = op;
                        ob["obfs"] = o;
                    }
                    break;
                }
                case "tuic":
                {
                    RequireUuid(Text("uuid"));
                    ob["uuid"] = Text("uuid");
                    ob["password"] = Text("password");
                    var tls = new JsonObject { ["enabled"] = true };
                    if (Text("sni") is { Length: > 0 } sni) tls["server_name"] = sni;
                    if (Checked("insecure")) tls["insecure"] = true;
                    ob["tls"] = tls;
                    ob["congestion_control"] = ComboText("congestion");
                    break;
                }
                case "socks":
                {
                    ob["version"] = "5";
                    if (Text("username") is { Length: > 0 } u) ob["username"] = u;
                    if (Text("password") is { Length: > 0 } p) ob["password"] = p;
                    break;
                }
                case "http":
                {
                    if (Text("username") is { Length: > 0 } u) ob["username"] = u;
                    if (Text("password") is { Length: > 0 } p) ob["password"] = p;
                    if (Checked("tls"))
                    {
                        var tls = new JsonObject { ["enabled"] = true };
                        if (Text("sni") is { Length: > 0 } sni) tls["server_name"] = sni;
                        ob["tls"] = tls;
                    }
                    break;
                }
            }

            if (_showDetour)
            {
                var detourIndex = ComboIndex("detour");
                if (detourIndex > 0 && detourIndex < _detourItems.Count)
                {
                    var detour = _detourItems[detourIndex];
                    if (string.Equals(detour, tag, StringComparison.OrdinalIgnoreCase))
                        throw new FormatException("前置节点不能是自己。");
                    ob["detour"] = detour;
                }
            }

            Result = ob;
            Close(ob);
        }
        catch (Exception ex)
        {
            _error.Text = L.Tr(ex.Message);
            _error.IsVisible = true;
        }
    }

    private static void RequireUuid(string uuid)
    {
        if (string.IsNullOrWhiteSpace(uuid)) throw new FormatException("请填写 UUID。");
    }

    private void ApplyTls(JsonObject ob, string type)
    {
        var securityMode = ComboText("security_mode");
        var enabled = Checked("tls_switch");
        var reality = securityMode == "reality";
        if (securityMode == "none") enabled = false;
        if (reality) enabled = true;
        if (!enabled && !reality) return;

        var tls = new JsonObject { ["enabled"] = true };
        if (Text("sni") is { Length: > 0 } sni) tls["server_name"] = sni;
        else if (Text("server") is { Length: > 0 } server) tls["server_name"] = server;
        if (Checked("insecure")) tls["insecure"] = true;
        if (Text("fingerprint") is { Length: > 0 } fp)
            tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = fp };
        if (reality)
        {
            var r = new JsonObject { ["enabled"] = true };
            if (Text("pbk") is { Length: > 0 } pbk) r["public_key"] = pbk;
            if (Text("sid") is { Length: > 0 } sid) r["short_id"] = sid;
            tls["reality"] = r;
        }
        ob["tls"] = tls;
    }

    private void ApplyTransport(JsonObject ob)
    {
        var transport = ComboText("transport");
        if (transport is not ("ws" or "grpc" or "http")) return;
        var t = new JsonObject { ["type"] = transport };
        var path = Text("path");
        var host = Text("host");
        if (transport == "grpc")
        {
            if (path.Length > 0) t["service_name"] = path.Trim('/');
        }
        else
        {
            if (path.Length > 0) t["path"] = path;
            if (host.Length > 0)
            {
                if (transport == "ws") t["headers"] = new JsonObject { ["Host"] = host };
                else t["host"] = new JsonArray(host);
            }
        }
        ob["transport"] = t;
    }
}
