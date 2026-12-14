using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SingboxGui.Models;

namespace SingboxGui.Services;

public sealed class SubscriptionInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string UserAgent { get; set; } = "";
    public string Format { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTime? LastUpdated { get; set; }
    public int NodeCount { get; set; }
    public string? LastError { get; set; }
    public List<string> Warnings { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public string ProfilePath => Path.Combine(AppPaths.SubscriptionsDir, Id + ".profile.json");
    [System.Text.Json.Serialization.JsonIgnore]
    public string CachePath => Path.Combine(AppPaths.SubscriptionsDir, Id + ".cache.txt");
}

/// <summary>订阅的增删改查、下载、格式识别与转换为 sing-box 配置。</summary>
public sealed class SubscriptionService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SettingsService _settings;
    private readonly List<SubscriptionInfo> _items = new();
    private readonly object _gate = new();

    public event Action? Changed;

    public SubscriptionService(SettingsService settings)
    {
        _settings = settings;
        Load();
    }

    public IReadOnlyList<SubscriptionInfo> Items
    {
        get { lock (_gate) return _items.ToArray(); }
    }

    private void Load()
    {
        AppPaths.EnsureCreated();
        try
        {
            if (File.Exists(AppPaths.SubscriptionsFile))
            {
                var list = JsonSerializer.Deserialize<List<SubscriptionInfo>>(File.ReadAllText(AppPaths.SubscriptionsFile), JsonOptions);
                if (list is not null) _items.AddRange(list);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"读取订阅索引失败：{ex.Message}");
        }
    }

    private void Save()
    {
        try
        {
            AppPaths.EnsureCreated();
            string json;
            lock (_gate)
            {
                json = JsonSerializer.Serialize(_items, JsonOptions);
            }
            var tmp = AppPaths.SubscriptionsFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.SubscriptionsFile, true);
        }
        catch (Exception ex)
        {
            Log.Warn($"保存订阅索引失败：{ex.Message}");
        }
    }

    public SubscriptionInfo? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(s => s.Id == id);
    }

    public SubscriptionInfo Add(string name, string url, string userAgent = "")
    {
        if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("订阅地址不能为空。");
        var id = AppPaths.SafeFileName(string.IsNullOrWhiteSpace(name) ? "sub-" + DateTime.Now.ToString("MMddHHmm") : name);
        SubscriptionInfo info;
        lock (_gate)
        {
            var unique = id;
            var i = 2;
            while (_items.Any(s => s.Id.Equals(unique, StringComparison.OrdinalIgnoreCase))) unique = $"{id}-{i++}";

            info = new SubscriptionInfo
            {
                Id = unique,
                Name = string.IsNullOrWhiteSpace(name) ? unique : name.Trim(),
                Url = url.Trim(),
                UserAgent = userAgent.Trim()
            };
            _items.Add(info);
        }
        Save();
        Changed?.Invoke();
        return info;
    }

    public void Remove(string id)
    {
        var item = Get(id);
        if (item is null) return;
        try { File.Delete(item.ProfilePath); } catch { }
        try { File.Delete(item.CachePath); } catch { }
        lock (_gate) _items.Remove(item);
        Save();
        Changed?.Invoke();
    }

    public void Rename(string id, string name)
    {
        var item = Get(id);
        if (item is null) return;
        item.Name = name.Trim();
        Save();
        Changed?.Invoke();
    }

    public async Task<(bool ok, string message)> UpdateAsync(string id, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var item = Get(id) ?? throw new InvalidOperationException("订阅不存在。");
        progress?.Report("正在下载订阅…");
        try
        {
            var text = await DownloadAsync(item, ct);
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("订阅内容为空。");

            try { File.WriteAllText(item.CachePath, text, new UTF8Encoding(false)); } catch { }

            progress?.Report("正在解析…");
            var (profile, nodeCount, format, warnings) = ConvertContent(text, item.Name, _settings.Current);

            var tmp = item.ProfilePath + ".tmp";
            File.WriteAllText(tmp, profile.ToJsonString(ProfileService.ConfigJsonOptions));
            File.Move(tmp, item.ProfilePath, true);

            item.NodeCount = nodeCount;
            item.Format = format;
            item.Warnings = warnings;
            item.LastError = null;
            item.LastUpdated = DateTime.Now;
            Save();
            Changed?.Invoke();
            Log.Info($"订阅更新成功：{item.Name}（{nodeCount} 个节点）");
            return (true, $"已更新，共 {nodeCount} 个节点。");
        }
        catch (Exception ex)
        {
            item.LastError = ex.Message;
            Save();
            Changed?.Invoke();
            Log.Warn($"订阅更新失败：{item.Name} → {ex.Message}");
            return (false, ex.Message);
        }
    }

    public async Task UpdateAllAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        foreach (var item in Items.Where(i => i.Enabled))
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"正在更新：{item.Name}");
            await UpdateAsync(item.Id, null, ct);
        }
    }

    private async Task<string> DownloadAsync(SubscriptionInfo item, CancellationToken ct)
    {
        if (item.Url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return await File.ReadAllTextAsync(new Uri(item.Url).LocalPath, ct);
        if (File.Exists(item.Url))
            return await File.ReadAllTextAsync(item.Url, ct);

        using var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(15),
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        var ua = string.IsNullOrWhiteSpace(item.UserAgent) ? "clash-verge/v2.0.0" : item.UserAgent;
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ua);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");

        using var resp = await http.GetAsync(item.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > 32 * 1024 * 1024) throw new InvalidDataException("订阅内容超过 32MB，已中止。");
        }
        var bytes = ms.ToArray();
        return DecodeText(bytes);
    }

    private static string DecodeText(byte[] bytes)
    {
        // UTF-8 BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var text = Encoding.UTF8.GetString(bytes);
        // 明显的乱码时尝试 GB18030（部分国内订阅源）
        if (text.Contains('\uFFFD'))
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                text = Encoding.GetEncoding("GB18030").GetString(bytes);
            }
            catch { }
        }
        return text;
    }

    public static (JsonObject profile, int nodeCount, string format, List<string> warnings) ConvertContent(string text, string name, AppSettings settings)
    {
        var trimmed = text.Trim();
        var warnings = new List<string>();

        // base64 包裹的链接列表
        if (!trimmed.StartsWith('{') && !ClashConverter.LooksLikeClash(trimmed) && !trimmed.Contains("://") && trimmed.Length > 40)
        {
            var decoded = LinkParser.TryBase64(trimmed);
            if (decoded is not null && (decoded.Contains("://") || ClashConverter.LooksLikeClash(decoded)))
                trimmed = decoded.Trim();
        }

        if (trimmed.StartsWith('{'))
        {
            var root = JsonNode.Parse(trimmed) as JsonObject ?? throw new FormatException("订阅 JSON 无效。");
            if (root["outbounds"] is JsonArray)
            {
                var config = BuildFromSingBoxJson(root, settings, warnings);
                var count = CountNodes(config);
                return (config, count, "sing-box", warnings);
            }
            throw new FormatException("JSON 订阅缺少 outbounds 字段。");
        }

        var mixedListen = settings.AllowLan ? "0.0.0.0" : "127.0.0.1";

        if (ClashConverter.LooksLikeClash(trimmed))
        {
            var result = ClashConverter.Convert(trimmed);
            warnings.AddRange(result.Warnings);
            var config = ClashConverter.BuildProfile(result, name, settings.MixedPort, settings.ClashPort, settings.ClashSecret, mixedListen);
            return (config, result.Nodes.Count, "clash", warnings);
        }

        var nodes = LinkParser.ParseMany(trimmed, out var errors);
        warnings.AddRange(errors);
        if (nodes.Count == 0) throw new FormatException("未能从订阅中解析出任何节点。");

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "direct", "block", "proxy", "auto" };
        var clashResult = new ClashConversionResult();
        foreach (var node in nodes)
        {
            var tag = node.Tag;
            if (used.Contains(tag))
            {
                var i = 2;
                while (used.Contains($"{tag}-{i}")) i++;
                tag = $"{tag}-{i}";
            }
            used.Add(tag);
            var ob = (JsonObject)node.Outbound.DeepClone();
            ob["tag"] = tag;
            clashResult.Nodes.Add(new ProxyNode { Type = node.Type, Tag = tag, Server = node.Server, Port = node.Port, Outbound = ob });
        }

        var profile = ClashConverter.BuildProfile(clashResult, name, settings.MixedPort, settings.ClashPort, settings.ClashSecret, mixedListen);
        return (profile, clashResult.Nodes.Count, "links", warnings);
    }

    private static JsonObject BuildFromSingBoxJson(JsonObject root, AppSettings settings, List<string> warnings)
    {
        var config = (JsonObject)root.DeepClone();

        if (config["inbounds"] is not JsonArray { Count: > 0 })
            config["inbounds"] = new JsonArray { ConfigFactory.MixedInbound(settings.MixedPort, settings.AllowLan ? "0.0.0.0" : "127.0.0.1") };

        var outbounds = config["outbounds"] as JsonArray ?? new JsonArray();
        if (config["outbounds"] is null) config["outbounds"] = outbounds;

        var tags = outbounds.OfType<JsonObject>().Select(o => (string?)o["tag"]).Where(t => t is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (tags.Add("direct")) outbounds.Add(new JsonObject { ["type"] = "direct", ["tag"] = "direct" });
        if (tags.Add("block")) outbounds.Add(new JsonObject { ["type"] = "block", ["tag"] = "block" });

        var hasSelector = outbounds.OfType<JsonObject>().Any(o => (string?)o["type"] == "selector");
        var route = ConfigFactory.Route(config);
        if (!hasSelector)
        {
            var nodeTags = outbounds.OfType<JsonObject>()
                .Select(o => (string?)o["tag"])
                .Where(t => !string.IsNullOrWhiteSpace(t) && t is not "direct" and not "block")
                .Select(t => t!)
                .ToList();
            if (nodeTags.Count > 0)
            {
                var selector = new JsonObject
                {
                    ["type"] = "selector",
                    ["tag"] = "proxy",
                    ["outbounds"] = new JsonArray(nodeTags.Select(t => (JsonNode?)t).ToArray()),
                    ["default"] = nodeTags[0]
                };
                outbounds.Insert(0, selector);
                if ((string?)route["final"] is null) route["final"] = "proxy";
            }
        }

        if (route["rules"] is not JsonArray)
        {
            route["rules"] = new JsonArray
            {
                new JsonObject { ["action"] = "sniff" },
                new JsonObject { ["protocol"] = new JsonArray { "dns" }, ["action"] = "hijack-dns" }
            };
        }

        if (config["experimental"] is not JsonObject)
        {
            config["experimental"] = new JsonObject
            {
                ["clash_api"] = new JsonObject { ["external_controller"] = $"{settings.ClashHost}:{settings.ClashPort}" }
            };
        }
        else if (config["experimental"] is JsonObject exp && exp["clash_api"] is null)
        {
            exp["clash_api"] = new JsonObject { ["external_controller"] = $"{settings.ClashHost}:{settings.ClashPort}" };
        }

        return config;
    }

    public static int CountNodes(JsonObject config)
    {
        var builtin = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "direct", "block", "dns" };
        return ConfigFactory.Outbounds(config).OfType<JsonObject>()
            .Count(o => !builtin.Contains((string?)o["type"] ?? ""));
    }

    public ProfileInfo ImportAsProfile(string id, ProfileService profiles)
    {
        var item = Get(id) ?? throw new InvalidOperationException("订阅不存在。");
        if (!File.Exists(item.ProfilePath)) throw new FileNotFoundException("请先更新订阅。", item.ProfilePath);
        var config = JsonNode.Parse(File.ReadAllText(item.ProfilePath)) as JsonObject
                     ?? throw new InvalidDataException("订阅缓存损坏。");
        return profiles.Create(item.Name, config, item.Name);
    }

    public List<ProxyNode> GetPreviewNodes(string id)
    {
        var item = Get(id);
        var list = new List<ProxyNode>();
        if (item is null || !File.Exists(item.ProfilePath)) return list;
        try
        {
            var config = JsonNode.Parse(File.ReadAllText(item.ProfilePath)) as JsonObject;
            if (config is null) return list;
            var builtin = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "direct", "block", "dns", "selector", "urltest" };
            foreach (var ob in ConfigFactory.Outbounds(config).OfType<JsonObject>())
            {
                var type = (string?)ob["type"] ?? "";
                if (builtin.Contains(type)) continue;
                list.Add(new ProxyNode
                {
                    Type = type,
                    Tag = (string?)ob["tag"] ?? "",
                    Server = (string?)ob["server"] ?? "",
                    Port = int.TryParse(ob["server_port"]?.ToString(), out var p) ? p : 0,
                    Outbound = ob
                });
            }
        }
        catch { }
        return list;
    }
}
