using System.Text.Json.Nodes;

namespace SingboxGui.Services;

/// <summary>sing-box 配置文档的构建与便捷操作。保留所有未知字段。</summary>
public static class ConfigFactory
{
    public static JsonObject CreateDefault(int mixedPort = 2080, int clashPort = 9090, string clashSecret = "")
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
                MixedInbound(mixedPort)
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

    public static JsonObject? FindOutbound(JsonObject config, string tag)
        => Outbounds(config).OfType<JsonObject>().FirstOrDefault(o => (string?)o["tag"] == tag);

    public static string UniqueTag(JsonObject config, string desired)
    {
        var existing = Outbounds(config).OfType<JsonObject>().Select(o => (string?)o["tag"]).Where(t => t is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!existing.Contains(desired)) return desired;
        var i = 2;
        while (existing.Contains($"{desired}-{i}")) i++;
        return $"{desired}-{i}";
    }

    public static void AddOutbound(JsonObject config, JsonObject outbound, bool addToSelector = true)
    {
        var arr = Outbounds(config);
        if (config["outbounds"] is null) config["outbounds"] = arr;
        arr.Add(outbound);

        if (!addToSelector) return;
        var tag = (string?)outbound["tag"];
        if (string.IsNullOrWhiteSpace(tag)) return;
        var selector = arr.OfType<JsonObject>().FirstOrDefault(o => (string?)o["type"] == "selector" && (string?)o["tag"] == "proxy");
        if (selector?["outbounds"] is JsonArray members)
        {
            // 让节点排在 direct 之前，成为默认选择
            var directIndex = -1;
            for (var i = 0; i < members.Count; i++)
            {
                if ((string?)members[i] == "direct") { directIndex = i; break; }
            }
            if (members.All(m => (string?)m != tag))
            {
                if (directIndex >= 0) members.Insert(directIndex, tag);
                else members.Add(tag);
            }
        }

        var route = Route(config);
        if ((string?)route["final"] is null) route["final"] = "proxy";
    }

    public static string DescribeOutbound(JsonObject outbound)
    {
        var type = (string?)outbound["type"] ?? "?";
        var server = (string?)outbound["server"];
        var port = outbound["server_port"]?.ToString();
        return string.IsNullOrWhiteSpace(server) ? type : $"{type} · {server}:{port}";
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
