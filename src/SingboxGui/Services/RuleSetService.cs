using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SingboxGui.Services;

public sealed class RuleSetEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>remote | local</summary>
    public string Kind { get; set; } = "remote";
    /// <summary>source | binary</summary>
    public string Format { get; set; } = "binary";
    public string Url { get; set; } = "";
    public string Path { get; set; } = "";
    public DateTime? UpdatedAt { get; set; }
    public int RuleCount { get; set; }
    public string? Description { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string FullPath => string.IsNullOrWhiteSpace(Path) ? "" : System.IO.Path.Combine(AppPaths.RulesDir, Path);
}

/// <summary>全局规则集库：远程 srs、本地 source，并支持编译与挂载到配置。</summary>
public sealed class RuleSetService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly List<RuleSetEntry> _items = new();
    private readonly object _gate = new();

    public event Action? Changed;

    public RuleSetService()
    {
        Load();
    }

    public IReadOnlyList<RuleSetEntry> Items
    {
        get { lock (_gate) return _items.ToArray(); }
    }

    private void Load()
    {
        AppPaths.EnsureCreated();
        try
        {
            if (File.Exists(AppPaths.RuleLibraryFile))
            {
                var list = JsonSerializer.Deserialize<List<RuleSetEntry>>(File.ReadAllText(AppPaths.RuleLibraryFile), JsonOptions);
                if (list is not null) _items.AddRange(list);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"读取规则集库失败：{ex.Message}");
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
            var tmp = AppPaths.RuleLibraryFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.RuleLibraryFile, true);
        }
        catch (Exception ex)
        {
            Log.Warn($"保存规则集库失败：{ex.Message}");
        }
    }

    public RuleSetEntry? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(r => r.Id == id);
    }

    public RuleSetEntry AddRemote(string name, string url, string format = "binary", string? description = null)
    {
        if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("规则集地址不能为空。");
        RuleSetEntry entry;
        lock (_gate)
        {
            entry = new RuleSetEntry
            {
                Id = UniqueIdLocked(string.IsNullOrWhiteSpace(name) ? "ruleset" : name),
                Name = string.IsNullOrWhiteSpace(name) ? "远程规则集" : name.Trim(),
                Kind = "remote",
                Format = format,
                Url = url.Trim(),
                Description = description
            };
            _items.Add(entry);
        }
        Save();
        Changed?.Invoke();
        return entry;
    }

    public RuleSetEntry AddLocal(string name, string? initialText = null)
    {
        RuleSetEntry entry;
        lock (_gate)
        {
            entry = new RuleSetEntry
            {
                Id = UniqueIdLocked(string.IsNullOrWhiteSpace(name) ? "ruleset" : name),
                Name = string.IsNullOrWhiteSpace(name) ? "本地规则集" : name.Trim(),
                Kind = "local",
                Format = "source",
                Path = ""
            };
            entry.Path = entry.Id + ".json";
            _items.Add(entry);
        }
        Directory.CreateDirectory(AppPaths.RulesDir);
        if (initialText is not null)
        {
            SaveLocalText(entry.Id, initialText);
            return entry;
        }
        var emptyDoc = new JsonObject { ["version"] = 3, ["rules"] = new JsonArray() };
        File.WriteAllText(entry.FullPath, emptyDoc.ToJsonString(ProfileService.ConfigJsonOptions), new UTF8Encoding(false));
        Save();
        Changed?.Invoke();
        return entry;
    }

    private string UniqueIdLocked(string baseName)
    {
        var id = AppPaths.SafeFileName(baseName);
        var unique = id;
        var i = 2;
        while (_items.Any(r => r.Id.Equals(unique, StringComparison.OrdinalIgnoreCase))) unique = $"{id}-{i++}";
        return unique;
    }

    public void Remove(string id)
    {
        var entry = Get(id);
        if (entry is null) return;
        try
        {
            if (!string.IsNullOrWhiteSpace(entry.FullPath))
            {
                if (File.Exists(entry.FullPath)) File.Delete(entry.FullPath);
                var compiled = System.IO.Path.ChangeExtension(entry.FullPath, ".srs");
                if (File.Exists(compiled)) File.Delete(compiled);
                var source = System.IO.Path.ChangeExtension(entry.FullPath, ".json");
                if (File.Exists(source)) File.Delete(source);
            }
        }
        catch { }
        lock (_gate) _items.Remove(entry);
        Save();
        Changed?.Invoke();
    }

    public void Rename(string id, string name)
    {
        lock (_gate)
        {
            var entry = _items.FirstOrDefault(r => r.Id == id);
            if (entry is null) return;
            entry.Name = name.Trim();
        }
        Save();
        Changed?.Invoke();
    }

    public string ReadLocalText(string id)
    {
        var entry = Get(id) ?? throw new InvalidOperationException("规则集不存在。");
        if (entry.Kind != "local" || !File.Exists(entry.FullPath)) return "";
        var text = File.ReadAllText(entry.FullPath);
        var trimmed = text.TrimStart();
        if (!trimmed.StartsWith('{')) return text;

        try
        {
            if (JsonNode.Parse(trimmed) is JsonObject doc && doc["rules"] is JsonArray rules)
            {
                var lines = new List<string>();
                foreach (var rule in rules.OfType<JsonObject>())
                {
                    AppendRuleLines(lines, rule, "domain", "domain:");
                    AppendRuleLines(lines, rule, "domain_suffix", "suffix:");
                    AppendRuleLines(lines, rule, "domain_keyword", "keyword:");
                    AppendRuleLines(lines, rule, "domain_regex", "regexp:");
                    AppendRuleLines(lines, rule, "ip_cidr", "");
                }
                if (lines.Count == 0)
                    return "# 每行一条：domain: / suffix: / keyword: / regexp: / CIDR\n";
                return string.Join('\n', lines);
            }
        }
        catch { }
        return text;
    }

    private static void AppendRuleLines(List<string> lines, JsonObject rule, string field, string prefix)
    {
        if (rule[field] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                var s = item?.ToString();
                if (!string.IsNullOrWhiteSpace(s)) lines.Add(prefix + s);
            }
        }
        else if (rule[field] is JsonValue val)
        {
            var s = val.ToString();
            if (!string.IsNullOrWhiteSpace(s)) lines.Add(prefix + s);
        }
    }

    /// <summary>把用户友好的文本规则保存为 sing-box source 规则集 JSON。</summary>
    public (int count, List<string> warnings) SaveLocalText(string id, string text)
    {
        var entry = Get(id) ?? throw new InvalidOperationException("规则集不存在。");
        if (entry.Kind != "local") throw new InvalidOperationException("只能编辑本地规则集。");

        var domains = new List<string>();
        var suffixes = new List<string>();
        var keywords = new List<string>();
        var regexes = new List<string>();
        var cidrs = new List<string>();
        var warnings = new List<string>();

        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.StartsWith('#') || raw.StartsWith("//")) continue;
            var line = raw.Replace(" ", "");
            if (line.Contains("://")) { warnings.Add($"忽略：{raw}"); continue; }

            if (line.StartsWith("domain:", StringComparison.OrdinalIgnoreCase)) domains.Add(line[7..]);
            else if (line.StartsWith("suffix:", StringComparison.OrdinalIgnoreCase)) suffixes.Add(line[7..].TrimStart('.'));
            else if (line.StartsWith("full:", StringComparison.OrdinalIgnoreCase)) domains.Add(line[5..]);
            else if (line.StartsWith("keyword:", StringComparison.OrdinalIgnoreCase)) keywords.Add(line[8..]);
            else if (line.StartsWith("regexp:", StringComparison.OrdinalIgnoreCase)) regexes.Add(line[7..]);
            else if (line.StartsWith("regex:", StringComparison.OrdinalIgnoreCase)) regexes.Add(line[6..]);
            else if (line.Contains('/') && System.Net.IPAddress.TryParse(line.Split('/')[0], out _)) cidrs.Add(line);
            else if (System.Net.IPAddress.TryParse(line, out _)) cidrs.Add(line.Contains(':') ? line + "/128" : line + "/32");
            else if (line.Contains('.')) suffixes.Add(line);
            else warnings.Add($"无法识别：{raw}");
        }

        var rules = new JsonArray();
        void AddRule(string field, List<string> values)
        {
            if (values.Count == 0) return;
            rules.Add(new JsonObject { [field] = new JsonArray(values.Distinct().Select(v => (JsonNode?)v).ToArray()) });
        }
        AddRule("domain", domains);
        AddRule("domain_suffix", suffixes);
        AddRule("domain_keyword", keywords);
        AddRule("domain_regex", regexes);
        AddRule("ip_cidr", cidrs);

        var doc = new JsonObject { ["version"] = 3, ["rules"] = rules };
        File.WriteAllText(entry.FullPath, doc.ToJsonString(ProfileService.ConfigJsonOptions), new UTF8Encoding(false));
        entry.Format = "source";
        entry.RuleCount = domains.Count + suffixes.Count + keywords.Count + regexes.Count + cidrs.Count;
        entry.UpdatedAt = DateTime.Now;
        Save();
        Changed?.Invoke();
        return (entry.RuleCount, warnings);
    }

    /// <summary>把 source 规则集编译成 .srs（需要 sing-box 内核）。</summary>
    public async Task<(bool ok, string message)> CompileAsync(string id, CoreService core)
    {
        var entry = Get(id) ?? throw new InvalidOperationException("规则集不存在。");
        if (entry.Kind != "local" || !File.Exists(entry.FullPath)) return (false, "只能编译本地规则集。");
        var corePath = core.ResolveCorePath();
        if (corePath is null) return (false, "未找到 sing-box 内核。");

        try
        {
            var psi = new ProcessStartInfo(corePath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("rule-set");
            psi.ArgumentList.Add("compile");
            psi.ArgumentList.Add(entry.FullPath);
            using var p = Process.Start(psi);
            if (p is null) return (false, "无法启动内核。");
            var stdoutTask = p.StandardOutput.ReadToEndAsync();
            var stderrTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return (false, "编译超时。");
            }
            var output = (await stdoutTask + "\n" + await stderrTask).Trim();
            if (p.ExitCode != 0) return (false, string.IsNullOrWhiteSpace(output) ? "编译失败。" : output);

            var srs = System.IO.Path.ChangeExtension(entry.FullPath, ".srs");
            if (!File.Exists(srs)) return (false, "编译命令执行成功，但未找到 .srs 输出。");

            lock (_gate)
            {
                entry.Path = System.IO.Path.GetFileName(srs);
                entry.Format = "binary";
                entry.UpdatedAt = DateTime.Now;
            }
            Save();
            Changed?.Invoke();
            return (true, $"已编译：{System.IO.Path.GetFileName(srs)}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool ok, string message)> DownloadAsync(string id, CancellationToken ct = default)
    {
        var entry = Get(id) ?? throw new InvalidOperationException("规则集不存在。");
        if (string.IsNullOrWhiteSpace(entry.Url)) return (false, "该规则集没有远程地址。");
        try
        {
            using var http = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) })
            {
                Timeout = TimeSpan.FromSeconds(60)
            };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "SingboxDesk/1.0");
            var bytes = await http.GetByteArrayAsync(entry.Url, ct);
            var ext = entry.Format == "binary" ? ".srs" : ".json";
            var fileName = entry.Id + ext;
            var path = System.IO.Path.Combine(AppPaths.RulesDir, fileName);
            await File.WriteAllBytesAsync(path, bytes, ct);

            entry.Kind = "local";
            entry.Path = fileName;
            entry.UpdatedAt = DateTime.Now;
            if (entry.Format == "source")
            {
                entry.RuleCount = CountSourceRules(path);
            }
            Save();
            Changed?.Invoke();
            return (true, $"已下载 {bytes.Length / 1024d:F1} KB 到 rules/{fileName}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static int CountSourceRules(string path)
    {
        try
        {
            var doc = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            if (doc?["rules"] is not JsonArray rules) return 0;
            var count = 0;
            foreach (var r in rules.OfType<JsonObject>())
            {
                foreach (var (_, value) in r)
                {
                    if (value is JsonArray arr) count += arr.Count;
                    else count++;
                }
            }
            return count;
        }
        catch
        {
            return 0;
        }
    }

    public JsonObject BuildRuleSetObject(RuleSetEntry entry, string tag)
    {
        if (entry.Kind == "remote")
        {
            return new JsonObject
            {
                ["type"] = "remote",
                ["tag"] = tag,
                ["format"] = entry.Format,
                ["url"] = entry.Url,
                ["update_interval"] = "1d"
            };
        }
        var path = entry.FullPath;
        return new JsonObject
        {
            ["type"] = "local",
            ["tag"] = tag,
            ["format"] = entry.Format,
            ["path"] = path
        };
    }

    /// <summary>把规则集加入某个配置的 route.rule_set，返回实际使用的 tag。</summary>
    public string ApplyToProfile(string id, ProfileService profiles, string profileId, string? requestedTag = null)
    {
        var entry = Get(id) ?? throw new InvalidOperationException("规则集不存在。");
        var config = profiles.ReadConfig(profileId);
        var route = ConfigFactory.Route(config);
        var array = route["rule_set"] as JsonArray ?? new JsonArray();
        if (route["rule_set"] is null) route["rule_set"] = array;

        var desired = requestedTag ?? entry.Name;
        var existing = array.OfType<JsonObject>().Select(o => (string?)o["tag"]).Where(t => t is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tag = desired;
        var i = 2;
        while (existing.Contains(tag)) tag = $"{desired}-{i++}";

        array.Add(BuildRuleSetObject(entry, tag));
        profiles.WriteConfig(profileId, config);
        return tag;
    }
}
