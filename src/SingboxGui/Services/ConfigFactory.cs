using System.Text.Json.Nodes;

namespace SingboxGui.Services;

/// <summary>sing-box 配置文档的构建与便捷操作。保留所有未知字段。</summary>
public static class ConfigFactory
{
    public static JsonObject CreateDefault(int mixedPort = 2080, int clashPort = 9090, string clashSecret = "", string mixedListen = "127.0.0.1")
    {
        var root = new JsonObject
        {
            ["log"] = new JsonObject
            {
                ["level"] = "info",
                ["timestamp"] = true
            },
            ["dns"] = new JsonObject
            {
                ["servers"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "https",
                        ["tag"] = "remote",
                        ["server"] = "1.1.1.1",
                        ["server_port"] = 443,
                        ["path"] = "/dns-query",
                        ["tls"] = new JsonObject
                        {
                            ["enabled"] = true,
                            ["server_name"] = "cloudflare-dns.com"
                        },
                        ["detour"] = "proxy"
                    },
                    new JsonObject
                    {
                        ["type"] = "local",
                        ["tag"] = "local"
                    }
                },
                ["rules"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["domain_suffix"] = new JsonArray { ".cn" },
                        ["server"] = "local"
                    }
                },
                ["final"] = "remote",
                ["strategy"] = "prefer_ipv4"
            },
            ["inbounds"] = new JsonArray
            {
                MixedInbound(mixedPort, mixedListen)
            },
            ["outbounds"] = new JsonArray
            {
                Selector("proxy", new[] { "direct" }),
                Direct("direct"),
                Block("block")
            },
            ["route"] = new JsonObject
            {
                ["rules"] = new JsonArray
                {
                    new JsonObject { ["action"] = "sniff" },
                    new JsonObject { ["protocol"] = new JsonArray { "dns" }, ["action"] = "hijack-dns" },
                    new JsonObject { ["ip_is_private"] = true, ["action"] = "route", ["outbound"] = "direct" }
                },
                ["final"] = "proxy",
                ["default_domain_resolver"] = "local",
                ["auto_detect_interface"] = true
            },
            ["experimental"] = new JsonObject
            {
                ["cache_file"] = new JsonObject { ["enabled"] = true, ["path"] = "cache.db" },
                ["clash_api"] = new JsonObject
                {
                    ["external_controller"] = $"127.0.0.1:{clashPort}",
                    ["secret"] = clashSecret
                }
            }
        };
        return root;
    }

    public static JsonObject MixedInbound(int port, string listen = "127.0.0.1", bool setSystemProxy = false)
        => new()
        {
            ["type"] = "mixed",
            ["tag"] = "mixed-in",
            ["listen"] = listen,
            ["listen_port"] = port,
            ["set_system_proxy"] = setSystemProxy
        };

    public static JsonObject TunInbound(bool autoRoute = true, bool strictRoute = true, string stack = "system")
        => new()
        {
            ["type"] = "tun",
            ["tag"] = "tun-in",
            ["address"] = new JsonArray { "172.19.0.1/30", "fdfe:dcba:9876::1/126" },
            ["mtu"] = 9000,
            ["auto_route"] = autoRoute,
            ["strict_route"] = strictRoute,
            ["stack"] = stack
        };

    public static JsonObject Direct(string tag = "direct") => new() { ["type"] = "direct", ["tag"] = tag };

    public static JsonObject Block(string tag = "block") => new() { ["type"] = "block", ["tag"] = tag };

    public static JsonObject Selector(string tag, IEnumerable<string> outboundTags, string? defaultTag = null)
    {
        var arr = new JsonArray();
        foreach (var t in outboundTags) arr.Add(t);
        var o = new JsonObject
        {
            ["type"] = "selector",
            ["tag"] = tag,
            ["outbounds"] = arr
        };
        if (!string.IsNullOrWhiteSpace(defaultTag)) o["default"] = defaultTag;
        return o;
    }

    public static JsonObject UrlTest(string tag, IEnumerable<string> outboundTags, string url = "https://www.gstatic.com/generate_204", string interval = "5m")
    {
        var arr = new JsonArray();
        foreach (var t in outboundTags) arr.Add(t);
        return new JsonObject
        {
            ["type"] = "urltest",
            ["tag"] = tag,
            ["outbounds"] = arr,
            ["url"] = url,
            ["interval"] = interval,
            ["tolerance"] = 50
        };
    }

    public static JsonArray Outbounds(JsonObject config)
        => config["outbounds"] as JsonArray ?? new JsonArray();

    public static JsonArray Inbounds(JsonObject config)
        => config["inbounds"] as JsonArray ?? new JsonArray();

    public static JsonObject Route(JsonObject config)
    {
        if (config["route"] is JsonObject route) return route;
        route = new JsonObject { ["rules"] = new JsonArray() };
        config["route"] = route;
        return route;
    }

    public static JsonObject Experimental(JsonObject config)
    {
        if (config["experimental"] is JsonObject exp) return exp;
        exp = new JsonObject();
        config["experimental"] = exp;
        return exp;
    }

    private static readonly HashSet<string> NonProxyTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "direct", "block", "dns", "selector", "urltest"
    };

    public static bool IsProxyOutbound(JsonObject outbound)
    {
        var type = (string?)outbound["type"] ?? "";
        return !string.IsNullOrWhiteSpace(type) && !NonProxyTypes.Contains(type);
    }

    public static bool HasDetourChain(JsonObject config)
        => Outbounds(config).OfType<JsonObject>().Any(o => !string.IsNullOrWhiteSpace((string?)o["detour"]));

    public static JsonObject? FindOutbound(JsonObject config, string tag)
        => Outbounds(config).OfType<JsonObject>().FirstOrDefault(o => string.Equals((string?)o["tag"], tag, StringComparison.OrdinalIgnoreCase));

    public static string UniqueTag(JsonObject config, string desired)
    {
        var existing = Outbounds(config).OfType<JsonObject>()
            .Select(o => (string?)o["tag"])
            .Where(t => t is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        existing.Add("direct");
        existing.Add("block");
        existing.Add("proxy");
        existing.Add("auto");
        if (!string.IsNullOrWhiteSpace(desired) && !existing.Contains(desired)) return desired;
        var baseName = string.IsNullOrWhiteSpace(desired) ? "node" : desired;
        var i = 2;
        while (existing.Contains($"{baseName}-{i}")) i++;
        return $"{baseName}-{i}";
    }

    public static void AddOutbound(JsonObject config, JsonObject outbound, bool addToSelector = true)
    {
        var arr = Outbounds(config);
        if (config["outbounds"] is null) config["outbounds"] = arr;
        arr.Add(outbound);

        if (!addToSelector) return;
        var tag = (string?)outbound["tag"];
        if (string.IsNullOrWhiteSpace(tag)) return;
        EnsureSelectorMember(config, tag);

        var route = Route(config);
        if ((string?)route["final"] is null)
            route["final"] = (string?)FindDefaultSelector(config)?["tag"] ?? tag;
    }

    private static JsonObject? FindDefaultSelector(JsonObject config)
    {
        var outbounds = Outbounds(config).OfType<JsonObject>().ToList();

        // 优先跟随 route.final 实际使用的选择器，避免配置里存在多个 selector 时切换不生效
        var final = (string?)Route(config)["final"];
        if (!string.IsNullOrWhiteSpace(final))
        {
            var routed = outbounds.FirstOrDefault(o =>
                (string?)o["type"] == "selector" &&
                string.Equals((string?)o["tag"], final, StringComparison.OrdinalIgnoreCase));
            if (routed is not null) return routed;
        }

        return outbounds.FirstOrDefault(o => (string?)o["type"] == "selector" && (string?)o["tag"] == "proxy")
            ?? outbounds.FirstOrDefault(o => (string?)o["type"] == "selector");
    }

    private static void EnsureSelectorMember(JsonObject config, string tag)
    {
        var selector = FindDefaultSelector(config);
        if (selector?["outbounds"] is not JsonArray members) return;
        if (members.Any(m => string.Equals((string?)m, tag, StringComparison.OrdinalIgnoreCase))) return;

        // 让节点排在 direct 之前，成为默认选择
        var directIndex = -1;
        for (var i = 0; i < members.Count; i++)
        {
            if ((string?)members[i] == "direct") { directIndex = i; break; }
        }
        if (directIndex >= 0) members.Insert(directIndex, tag);
        else members.Add(tag);
    }

    /// <summary>把默认选择器（或 route.final）切到指定出站，让链路或节点生效。</summary>
    public static void ActivateOutbound(JsonObject config, string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        var selector = FindDefaultSelector(config);
        if (selector?["outbounds"] is JsonArray members)
        {
            EnsureSelectorMember(config, tag);
            if (members.Any(m => string.Equals((string?)m, tag, StringComparison.OrdinalIgnoreCase)))
                selector["default"] = tag;
            var selectorTag = (string?)selector["tag"];
            var route = Route(config);
            if (!string.IsNullOrWhiteSpace(selectorTag) &&
                !string.Equals((string?)route["final"], selectorTag, StringComparison.OrdinalIgnoreCase))
            {
                route["final"] = selectorTag;
            }
            return;
        }
        Route(config)["final"] = tag;
    }

    /// <summary>节点删除后清理 detour、代理组成员/默认项、路由规则与 route.final 引用。</summary>
    public static void RemoveOutboundReferences(JsonObject config, string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        var outbounds = Outbounds(config).OfType<JsonObject>().ToList();
        var hasDirect = outbounds.Any(o => string.Equals((string?)o["tag"], "direct", StringComparison.OrdinalIgnoreCase));

        foreach (var other in outbounds)
        {
            if (string.Equals((string?)other["detour"], tag, StringComparison.OrdinalIgnoreCase))
                other.Remove("detour");

            if (other["outbounds"] is JsonArray members)
            {
                for (var i = members.Count - 1; i >= 0; i--)
                {
                    if (string.Equals((string?)members[i], tag, StringComparison.OrdinalIgnoreCase))
                        members.RemoveAt(i);
                }

                if (members.Count == 0 &&
                    string.Equals((string?)other["type"], "selector", StringComparison.OrdinalIgnoreCase) &&
                    hasDirect)
                {
                    members.Add("direct");
                }

                if (string.Equals((string?)other["default"], tag, StringComparison.OrdinalIgnoreCase))
                {
                    if (members.Count > 0 && (string?)members[0] is { Length: > 0 } first)
                        other["default"] = first;
                    else
                        other.Remove("default");
                }
            }
            else if (string.Equals((string?)other["default"], tag, StringComparison.OrdinalIgnoreCase))
            {
                other.Remove("default");
            }
        }

        var route = Route(config);
        if (route["rules"] is JsonArray rules)
        {
            for (var i = rules.Count - 1; i >= 0; i--)
            {
                if (rules[i] is JsonObject rule &&
                    string.Equals((string?)rule["outbound"], tag, StringComparison.OrdinalIgnoreCase))
                {
                    rules.RemoveAt(i);
                }
            }
        }

        if (string.Equals((string?)route["final"], tag, StringComparison.OrdinalIgnoreCase))
        {
            if (hasDirect)
                route["final"] = "direct";
            else if (outbounds.Select(o => (string?)o["tag"]).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) is { } fallback)
                route["final"] = fallback;
            else
                route.Remove("final");
        }
    }

    /// <summary>节点重命名后同步更新 detour、代理组与路由引用。</summary>
    public static void RenameOutboundReferences(JsonObject config, string oldTag, string newTag)
    {
        if (string.IsNullOrWhiteSpace(oldTag) || string.IsNullOrWhiteSpace(newTag) ||
            string.Equals(oldTag, newTag, StringComparison.Ordinal))
            return;

        foreach (var other in Outbounds(config).OfType<JsonObject>())
        {
            if (string.Equals((string?)other["detour"], oldTag, StringComparison.OrdinalIgnoreCase))
                other["detour"] = newTag;
            if (other["outbounds"] is JsonArray members)
            {
                for (var i = 0; i < members.Count; i++)
                    if (string.Equals((string?)members[i], oldTag, StringComparison.OrdinalIgnoreCase))
                        members[i] = newTag;
            }
            if (string.Equals((string?)other["default"], oldTag, StringComparison.OrdinalIgnoreCase))
                other["default"] = newTag;
        }

        var route = Route(config);
        if (string.Equals((string?)route["final"], oldTag, StringComparison.OrdinalIgnoreCase))
            route["final"] = newTag;
        if (route["rules"] is JsonArray rules)
        {
            foreach (var rule in rules.OfType<JsonObject>())
                if (string.Equals((string?)rule["outbound"], oldTag, StringComparison.OrdinalIgnoreCase))
                    rule["outbound"] = newTag;
        }
    }

    /// <summary>构建一份包含多跳节点连节点链路的完整默认配置。</summary>
    public static JsonObject CreateChainedProfile(
        IReadOnlyList<JsonObject> hops,
        int mixedPort = 2080,
        int clashPort = 9090,
        string clashSecret = "",
        string mixedListen = "127.0.0.1")
    {
        if (hops.Count < 2)
            throw new ArgumentException(L.T("节点连节点至少需要 2 个节点。", "Node chaining requires at least 2 nodes."));

        var config = CreateDefault(mixedPort, clashPort, clashSecret, mixedListen);
        ApplyChainToProfile(config, hops.Select(h => (h, (string?)null)).ToList());
        return config;
    }

    /// <summary>将按顺序排列的节点链路写入配置（第 1 跳直连，后续每跳经由前一跳），并激活末跳节点。</summary>
    public static void ApplyChainToProfile(
        JsonObject config,
        IReadOnlyList<(JsonObject Outbound, string? ExistingTag)> hops)
    {
        if (hops.Count < 2)
            throw new ArgumentException(L.T("节点连节点至少需要 2 个节点。", "Node chaining requires at least 2 nodes."));

        var outbounds = Outbounds(config);
        if (config["outbounds"] is null) config["outbounds"] = outbounds;

        string? previousTag = null;
        for (var i = 0; i < hops.Count; i++)
        {
            var (source, existingTag) = hops[i];
            var ob = (JsonObject)source.DeepClone();
            var desired = ((string?)ob["tag"])?.Trim() ?? "";
            string finalTag;

            if (!string.IsNullOrWhiteSpace(existingTag))
            {
                var idx = -1;
                for (var j = 0; j < outbounds.Count; j++)
                {
                    if (outbounds[j] is JsonObject existingObj &&
                        string.Equals((string?)existingObj["tag"], existingTag, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = j;
                        break;
                    }
                }

                if (idx >= 0)
                {
                    if (string.IsNullOrWhiteSpace(desired) || desired is "direct" or "block" or "proxy" or "auto")
                        desired = existingTag!;

                    var collides = !string.Equals(desired, existingTag, StringComparison.OrdinalIgnoreCase) &&
                        outbounds.OfType<JsonObject>().Any(o => string.Equals((string?)o["tag"], desired, StringComparison.OrdinalIgnoreCase));
                    finalTag = collides ? UniqueTag(config, desired) : desired;
                    ob["tag"] = finalTag;
                    outbounds[idx] = ob;
                    if (!string.Equals(existingTag, finalTag, StringComparison.Ordinal))
                        RenameOutboundReferences(config, existingTag!, finalTag);
                    EnsureSelectorMember(config, finalTag);
                }
                else
                {
                    finalTag = UniqueTag(config, desired);
                    ob["tag"] = finalTag;
                    AddOutbound(config, ob, addToSelector: true);
                }
            }
            else
            {
                finalTag = UniqueTag(config, desired);
                ob["tag"] = finalTag;
                AddOutbound(config, ob, addToSelector: true);
            }

            SetDetour(ob, i == 0 ? null : previousTag);
            previousTag = finalTag;
        }

        if (!string.IsNullOrWhiteSpace(previousTag))
            ActivateOutbound(config, previousTag);
    }

    public static string DescribeOutbound(JsonObject outbound)
    {
        var type = (string?)outbound["type"] ?? "?";
        var server = (string?)outbound["server"];
        var port = outbound["server_port"]?.ToString();
        return string.IsNullOrWhiteSpace(server) ? type : $"{type} · {server}:{port}";
    }

    // ---------------------------------------------------------------- detour（链式代理）

    public static string? GetDetour(JsonObject outbound) => (string?)outbound["detour"];

    public static void SetDetour(JsonObject outbound, string? detourTag)
    {
        if (string.IsNullOrWhiteSpace(detourTag)) outbound.Remove("detour");
        else outbound["detour"] = detourTag.Trim();
    }

    /// <summary>按 detour 边回溯，返回从最上游到 tag 的链路；存在环时返回 null。</summary>
    public static List<string>? DetourChain(JsonObject config, string tag)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in Outbounds(config).OfType<JsonObject>())
        {
            var t = (string?)o["tag"];
            if (!string.IsNullOrWhiteSpace(t)) map[t] = (string?)o["detour"];
        }

        var chain = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = tag;
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (!seen.Add(current)) return null;
            chain.Insert(0, current);
            current = map.TryGetValue(current, out var upstream) ? upstream : null;
        }
        return chain;
    }

    /// <summary>链路可读描述，例如 hk → jp。</summary>
    public static string DescribeChain(JsonObject config, string tag)
    {
        var chain = DetourChain(config, tag);
        return chain is null ? L.T("链路存在循环", "Detour loop") : string.Join(" → ", chain);
    }

    /// <summary>校验 detour 引用，返回可直接展示的问题。</summary>
    public static List<string> ValidateDetours(JsonObject config)
    {
        var issues = new List<string>();
        var outbounds = Outbounds(config).OfType<JsonObject>().ToList();
        var byTag = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in outbounds)
        {
            var t = (string?)o["tag"];
            if (!string.IsNullOrWhiteSpace(t)) byTag[t] = o;
        }

        var cycleReported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in outbounds)
        {
            var tag = (string?)o["tag"];
            var detour = (string?)o["detour"];
            if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(detour)) continue;
            detour = detour.Trim();

            if (string.Equals(detour, tag, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(L.T($"“{tag}”的前置节点指向了自己。", $"\"{tag}\" points to itself as the upstream node."));
                continue;
            }

            if (!byTag.TryGetValue(detour, out var upstream))
            {
                issues.Add(L.T($"“{tag}”的前置节点“{detour}”不存在。", $"Upstream node \"{detour}\" of \"{tag}\" does not exist."));
                continue;
            }

            var upstreamType = (string?)upstream["type"] ?? "";
            if (upstreamType is "selector" or "urltest")
                issues.Add(L.T($"“{tag}”的前置是代理组“{detour}”，组内切换会让链路走向不确定。",
                    $"\"{tag}\" goes through group \"{detour}\"; switching members changes the chain."));

            if (DetourChain(config, tag) is null && cycleReported.Add(tag))
                issues.Add(L.T($"“{tag}”所在的链路存在循环。", $"The chain containing \"{tag}\" has a loop."));
        }
        return issues;
    }

    /// <summary>当前默认出站；若为代理组则取默认成员。</summary>
    public static string? ActiveOutboundTag(JsonObject config)
    {
        var route = config["route"] as JsonObject;
        var final = (string?)route?["final"];
        if (string.IsNullOrWhiteSpace(final)) return null;
        var target = FindOutbound(config, final);
        var type = (string?)target?["type"] ?? "";
        if (type is "selector" or "urltest")
        {
            var defaultTag = (string?)target?["default"];
            if (!string.IsNullOrWhiteSpace(defaultTag)) return defaultTag;
            var members = target?["outbounds"] as JsonArray;
            if (members is { Count: > 0 }) return (string?)members[0];
        }
        return final;
    }

    /// <summary>挑选一个相对稳定的端口，避免与已有监听冲突。</summary>
    public static int SuggestPort(JsonObject config, int preferred = 2080)
    {
        var used = Inbounds(config).OfType<JsonObject>()
            .Select(i => int.TryParse(i["listen_port"]?.ToString(), out var p) ? p : 0)
            .Where(p => p > 0)
            .ToHashSet();
        if (!used.Contains(preferred)) return preferred;
        for (var p = preferred + 1; p < preferred + 200; p++)
            if (!used.Contains(p)) return p;
        return preferred;
    }

    /// <summary>把 GUI 关心的运行时字段（Clash API、日志级别）注入配置副本，不修改用户文件。</summary>
    public static JsonObject BuildRuntimeConfig(JsonObject source, Models.AppSettings settings)
    {
        var config = (JsonObject)source.DeepClone();

        var log = config["log"] as JsonObject ?? new JsonObject();
        config["log"] = log;
        log["level"] = string.IsNullOrWhiteSpace(settings.LogLevel) ? "info" : settings.LogLevel;
        log["timestamp"] = true;

        var exp = Experimental(config);
        var clash = exp["clash_api"] as JsonObject ?? new JsonObject();
        exp["clash_api"] = clash;
        clash["external_controller"] = $"{settings.ClashHost}:{settings.ClashPort}";
        if (!string.IsNullOrWhiteSpace(settings.ClashSecret))
            clash["secret"] = settings.ClashSecret;
        else
            clash.Remove("secret");

        return config;
    }

    /// <summary>从配置中读取 Clash API 的实际监听地址与密钥。</summary>
    public static (string host, int port, string secret) ReadClashApi(JsonObject config, Models.AppSettings fallback)
    {
        var host = fallback.ClashHost;
        var port = fallback.ClashPort;
        var secret = fallback.ClashSecret;
        if (config["experimental"] is JsonObject exp && exp["clash_api"] is JsonObject clash)
        {
            var controller = (string?)clash["external_controller"];
            if (!string.IsNullOrWhiteSpace(controller))
            {
                var idx = controller.LastIndexOf(':');
                if (idx > 0)
                {
                    host = controller[..idx];
                    if (int.TryParse(controller[(idx + 1)..], out var p)) port = p;
                }
            }
            var s = (string?)clash["secret"];
            if (!string.IsNullOrEmpty(s)) secret = s;
        }
        if (host is "0.0.0.0" or "::") host = "127.0.0.1";
        return (host, port, secret);
    }
}
