using System.Text.Json.Nodes;
using YamlDotNet.Serialization;

namespace SingboxGui.Services;

public sealed class ClashGroup
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "select";
    public List<string> Members { get; set; } = new();
    public string? Url { get; set; }
    public int Interval { get; set; } = 300;
}

public sealed class ClashConversionResult
{
    public List<ProxyNode> Nodes { get; } = new();
    public List<ClashGroup> Groups { get; } = new();
    public List<JsonObject> Rules { get; } = new();
    public List<string> Warnings { get; } = new();
    public string? FinalPolicy { get; set; }
    public int SkippedProxies { get; set; }
    public bool HasRules => Rules.Count > 0;
}

/// <summary>把 Clash / Clash.Meta 订阅转换为 sing-box 的出站与路由规则。</summary>
public static class ClashConverter
{
    public static bool LooksLikeClash(string text)
    {
        var t = text.TrimStart();
        return t.Contains("proxies:", StringComparison.Ordinal)
            && (t.Contains("proxy-groups:", StringComparison.Ordinal) || t.Contains("rules:", StringComparison.Ordinal) || t.StartsWith("port:", StringComparison.Ordinal) || t.Contains("\nport:", StringComparison.Ordinal));
    }

    public static ClashConversionResult Convert(string yamlText)
    {
        var result = new ClashConversionResult();
        object? rootObject;
        try
        {
            var deserializer = new DeserializerBuilder().Build();
            rootObject = deserializer.Deserialize<object>(yamlText);
        }
        catch (Exception ex)
        {
            throw new FormatException($"YAML 解析失败：{ex.Message}");
        }

        if (AsMap(rootObject) is not { } root)
            throw new FormatException("订阅内容不是有效的 Clash 配置。");

        var usedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "direct", "block", "proxy", "auto" };
        var nameToTag = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var proxies = AsList(root.GetValueOrDefault("proxies"));
        foreach (var item in proxies)
        {
            if (AsMap(item) is not { } proxy) continue;
            var name = S(proxy.GetValueOrDefault("name")) ?? "";
            var type = S(proxy.GetValueOrDefault("type")) ?? "";
            JsonObject? converted = null;
            try
            {
                converted = ConvertProxy(proxy, type);
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"{name}：{ex.Message}");
            }

            // Clash Meta 的 dialer-proxy 与 sing-box 的 detour 同义，稍后解析成最终 tag
            if (converted is not null && S(proxy.GetValueOrDefault("dialer-proxy")) is { Length: > 0 } dialer)
                converted["detour"] = dialer;

            if (converted is null)
            {
                result.SkippedProxies++;
                if (!string.IsNullOrEmpty(name)) result.Warnings.Add($"跳过不支持的节点：{name}（{type}）");
                continue;
            }

            var node = new ProxyNode
            {
                Type = (string?)converted["type"] ?? type,
                Tag = name,
                Server = (string?)converted["server"] ?? "",
                Port = int.TryParse(converted["server_port"]?.ToString(), out var parsedPort) ? parsedPort : 0,
                Outbound = converted
            };

            var desired = string.IsNullOrWhiteSpace(name) ? node.Tag : name;
            var tag = UniqueTag(desired, usedTags);
            var outbound = (JsonObject)node.Outbound.DeepClone();
            outbound["tag"] = tag;
            var fixedNode = new ProxyNode
            {
                Type = node.Type,
                Tag = tag,
                Server = node.Server,
                Port = node.Port,
                Outbound = outbound
            };
            result.Nodes.Add(fixedNode);
            if (!string.IsNullOrEmpty(name)) nameToTag[name] = tag;
        }

        var groups = AsList(root.GetValueOrDefault("proxy-groups"));
        var pendingGroups = new List<(string rawName, string groupTag, string type, List<string> rawMembers, string? url, int interval)>();

        // 第一遍：先登记所有代理组名称，支持组间前向引用（例如顶层 PROXY 引用下方自动/地区组）
        foreach (var item in groups)
        {
            if (AsMap(item) is not { } group) continue;
            var name = S(group.GetValueOrDefault("name")) ?? "";
            if (string.IsNullOrWhiteSpace(name)) continue;
            var rawMembers = AsList(group.GetValueOrDefault("proxies"))
                .Select(S)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => m!)
                .ToList();
            if (rawMembers.Count == 0) continue;

            var type = (S(group.GetValueOrDefault("type")) ?? "select").ToLowerInvariant();
            var groupTag = UniqueTag(name, usedTags);
            nameToTag[name] = groupTag;
            pendingGroups.Add((name, groupTag, type, rawMembers, S(group.GetValueOrDefault("url")), I(group.GetValueOrDefault("interval"), 300)));
        }

        // 第二遍：解析各组成员，并循环剔除空组及其悬空引用
        foreach (var (_, groupTag, type, rawMembers, url, interval) in pendingGroups)
        {
            var members = new List<string>();
            foreach (var memberName in rawMembers)
            {
                var tag = ResolvePolicy(memberName, nameToTag);
                if (tag is not null &&
                    !string.Equals(tag, groupTag, StringComparison.OrdinalIgnoreCase) &&
                    !members.Contains(tag, StringComparer.OrdinalIgnoreCase))
                {
                    members.Add(tag);
                }
            }

            result.Groups.Add(new ClashGroup
            {
                Name = groupTag,
                Type = type,
                Members = members,
                Url = url,
                Interval = interval
            });
        }

        bool removedAny;
        do
        {
            removedAny = false;
            var emptyTags = result.Groups
                .Where(g => g.Members.Count == 0)
                .Select(g => g.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (emptyTags.Count == 0) break;

            removedAny = true;
            result.Groups.RemoveAll(g => emptyTags.Contains(g.Name));
            foreach (var g in result.Groups)
                g.Members.RemoveAll(m => emptyTags.Contains(m));
            foreach (var (rawName, groupTag, _, _, _, _) in pendingGroups)
            {
                if (emptyTags.Contains(groupTag))
                    nameToTag.Remove(rawName);
            }
        } while (removedAny);

        // 解析 dialer-proxy：名称 → 最终 tag；无法解析或指向自己时丢弃
        foreach (var node in result.Nodes)
        {
            if (node.Outbound is not JsonObject outbound) continue;
            if ((string?)outbound["detour"] is not { Length: > 0 } detourName) continue;
            if (nameToTag.TryGetValue(detourName, out var upstreamTag) &&
                !string.Equals(upstreamTag, node.Tag, StringComparison.OrdinalIgnoreCase))
            {
                outbound["detour"] = upstreamTag;
            }
            else
            {
                outbound.Remove("detour");
                result.Warnings.Add($"{node.Tag}：dialer-proxy 指向的“{detourName}”无法解析，已忽略。");
            }
        }

        // 规则
        foreach (var item in AsList(root.GetValueOrDefault("rules")))
        {
            var rule = S(item);
            if (string.IsNullOrWhiteSpace(rule)) continue;
            var converted = ConvertRule(rule, nameToTag, result);
            if (converted is not null) result.Rules.Add(converted);
        }

        return result;
    }

    private static JsonObject? ConvertProxy(Dictionary<string, object?> p, string type)
    {
        type = type.ToLowerInvariant();
        var server = S(p.GetValueOrDefault("server")) ?? throw new FormatException("缺少 server。");
        var port = I(p.GetValueOrDefault("port"), 0);
        if (port <= 0) throw new FormatException("端口无效。");
        var name = S(p.GetValueOrDefault("name")) ?? $"{type}-{server}:{port}";

        switch (type)
        {
            case "ss":
            {
                var method = S(p.GetValueOrDefault("cipher")) ?? "aes-256-gcm";
                var password = S(p.GetValueOrDefault("password")) ?? "";
                var ob = new JsonObject
                {
                    ["type"] = "shadowsocks",
                    ["tag"] = name,
                    ["server"] = server,
                    ["server_port"] = port,
                    ["method"] = method,
                    ["password"] = password
                };
                if (p.TryGetValue("plugin", out var plugin) && S(plugin) is { Length: > 0 } pluginName)
                {
                    if (pluginName.Equals("obfs", StringComparison.OrdinalIgnoreCase))
                    {
                        ob["plugin"] = "obfs-local";
                        var opts = new List<string>();
                        if (AsMap(p.GetValueOrDefault("plugin-opts")) is { } po)
                        {
                            var mode = S(po.GetValueOrDefault("mode"));
                            var host = S(po.GetValueOrDefault("host"));
                            if (!string.IsNullOrEmpty(mode)) opts.Add($"obfs={mode}");
                            if (!string.IsNullOrEmpty(host)) opts.Add($"obfs-host={host}");
                        }
                        if (opts.Count > 0) ob["plugin_opts"] = string.Join(';', opts);
                    }
                    else if (pluginName.Contains("v2ray", StringComparison.OrdinalIgnoreCase))
                    {
                        ob["plugin"] = "v2ray-plugin";
                        var opts = new List<string>();
                        if (AsMap(p.GetValueOrDefault("plugin-opts")) is { } po)
                        {
                            var mode = S(po.GetValueOrDefault("mode"));
                            var host = S(po.GetValueOrDefault("host"));
                            var path = S(po.GetValueOrDefault("path"));
                            if (!string.IsNullOrEmpty(mode)) opts.Add($"mode={mode}");
                            if (!string.IsNullOrEmpty(host)) opts.Add($"host={host}");
                            if (!string.IsNullOrEmpty(path)) opts.Add($"path={path}");
                            if (B(po.GetValueOrDefault("tls"))) opts.Add("tls");
                        }
                        if (opts.Count > 0) ob["plugin_opts"] = string.Join(';', opts);
                    }
                }
                if (B(p.GetValueOrDefault("udp-over-tcp"))) ob["udp_over_tcp"] = true;
                return ob;
            }

            case "vmess":
            {
                var ob = new JsonObject
                {
                    ["type"] = "vmess",
                    ["tag"] = name,
                    ["server"] = server,
                    ["server_port"] = port,
                    ["uuid"] = S(p.GetValueOrDefault("uuid")) ?? throw new FormatException("缺少 uuid。"),
                    ["security"] = S(p.GetValueOrDefault("cipher")) ?? "auto",
                    ["alter_id"] = I(p.GetValueOrDefault("alterId"), 0)
                };
                if (CreateTls(p, defaultEnabled: false) is { } tls) ob["tls"] = tls;
                if (CreateTransport(p) is { } transport) ob["transport"] = transport;
                return ob;
            }

            case "vless":
            {
                var ob = new JsonObject
                {
                    ["type"] = "vless",
                    ["tag"] = name,
                    ["server"] = server,
                    ["server_port"] = port,
                    ["uuid"] = S(p.GetValueOrDefault("uuid")) ?? throw new FormatException("缺少 uuid。")
                };
                if (S(p.GetValueOrDefault("flow")) is { Length: > 0 } flow) ob["flow"] = flow;
                if (CreateTls(p, defaultEnabled: false) is { } tls) ob["tls"] = tls;
                if (CreateTransport(p) is { } transport) ob["transport"] = transport;
                return ob;
            }

            case "trojan":
            {
                var ob = new JsonObject
                {
                    ["type"] = "trojan",
                    ["tag"] = name,
                    ["server"] = server,
                    ["server_port"] = port,
                    ["password"] = S(p.GetValueOrDefault("password")) ?? throw new FormatException("缺少 password。")
                };
                if (CreateTls(p, defaultEnabled: true) is { } tls) ob["tls"] = tls;
                if (CreateTransport(p) is { } transport) ob["transport"] = transport;
                return ob;
            }

            case "hysteria2":
            case "hy2":
            {
                var ob = new JsonObject
                {
                    ["type"] = "hysteria2",
                    ["tag"] = name,
                    ["server"] = server,
                    ["server_port"] = port,
                    ["password"] = S(p.GetValueOrDefault("password")) ?? S(p.GetValueOrDefault("auth")) ?? throw new FormatException("缺少 password。")
                };
                if (CreateTls(p, defaultEnabled: true) is { } tls) ob["tls"] = tls;
                if (S(p.GetValueOrDefault("obfs")) is { Length: > 0 } obfs)
                {
                    var o = new JsonObject { ["type"] = obfs };
                    if (S(p.GetValueOrDefault("obfs-password")) is { Length: > 0 } op) o["password"] = op;
                    ob["obfs"] = o;
                }
                var upMbps = ParseMbps(p.GetValueOrDefault("up"));
                var downMbps = ParseMbps(p.GetValueOrDefault("down"));
                if (upMbps > 0) ob["up_mbps"] = upMbps;
                if (downMbps > 0) ob["down_mbps"] = downMbps;
                return ob;
            }

            case "tuic":
            {
                var ob = new JsonObject
                {
                    ["type"] = "tuic",
                    ["tag"] = name,
                    ["server"] = server,
                    ["server_port"] = port,
                    ["uuid"] = S(p.GetValueOrDefault("uuid")) ?? throw new FormatException("缺少 uuid。"),
                    ["password"] = S(p.GetValueOrDefault("password")) ?? ""
                };
                if (S(p.GetValueOrDefault("congestion-controller")) is { Length: > 0 } cc) ob["congestion_control"] = cc;
                if (S(p.GetValueOrDefault("udp-relay-mode")) is { Length: > 0 } urm) ob["udp_relay_mode"] = urm;
                if (CreateTls(p, defaultEnabled: true) is { } tls) ob["tls"] = tls;
                return ob;
            }

            case "socks5":
            {
                var ob = new JsonObject
                {
                    ["type"] = "socks",
                    ["tag"] = name,
                    ["server"] = server,
                    ["server_port"] = port,
                    ["version"] = "5"
                };
                if (S(p.GetValueOrDefault("username")) is { Length: > 0 } u) ob["username"] = u;
                if (S(p.GetValueOrDefault("password")) is { Length: > 0 } pw) ob["password"] = pw;
                return ob;
            }

            case "http":
            {
                var ob = new JsonObject
                {
                    ["type"] = "http",
                    ["tag"] = name,
                    ["server"] = server,
                    ["server_port"] = port
                };
                if (S(p.GetValueOrDefault("username")) is { Length: > 0 } u) ob["username"] = u;
                if (S(p.GetValueOrDefault("password")) is { Length: > 0 } pw) ob["password"] = pw;
                if (B(p.GetValueOrDefault("tls")))
                {
                    var tls = new JsonObject { ["enabled"] = true, ["server_name"] = S(p.GetValueOrDefault("sni")) ?? server };
                    if (B(p.GetValueOrDefault("skip-cert-verify"))) tls["insecure"] = true;
                    ob["tls"] = tls;
                }
                return ob;
            }

            default:
                return null;
        }
    }

    private static JsonObject? CreateTls(Dictionary<string, object?> p, bool defaultEnabled)
    {
        var enabled = p.ContainsKey("tls") ? B(p.GetValueOrDefault("tls")) : defaultEnabled;
        var reality = AsMap(p.GetValueOrDefault("reality-opts"));
        if (!enabled && reality is null) return null;

        var serverName = S(p.GetValueOrDefault("servername")) ?? S(p.GetValueOrDefault("sni")) ?? S(p.GetValueOrDefault("server"));
        var tlsObj = new JsonObject { ["enabled"] = true };
        if (!string.IsNullOrWhiteSpace(serverName)) tlsObj["server_name"] = serverName;
        if (B(p.GetValueOrDefault("skip-cert-verify"))) tlsObj["insecure"] = true;
        var alpnRaw = p.GetValueOrDefault("alpn");
        if (alpnRaw is IEnumerable<object> alpnList && alpnRaw is not string)
        {
            var items = alpnList.Select(S).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => (JsonNode?)x!.Trim()).ToArray();
            if (items.Length > 0) tlsObj["alpn"] = new JsonArray(items);
        }
        else if (S(alpnRaw) is { Length: > 0 } alpn)
        {
            var items = alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => (JsonNode?)x).ToArray();
            if (items.Length > 0) tlsObj["alpn"] = new JsonArray(items);
        }
        if (S(p.GetValueOrDefault("client-fingerprint")) is { Length: > 0 } fp)
            tlsObj["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = fp };
        if (reality is not null)
        {
            var r = new JsonObject { ["enabled"] = true };
            if (S(reality.GetValueOrDefault("public-key")) is { Length: > 0 } pk) r["public_key"] = pk;
            if (S(reality.GetValueOrDefault("short-id")) is { Length: > 0 } sid) r["short_id"] = sid;
            tlsObj["reality"] = r;
        }
        return tlsObj;
    }

    private static JsonObject? CreateTransport(Dictionary<string, object?> p)
    {
        var network = (S(p.GetValueOrDefault("network")) ?? "tcp").ToLowerInvariant();
        switch (network)
        {
            case "ws":
            {
                var t = new JsonObject { ["type"] = "ws" };
                if (AsMap(p.GetValueOrDefault("ws-opts")) is { } ws)
                {
                    if (S(ws.GetValueOrDefault("path")) is { Length: > 0 } path) t["path"] = path;
                    if (AsMap(ws.GetValueOrDefault("headers")) is { } headers)
                    {
                        var host = S(headers.GetValueOrDefault("Host")) ?? S(headers.GetValueOrDefault("host"));
                        if (!string.IsNullOrWhiteSpace(host)) t["headers"] = new JsonObject { ["Host"] = host };
                    }
                    if (S(ws.GetValueOrDefault("max-early-data")) is { Length: > 0 } early && int.TryParse(early, out var n))
                        t["max_early_data"] = n;
                }
                return t;
            }
            case "grpc":
            {
                var t = new JsonObject { ["type"] = "grpc" };
                if (AsMap(p.GetValueOrDefault("grpc-opts")) is { } grpc && S(grpc.GetValueOrDefault("grpc-service-name")) is { Length: > 0 } sn)
                    t["service_name"] = sn;
                return t;
            }
            case "h2":
            {
                var t = new JsonObject { ["type"] = "http" };
                if (AsMap(p.GetValueOrDefault("h2-opts")) is { } h2)
                {
                    if (S(h2.GetValueOrDefault("path")) is { Length: > 0 } path) t["path"] = path;
                    var hosts = AsList(h2.GetValueOrDefault("host"));
                    if (hosts.Count > 0)
                        t["host"] = new JsonArray(hosts.Select(h => (JsonNode?)(S(h) ?? "")).Where(h => h!.ToString().Length > 0).ToArray());
                }
                return t;
            }
            case "http":
            {
                var t = new JsonObject { ["type"] = "http" };
                if (AsMap(p.GetValueOrDefault("http-opts")) is { } http)
                {
                    var paths = AsList(http.GetValueOrDefault("path"));
                    if (paths.Count > 0 && S(paths[0]) is { Length: > 0 } path) t["path"] = path;
                    if (AsMap(http.GetValueOrDefault("headers")) is { } headers && AsList(headers.GetValueOrDefault("Host")).Count > 0)
                        t["host"] = new JsonArray(AsList(headers.GetValueOrDefault("Host")).Select(h => (JsonNode?)(S(h) ?? "")).ToArray());
                }
                return t;
            }
            default:
                return null;
        }
    }

    private static JsonObject? ConvertRule(string rule, Dictionary<string, string> nameToTag, ClashConversionResult result)
    {
        var parts = rule.Split(',').Select(x => x.Trim()).ToArray();
        if (parts.Length < 2) return null;
        var type = parts[0].ToUpperInvariant();
        var value = parts.Length > 1 ? parts[1] : "";

        string? Policy(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (raw.Equals("DIRECT", StringComparison.OrdinalIgnoreCase)) return "direct";
            if (raw.Equals("REJECT", StringComparison.OrdinalIgnoreCase) || raw.Equals("REJECT-DROP", StringComparison.OrdinalIgnoreCase)) return "block";
            if (raw.Equals("PASS", StringComparison.OrdinalIgnoreCase)) return "direct";
            return nameToTag.TryGetValue(raw, out var tag) ? tag : null;
        }

        if (type == "MATCH")
        {
            result.FinalPolicy = Policy(value) ?? result.FinalPolicy;
            return null;
        }

        var rawPolicy = parts.Length > 2 ? parts[2] : "";
        var isReject = rawPolicy.Equals("REJECT", StringComparison.OrdinalIgnoreCase) ||
                       rawPolicy.Equals("REJECT-DROP", StringComparison.OrdinalIgnoreCase);
        var policy = isReject ? "block" : Policy(rawPolicy);
        if (policy is null)
        {
            result.Warnings.Add($"规则未转换：{rule}");
            return null;
        }

        JsonObject Rule(string field, string val)
        {
            if (isReject)
            {
                return new JsonObject
                {
                    [field] = new JsonArray(val),
                    ["action"] = "reject"
                };
            }
            return new JsonObject
            {
                [field] = new JsonArray(val),
                ["action"] = "route",
                ["outbound"] = policy
            };
        }

        JsonObject PortRule(string field, int port)
        {
            if (isReject)
            {
                return new JsonObject
                {
                    [field] = new JsonArray(port),
                    ["action"] = "reject"
                };
            }
            return new JsonObject
            {
                [field] = new JsonArray(port),
                ["action"] = "route",
                ["outbound"] = policy
            };
        }

        switch (type)
        {
            case "DOMAIN": return Rule("domain", value);
            case "DOMAIN-SUFFIX": return Rule("domain_suffix", value.TrimStart('.'));
            case "DOMAIN-KEYWORD": return Rule("domain_keyword", value);
            case "DOMAIN-REGEX": return Rule("domain_regex", value);
            case "IP-CIDR":
            case "IP-CIDR6":
            case "IP-ASN":
                return type == "IP-ASN" ? null : Rule("ip_cidr", value);
            case "SRC-IP-CIDR": return Rule("source_ip_cidr", value);
            case "PROCESS-NAME": return Rule("process_name", value);
            case "PROCESS-PATH": return Rule("process_path", value);
            case "DST-PORT":
            {
                if (!int.TryParse(value, out var port)) return null;
                return PortRule("port", port);
            }
            case "SRC-PORT":
            {
                if (!int.TryParse(value, out var port)) return null;
                return PortRule("source_port", port);
            }
            case "GEOIP":
            case "GEOSITE":
            case "RULE-SET":
            case "SCRIPT":
                result.Warnings.Add($"规则集类规则需手动迁移：{rule}");
                return null;
            default:
                result.Warnings.Add($"未识别的规则：{rule}");
                return null;
        }
    }

    private static string? ResolvePolicy(string name, Dictionary<string, string> nameToTag)
    {
        if (name.Equals("DIRECT", StringComparison.OrdinalIgnoreCase)) return "direct";
        if (name.Equals("REJECT", StringComparison.OrdinalIgnoreCase)) return "block";
        return nameToTag.TryGetValue(name, out var tag) ? tag : null;
    }

    private static string UniqueTag(string desired, HashSet<string> used)
    {
        desired = desired.Trim();
        if (desired.Length == 0) desired = "node";
        if (!used.Contains(desired))
        {
            used.Add(desired);
            return desired;
        }
        var i = 2;
        while (used.Contains($"{desired}-{i}")) i++;
        used.Add($"{desired}-{i}");
        return $"{desired}-{i}";
    }

    /// <summary>把转换结果装配成完整的 sing-box 配置。</summary>
    public static JsonObject BuildProfile(ClashConversionResult result, string name, int mixedPort, int clashPort, string clashSecret = "", string mixedListen = "127.0.0.1")
    {
        var config = ConfigFactory.CreateDefault(mixedPort, clashPort, clashSecret, mixedListen);
        var outbounds = new JsonArray();

        // 顶层 selector：优先复用订阅里的 PROXY 组
        var topGroup = result.Groups.FirstOrDefault(g =>
            g.Name.Equals("PROXY", StringComparison.OrdinalIgnoreCase) ||
            g.Name.Equals("Proxy", StringComparison.OrdinalIgnoreCase));
        var allNodeTags = result.Nodes.Select(n => n.Tag).ToList();
        var allGroupTags = result.Groups.Select(g => g.Name).ToList();

        var top = topGroup ?? new ClashGroup
        {
            Name = "proxy",
            Type = "select",
            Members = allGroupTags.Count > 0 ? allGroupTags.Concat(allNodeTags).ToList() : allNodeTags
        };

        var topTag = top.Name;
        if (top.Members.Count == 0) top.Members.Add("direct");

        outbounds.Add(new JsonObject
        {
            ["type"] = "selector",
            ["tag"] = topTag,
            ["outbounds"] = ToNodeArray(top.Members),
            ["default"] = top.Members[0]
        });

        foreach (var group in result.Groups)
        {
            if (ReferenceEquals(group, top) || group.Name == topTag) continue;
            JsonObject o;
            if (group.Type is "url-test" or "fallback")
            {
                o = new JsonObject
                {
                    ["type"] = "urltest",
                    ["tag"] = group.Name,
                    ["outbounds"] = ToNodeArray(group.Members),
                    ["url"] = group.Url ?? "https://www.gstatic.com/generate_204",
                    ["interval"] = $"{Math.Max(60, group.Interval)}s",
                    ["tolerance"] = 50
                };
            }
            else
            {
                o = new JsonObject
                {
                    ["type"] = "selector",
                    ["tag"] = group.Name,
                    ["outbounds"] = ToNodeArray(group.Members),
                    ["default"] = group.Members[0]
                };
            }
            outbounds.Add(o);
        }

        foreach (var n in result.Nodes) outbounds.Add(n.Outbound.DeepClone());
        outbounds.Add(new JsonObject { ["type"] = "direct", ["tag"] = "direct" });
        outbounds.Add(new JsonObject { ["type"] = "block", ["tag"] = "block" });
        config["outbounds"] = outbounds;

        var route = ConfigFactory.Route(config);
        var rules = new JsonArray
        {
            new JsonObject { ["action"] = "sniff" },
            new JsonObject { ["protocol"] = new JsonArray { "dns" }, ["action"] = "hijack-dns" },
            new JsonObject { ["ip_is_private"] = true, ["action"] = "route", ["outbound"] = "direct" }
        };
        foreach (var r in result.Rules) rules.Add(r.DeepClone());
        route["rules"] = rules;
        route["final"] = result.FinalPolicy ?? topTag;

        if (config["dns"] is JsonObject dns && dns["servers"] is JsonArray dnsServers)
        {
            foreach (var srv in dnsServers.OfType<JsonObject>())
            {
                if (string.Equals((string?)srv["detour"], "proxy", StringComparison.OrdinalIgnoreCase))
                    srv["detour"] = topTag;
            }
        }

        return config;
    }

    private static JsonArray ToNodeArray(IEnumerable<string> tags)
    {
        var arr = new JsonArray();
        foreach (var t in tags) arr.Add(t);
        return arr;
    }

    // ---------------------------------------------------------------- YAML helpers

    private static Dictionary<string, object?>? AsMap(object? value)
    {
        if (value is Dictionary<object, object> d)
        {
            var map = new Dictionary<string, object?>(d.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in d)
                map[kv.Key?.ToString() ?? ""] = kv.Value;
            return map;
        }
        if (value is IDictionary<string, object> sd)
        {
            var map = new Dictionary<string, object?>(sd.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in sd)
                map[kv.Key] = kv.Value;
            return map;
        }
        return null;
    }

    private static List<object?> AsList(object? value)
    {
        if (value is List<object> list) return list.Cast<object?>().ToList();
        if (value is IEnumerable<object> en) return en.Cast<object?>().ToList();
        return new List<object?>();
    }

    private static string? S(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "true" : "false",
        _ => value.ToString()
    };

    private static bool B(object? value) => value switch
    {
        bool b => b,
        string s => s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1",
        int i => i != 0,
        long l => l != 0,
        _ => false
    };

    private static int I(object? value, int fallback)
    {
        if (value is int i) return i;
        if (value is long l) return (int)l;
        if (int.TryParse(S(value), out var parsed)) return parsed;
        return fallback;
    }

    private static int ParseMbps(object? value)
    {
        var direct = I(value, -1);
        if (direct >= 0) return direct;
        var text = S(value)?.Trim();
        if (string.IsNullOrEmpty(text)) return 0;
        var end = 0;
        while (end < text.Length && char.IsDigit(text[end])) end++;
        return end > 0 && int.TryParse(text[..end], out var parsed) ? parsed : 0;
    }
}
