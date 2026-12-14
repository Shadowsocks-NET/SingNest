using System.Text;
using System.Text.Json.Nodes;

namespace SingboxGui.Services;

public sealed class ProxyNode
{
    public string Type { get; init; } = "";
    public string Tag { get; init; } = "";
    public string Server { get; init; } = "";
    public int Port { get; init; }
    public JsonObject Outbound { get; init; } = new();

    public string Endpoint => $"{Server}:{Port}";
}

/// <summary>解析 ss / vmess / vless / trojan / hysteria2 / tuic 等分享链接为 sing-box outbound。</summary>
public static class LinkParser
{
    public static bool LooksLikeLink(string line)
    {
        var t = line.Trim();
        return t.StartsWith("ss://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("vless://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("hysteria2://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("hy2://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("tuic://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("socks://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    public static ProxyNode Parse(string raw)
    {
        var text = raw.Trim();
        if (text.Length == 0) throw new FormatException("空链接。");
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd <= 0) throw new FormatException("不是有效的分享链接。");
        var scheme = text[..schemeEnd].ToLowerInvariant();
        return scheme switch
        {
            "ss" => ParseSs(text),
            "vmess" => ParseVmess(text),
            "vless" => ParseVless(text),
            "trojan" => ParseTrojan(text),
            "hysteria2" or "hy2" => ParseHysteria2(text),
            "tuic" => ParseTuic(text),
            "socks" or "socks5" => ParseSocks(text),
            "http" or "https" => ParseHttp(text),
            _ => throw new NotSupportedException($"暂不支持 {scheme} 链接。")
        };
    }

    /// <summary>把一段可能包含多行的文本（链接或 base64）解析为节点列表。</summary>
    public static List<ProxyNode> ParseMany(string content, out List<string> errors)
    {
        errors = new List<string>();
        var result = new List<ProxyNode>();
        var text = content.Trim();

        // 纯 base64 节点列表
        if (!text.Contains("://") && text.Length > 32)
        {
            var decoded = TryBase64(text);
            if (decoded is not null && decoded.Contains("://"))
                text = decoded;
        }

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("#")) continue;
            if (!LooksLikeLink(line)) continue;
            try
            {
                result.Add(Parse(line));
            }
            catch (Exception ex)
            {
                errors.Add($"{Truncate(line, 60)} → {ex.Message}");
            }
        }
        return result;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    // ---------------------------------------------------------------- ss

    private static ProxyNode ParseSs(string text)
    {
        var rest = text[5..];
        var (body, tag) = SplitFragment(rest);
        string? query = null;
        var q = body.IndexOf('?');
        if (q >= 0)
        {
            query = body[(q + 1)..];
            body = body[..q];
        }

        string userInfo;
        string hostPort;
        var at = body.LastIndexOf('@');
        if (at >= 0)
        {
            userInfo = body[..at];
            hostPort = body[(at + 1)..];
        }
        else
        {
            var decoded = TryBase64(body) ?? throw new FormatException("无法解码 ss 链接。");
            var dat = decoded.LastIndexOf('@');
            if (dat < 0) throw new FormatException("ss 链接缺少服务器地址。");
            userInfo = decoded[..dat];
            hostPort = decoded[(dat + 1)..];
        }

        var credentials = TryBase64(Uri.UnescapeDataString(userInfo)) ?? Uri.UnescapeDataString(userInfo);
        var colon = credentials.IndexOf(':');
        if (colon < 0) throw new FormatException("ss 链接缺少加密方式或密码。");
        var method = credentials[..colon];
        var password = credentials[(colon + 1)..];
        SplitHostPort(hostPort, out var host, out var port);

        var ob = new JsonObject
        {
            ["type"] = "shadowsocks",
            ["tag"] = tag ?? $"ss-{host}:{port}",
            ["server"] = host,
            ["server_port"] = port,
            ["method"] = method,
            ["password"] = password
        };

        if (!string.IsNullOrWhiteSpace(query))
        {
            var qp = ParseQuery(query);
            if (qp.TryGetValue("plugin", out var pluginSpec) && !string.IsNullOrWhiteSpace(pluginSpec))
            {
                var semi = pluginSpec.IndexOf(';');
                var rawPlugin = semi > 0 ? pluginSpec[..semi] : pluginSpec;
                if (rawPlugin.Equals("simple-obfs", StringComparison.OrdinalIgnoreCase))
                    rawPlugin = "obfs-local";
                ob["plugin"] = rawPlugin;
                if (semi > 0)
                    ob["plugin_opts"] = pluginSpec[(semi + 1)..];
            }
        }

        return Build("shadowsocks", tag, host, port, ob);
    }

    // ---------------------------------------------------------------- vmess

    private static ProxyNode ParseVmess(string text)
    {
        var payload = text[8..];
        // 部分客户端会在 fragment 里附名称，vmess 本身用 ps 字段
        var decoded = TryBase64(payload);
        if (decoded is null)
        {
            var hash = payload.IndexOf('#');
            if (hash >= 0) decoded = TryBase64(payload[..hash]);
        }
        if (decoded is null) throw new FormatException("无法解码 vmess 链接。");

        var json = JsonNode.Parse(decoded) as JsonObject ?? throw new FormatException("vmess 内容不是有效的 JSON。");
        var host = Str(json, "add") ?? throw new FormatException("vmess 缺少服务器地址。");
        var port = Int(json, "port") ?? throw new FormatException("vmess 缺少端口。");
        var uuid = Str(json, "id") ?? throw new FormatException("vmess 缺少 uuid。");
        var name = Str(json, "ps");
        var net = (Str(json, "net") ?? "tcp").ToLowerInvariant();
        var headerType = (Str(json, "type") ?? "").ToLowerInvariant();
        var path = Str(json, "path") ?? "";
        var hostHeader = Str(json, "host") ?? "";
        var tlsMode = (Str(json, "tls") ?? "").ToLowerInvariant();
        var sni = Str(json, "sni");
        var alpn = Str(json, "alpn");
        var fingerprint = Str(json, "fp");

        var ob = new JsonObject
        {
            ["type"] = "vmess",
            ["tag"] = string.IsNullOrWhiteSpace(name) ? $"vmess-{host}:{port}" : name!,
            ["server"] = host,
            ["server_port"] = port,
            ["uuid"] = uuid,
            ["security"] = Str(json, "scy") ?? "auto",
            ["alter_id"] = Int(json, "aid") ?? 0
        };

        if (tlsMode is "tls" or "reality")
        {
            var tls = new JsonObject
            {
                ["enabled"] = true,
                ["server_name"] = string.IsNullOrWhiteSpace(sni) ? (string.IsNullOrWhiteSpace(hostHeader) ? host : hostHeader) : sni
            };
            if (!string.IsNullOrWhiteSpace(alpn))
            {
                var alpnArr = ToArray(alpn);
                if (alpnArr.Count > 0) tls["alpn"] = alpnArr;
            }
            if (!string.IsNullOrWhiteSpace(fingerprint))
                tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = fingerprint };
            ob["tls"] = tls;
        }

        var transport = BuildTransport(net, hostHeader, path, headerType);
        if (transport is not null) ob["transport"] = transport;

        return Build("vmess", name, host, port, ob);
    }

    // ---------------------------------------------------------------- vless

    private static ProxyNode ParseVless(string text)
    {
        var (body, tag) = SplitFragment(text[8..]);
        var q = body.IndexOf('?');
        var query = q >= 0 ? ParseQuery(body[(q + 1)..]) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (q >= 0) body = body[..q];
        var at = body.LastIndexOf('@');
        if (at < 0) throw new FormatException("vless 链接格式错误。");
        var uuid = Uri.UnescapeDataString(body[..at]);
        SplitHostPort(body[(at + 1)..], out var host, out var port);

        var ob = new JsonObject
        {
            ["type"] = "vless",
            ["tag"] = tag ?? $"vless-{host}:{port}",
            ["server"] = host,
            ["server_port"] = port,
            ["uuid"] = uuid
        };
        if (query.TryGetValue("flow", out var flow) && !string.IsNullOrWhiteSpace(flow))
            ob["flow"] = flow;

        ApplySecurity(ob, query, host);
        var net = Q(query, "type") ?? "tcp";
        var transport = BuildTransport(net, Q(query, "host") ?? "", Q(query, "path") ?? "", Q(query, "headerType") ?? "");
        if (transport is not null) ob["transport"] = transport;

        return Build("vless", tag, host, port, ob);
    }

    // ---------------------------------------------------------------- trojan

    private static ProxyNode ParseTrojan(string text)
    {
        var (body, tag) = SplitFragment(text[9..]);
        var q = body.IndexOf('?');
        var query = q >= 0 ? ParseQuery(body[(q + 1)..]) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (q >= 0) body = body[..q];
        var at = body.LastIndexOf('@');
        if (at < 0) throw new FormatException("trojan 链接格式错误。");
        var password = Uri.UnescapeDataString(body[..at]);
        SplitHostPort(body[(at + 1)..], out var host, out var port);

        var ob = new JsonObject
        {
            ["type"] = "trojan",
            ["tag"] = tag ?? $"trojan-{host}:{port}",
            ["server"] = host,
            ["server_port"] = port,
            ["password"] = password
        };

        var security = (Q(query, "security") ?? "tls").ToLowerInvariant();
        if (security != "none")
        {
            var tls = new JsonObject
            {
                ["enabled"] = true,
                ["server_name"] = Q(query, "sni") ?? Q(query, "peer") ?? host
            };
            if (IsTrue(Q(query, "allowInsecure")) || IsTrue(Q(query, "insecure")))
                tls["insecure"] = true;
            if (Q(query, "alpn") is { Length: > 0 } alpn)
                tls["alpn"] = ToArray(alpn);
            if (Q(query, "fp") is { Length: > 0 } fp)
                tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = fp };
            ob["tls"] = tls;
        }

        var transport = BuildTransport(Q(query, "type") ?? "tcp", Q(query, "host") ?? "", Q(query, "path") ?? "", Q(query, "headerType") ?? "");
        if (transport is not null) ob["transport"] = transport;

        return Build("trojan", tag, host, port, ob);
    }

    // ---------------------------------------------------------------- hysteria2

    private static ProxyNode ParseHysteria2(string text)
    {
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        var (body, tag) = SplitFragment(text[(schemeEnd + 3)..]);
        var q = body.IndexOf('?');
        var query = q >= 0 ? ParseQuery(body[(q + 1)..]) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (q >= 0) body = body[..q];
        var at = body.LastIndexOf('@');
        if (at < 0) throw new FormatException("hysteria2 链接缺少密码或服务器。");
        var password = Uri.UnescapeDataString(body[..at]);
        SplitHostPort(body[(at + 1)..], out var host, out var port);

        var tls = new JsonObject
        {
            ["enabled"] = true,
            ["server_name"] = Q(query, "sni") ?? Q(query, "peer") ?? host
        };
        if (IsTrue(Q(query, "insecure")) || IsTrue(Q(query, "allowInsecure")) || IsTrue(Q(query, "allow_insecure")))
            tls["insecure"] = true;
        if (Q(query, "alpn") is { Length: > 0 } alpn)
            tls["alpn"] = ToArray(alpn);

        var ob = new JsonObject
        {
            ["type"] = "hysteria2",
            ["tag"] = tag ?? $"hy2-{host}:{port}",
            ["server"] = host,
            ["server_port"] = port,
            ["password"] = password,
            ["tls"] = tls
        };

        if (Q(query, "obfs") is { Length: > 0 } obfs)
        {
            var obfsObj = new JsonObject { ["type"] = obfs };
            if (Q(query, "obfs-password") is { Length: > 0 } op) obfsObj["password"] = op;
            ob["obfs"] = obfsObj;
        }
        if (int.TryParse(Q(query, "upmbps") ?? Q(query, "up"), out var up)) ob["up_mbps"] = up;
        if (int.TryParse(Q(query, "downmbps") ?? Q(query, "down"), out var down)) ob["down_mbps"] = down;

        return Build("hysteria2", tag, host, port, ob);
    }

    // ---------------------------------------------------------------- tuic

    private static ProxyNode ParseTuic(string text)
    {
        var (body, tag) = SplitFragment(text[7..]);
        var q = body.IndexOf('?');
        var query = q >= 0 ? ParseQuery(body[(q + 1)..]) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (q >= 0) body = body[..q];
        var at = body.LastIndexOf('@');
        if (at < 0) throw new FormatException("tuic 链接格式错误。");
        var userInfo = Uri.UnescapeDataString(body[..at]);
        var colon = userInfo.IndexOf(':');
        if (colon < 0) throw new FormatException("tuic 链接缺少密码。");
        var uuid = userInfo[..colon];
        var password = userInfo[(colon + 1)..];
        SplitHostPort(body[(at + 1)..], out var host, out var port);

        var tls = new JsonObject
        {
            ["enabled"] = true,
            ["server_name"] = Q(query, "sni") ?? host
        };
        if (IsTrue(Q(query, "allow_insecure")) || IsTrue(Q(query, "insecure")))
            tls["insecure"] = true;
        if (Q(query, "alpn") is { Length: > 0 } alpn)
            tls["alpn"] = ToArray(alpn);

        var ob = new JsonObject
        {
            ["type"] = "tuic",
            ["tag"] = tag ?? $"tuic-{host}:{port}",
            ["server"] = host,
            ["server_port"] = port,
            ["uuid"] = uuid,
            ["password"] = password,
            ["tls"] = tls
        };
        if (Q(query, "congestion_control") is { Length: > 0 } cc) ob["congestion_control"] = cc;
        if (Q(query, "udp_relay_mode") is { Length: > 0 } urm) ob["udp_relay_mode"] = urm;

        return Build("tuic", tag, host, port, ob);
    }

    // ---------------------------------------------------------------- socks / http

    private static ProxyNode ParseSocks(string text)
    {
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        var (body, tag) = SplitFragment(text[(schemeEnd + 3)..]);
        var q = body.IndexOf('?');
        if (q >= 0) body = body[..q];
        var at = body.LastIndexOf('@');
        string? user = null, pass = null;
        var hostPort = body;
        if (at >= 0)
        {
            var ui = Uri.UnescapeDataString(body[..at]);
            var decoded = TryBase64(ui) ?? ui;
            var colon = decoded.IndexOf(':');
            if (colon >= 0)
            {
                user = decoded[..colon];
                pass = decoded[(colon + 1)..];
            }
            else user = decoded;
            hostPort = body[(at + 1)..];
        }
        SplitHostPort(hostPort, out var host, out var port);
        var ob = new JsonObject
        {
            ["type"] = "socks",
            ["tag"] = tag ?? $"socks-{host}:{port}",
            ["server"] = host,
            ["server_port"] = port,
            ["version"] = "5"
        };
        if (!string.IsNullOrEmpty(user)) ob["username"] = user;
        if (!string.IsNullOrEmpty(pass)) ob["password"] = pass;
        return Build("socks", tag, host, port, ob);
    }

    private static ProxyNode ParseHttp(string text)
    {
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        var isTls = text.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        var (body, tag) = SplitFragment(text[(schemeEnd + 3)..]);
        var q = body.IndexOf('?');
        if (q >= 0) body = body[..q];
        var at = body.LastIndexOf('@');
        string? user = null, pass = null;
        var hostPort = body;
        if (at >= 0)
        {
            var ui = Uri.UnescapeDataString(body[..at]);
            var decoded = TryBase64(ui) ?? ui;
            var colon = decoded.IndexOf(':');
            user = colon >= 0 ? decoded[..colon] : decoded;
            pass = colon >= 0 ? decoded[(colon + 1)..] : null;
            hostPort = body[(at + 1)..];
        }
        SplitHostPort(hostPort, out var host, out var port);
        var ob = new JsonObject
        {
            ["type"] = "http",
            ["tag"] = tag ?? $"http-{host}:{port}",
            ["server"] = host,
            ["server_port"] = port
        };
        if (!string.IsNullOrEmpty(user)) ob["username"] = user;
        if (!string.IsNullOrEmpty(pass)) ob["password"] = pass;
        if (isTls) ob["tls"] = new JsonObject { ["enabled"] = true, ["server_name"] = host };
        return Build("http", tag, host, port, ob);
    }

    // ---------------------------------------------------------------- helpers

    private static ProxyNode Build(string type, string? tag, string host, int port, JsonObject ob)
    {
        var finalTag = string.IsNullOrWhiteSpace(tag) ? $"{type}-{host}:{port}" : tag.Trim();
        ob["tag"] = finalTag;
        return new ProxyNode { Type = type, Tag = finalTag, Server = host, Port = port, Outbound = ob };
    }

    private static void ApplySecurity(JsonObject ob, Dictionary<string, string> query, string host)
    {
        var security = (Q(query, "security") ?? "none").ToLowerInvariant();
        if (security is not ("tls" or "reality")) return;

        var tls = new JsonObject
        {
            ["enabled"] = true,
            ["server_name"] = Q(query, "sni") ?? Q(query, "peer") ?? host
        };
        if (IsTrue(Q(query, "allowInsecure")) || IsTrue(Q(query, "insecure")))
            tls["insecure"] = true;
        if (Q(query, "alpn") is { Length: > 0 } alpn)
            tls["alpn"] = ToArray(alpn);
        if (Q(query, "fp") is { Length: > 0 } fp)
            tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = fp };

        if (security == "reality")
        {
            var reality = new JsonObject { ["enabled"] = true };
            if (Q(query, "pbk") is { Length: > 0 } pbk) reality["public_key"] = pbk;
            if (Q(query, "sid") is { Length: > 0 } sid) reality["short_id"] = sid;
            tls["reality"] = reality;
        }
        ob["tls"] = tls;
    }

    private static JsonObject? BuildTransport(string net, string host, string path, string headerType)
    {
        switch (net.ToLowerInvariant())
        {
            case "ws":
            case "websocket":
            {
                var t = new JsonObject { ["type"] = "ws" };
                if (!string.IsNullOrWhiteSpace(path)) t["path"] = path;
                if (!string.IsNullOrWhiteSpace(host))
                    t["headers"] = new JsonObject { ["Host"] = host };
                if (string.Equals(headerType, "earlydata", StringComparison.OrdinalIgnoreCase))
                    t["max_early_data"] = 2048;
                return t;
            }
            case "grpc":
            {
                var t = new JsonObject { ["type"] = "grpc" };
                if (!string.IsNullOrWhiteSpace(path)) t["service_name"] = path.TrimStart('/');
                return t;
            }
            case "h2":
            case "http":
            {
                var t = new JsonObject { ["type"] = "http" };
                if (!string.IsNullOrWhiteSpace(path)) t["path"] = path;
                if (!string.IsNullOrWhiteSpace(host)) t["host"] = ToArray(host);
                return t;
            }
            case "quic":
                return new JsonObject { ["type"] = "quic" };
            case "tcp":
                if (string.Equals(headerType, "http", StringComparison.OrdinalIgnoreCase))
                {
                    var t = new JsonObject { ["type"] = "http", ["method"] = "GET" };
                    if (!string.IsNullOrWhiteSpace(path)) t["path"] = path;
                    if (!string.IsNullOrWhiteSpace(host)) t["host"] = ToArray(host);
                    return t;
                }
                return null;
            default:
                return null;
        }
    }

    private static JsonArray ToArray(string value)
    {
        var arr = new JsonArray();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            arr.Add(part);
        return arr;
    }

    private static string? Q(Dictionary<string, string> query, string key)
        => query.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static bool IsTrue(string? value)
        => value is not null && (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));

    public static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = part.IndexOf('=');
            string key, value;
            if (idx < 0)
            {
                key = Uri.UnescapeDataString(part);
                value = "";
            }
            else
            {
                key = Uri.UnescapeDataString(part[..idx]);
                value = Uri.UnescapeDataString(part[(idx + 1)..]);
            }
            if (key.Length > 0) result[key] = value;
        }
        return result;
    }

    public static (string body, string? tag) SplitFragment(string input)
    {
        var hash = input.IndexOf('#');
        if (hash < 0) return (input, null);
        var tag = Uri.UnescapeDataString(input[(hash + 1)..]);
        return (input[..hash], string.IsNullOrWhiteSpace(tag) ? null : tag);
    }

    public static void SplitHostPort(string input, out string host, out int port)
    {
        input = input.Trim().TrimEnd('/');
        if (input.StartsWith('['))
        {
            var end = input.IndexOf(']');
            if (end < 0) throw new FormatException("IPv6 地址格式错误。");
            host = input[1..end];
            if (end + 1 >= input.Length || input[end + 1] != ':')
                throw new FormatException("缺少端口。");
            if (!int.TryParse(input[(end + 2)..], out port) || port is <= 0 or > 65535)
                throw new FormatException("端口无效。");
            return;
        }
        var idx = input.LastIndexOf(':');
        if (idx <= 0) throw new FormatException("缺少端口。");
        host = input[..idx];
        if (!int.TryParse(input[(idx + 1)..], out port) || port is <= 0 or > 65535)
            throw new FormatException("端口无效。");
    }

    public static string? TryBase64(string input)
    {
        var s = input.Trim().Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
            case 1: return null;
        }
        try
        {
            var bytes = Convert.FromBase64String(s);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static string? Str(JsonObject obj, string key)
    {
        var node = obj[key];
        if (node is null) return null;
        return node.GetValueKind() == System.Text.Json.JsonValueKind.String
            ? node.GetValue<string>()
            : node.ToString();
    }

    private static int? Int(JsonObject obj, string key)
    {
        var s = Str(obj, key);
        return int.TryParse(s, out var v) ? v : null;
    }
}
