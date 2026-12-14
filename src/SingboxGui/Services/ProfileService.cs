using System.Text.Json;
using System.Text.Json.Nodes;
using SingboxGui.Models;

namespace SingboxGui.Services;

public sealed class ProfileInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public string? Remark { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string FilePath => Path.Combine(AppPaths.ProfilesDir, Id + ".json");
}

public sealed class ProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static readonly JsonSerializerOptions ConfigJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly List<ProfileInfo> _profiles = new();
    private readonly object _gate = new();

    public event Action? Changed;

    public IReadOnlyList<ProfileInfo> Profiles
    {
        get { lock (_gate) return _profiles.ToArray(); }
    }

    public ProfileService()
    {
        Load();
    }

    private void Load()
    {
        AppPaths.EnsureCreated();
        try
        {
            if (File.Exists(AppPaths.ProfileIndexFile))
            {
                var list = JsonSerializer.Deserialize<List<ProfileInfo>>(File.ReadAllText(AppPaths.ProfileIndexFile), JsonOptions);
                if (list is not null) _profiles.AddRange(list.Where(p => !string.IsNullOrWhiteSpace(p.Id)));
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"读取配置索引失败：{ex.Message}");
        }

        // 扫描目录，补回索引里遗漏或已删除的条目
        var onDisk = Directory.Exists(AppPaths.ProfilesDir)
            ? Directory.GetFiles(AppPaths.ProfilesDir, "*.json").Where(f => !f.EndsWith("index.json", StringComparison.OrdinalIgnoreCase)).ToList()
            : new List<string>();

        // 索引可能因历史版本重复写入，按 Id 去重
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _profiles.RemoveAll(p => !seenIds.Add(p.Id));

        foreach (var file in onDisk)
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (_profiles.All(p => !string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                DateTime created;
                try { created = File.GetCreationTime(file); } catch { created = DateTime.Now; }
                _profiles.Add(new ProfileInfo
                {
                    Id = id,
                    Name = id,
                    CreatedAt = created,
                    UpdatedAt = File.GetLastWriteTime(file)
                });
            }
        }

        foreach (var p in _profiles.ToList())
        {
            if (!File.Exists(p.FilePath)) _profiles.Remove(p);
        }

        if (_profiles.Count == 0)
        {
            try
            {
                Create("默认配置", ConfigFactory.CreateDefault());
            }
            catch (Exception ex)
            {
                Log.Error($"创建默认配置失败：{ex.Message}");
            }
        }

        SaveIndex();
    }

    private void SaveIndex()
    {
        try
        {
            AppPaths.EnsureCreated();
            string json;
            lock (_gate)
            {
                json = JsonSerializer.Serialize(_profiles, JsonOptions);
            }
            var tmp = AppPaths.ProfileIndexFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.ProfileIndexFile, true);
        }
        catch (Exception ex)
        {
            Log.Warn($"保存配置索引失败：{ex.Message}");
        }
    }

    public ProfileInfo? Get(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (_gate) return _profiles.FirstOrDefault(p => p.Id == id);
    }

    public ProfileInfo Create(string name, JsonNode config, string? idHint = null)
    {
        AppPaths.EnsureCreated();
        var baseName = AppPaths.SafeFileName(idHint ?? name);
        ProfileInfo info;
        lock (_gate)
        {
            var id = baseName;
            var i = 2;
            while (_profiles.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) || File.Exists(Path.Combine(AppPaths.ProfilesDir, id + ".json")))
            {
                id = $"{baseName}-{i}";
                i++;
            }

            info = new ProfileInfo
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(name) ? id : name.Trim(),
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            };

            File.WriteAllText(info.FilePath, config.ToJsonString(ConfigJsonOptions));
            _profiles.Add(info);
        }
        SaveIndex();
        Changed?.Invoke();
        return info;
    }

    public ProfileInfo Import(string sourceFile, string? name = null)
    {
        var text = File.ReadAllText(sourceFile);
        var node = JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("配置文件根节点不是 JSON 对象。");
        var profileName = name ?? Path.GetFileNameWithoutExtension(sourceFile);
        return Create(profileName, node);
    }

    public ProfileInfo Duplicate(string id)
    {
        var info = Get(id) ?? throw new InvalidOperationException("配置不存在。");
        var cfg = ReadConfig(id);
        return Create(info.Name + " 副本", cfg);
    }

    public void Rename(string id, string newName)
    {
        var info = Get(id) ?? throw new InvalidOperationException("配置不存在。");
        if (string.IsNullOrWhiteSpace(newName)) throw new ArgumentException("名称不能为空。");
        info.Name = newName.Trim();
        info.UpdatedAt = DateTime.Now;
        SaveIndex();
        Changed?.Invoke();
    }

    public void Delete(string id)
    {
        ProfileInfo? info;
        lock (_gate)
        {
            info = _profiles.FirstOrDefault(p => p.Id == id);
            if (info is null) return;
            _profiles.Remove(info);
        }
        try { File.Delete(info.FilePath); } catch (Exception ex) { Log.Warn($"删除配置失败：{ex.Message}"); }
        SaveIndex();
        Changed?.Invoke();
    }

    public JsonObject ReadConfig(string id)
    {
        var info = Get(id) ?? throw new InvalidOperationException("配置不存在。");
        if (!File.Exists(info.FilePath)) throw new FileNotFoundException("配置文件不存在。", info.FilePath);
        var text = File.ReadAllText(info.FilePath);
        return JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("配置文件根节点不是 JSON 对象。");
    }

    public void WriteConfig(string id, JsonNode config)
    {
        var info = Get(id) ?? throw new InvalidOperationException("配置不存在。");
        var tmp = info.FilePath + ".tmp";
        File.WriteAllText(tmp, config.ToJsonString(ConfigJsonOptions));
        File.Move(tmp, info.FilePath, true);
        info.UpdatedAt = DateTime.Now;
        SaveIndex();
        Changed?.Invoke();
    }

    public string ReadConfigText(string id)
    {
        var info = Get(id) ?? throw new InvalidOperationException("配置不存在。");
        return File.Exists(info.FilePath) ? File.ReadAllText(info.FilePath) : "{}";
    }

    public void NotifyChanged() => Changed?.Invoke();
}
