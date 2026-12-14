using System.Text.Json;
using SingboxGui.Models;

namespace SingboxGui.Services;

public sealed class SettingsService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never
    };

    private readonly object _gate = new();
    private readonly System.Threading.Timer _saveTimer;
    private bool _savePending;

    public AppSettings Current { get; private set; } = new();

    public event Action? Changed;

    public SettingsService()
    {
        _saveTimer = new System.Threading.Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        Load();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null) Current = loaded;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"读取设置失败，使用默认值：{ex.Message}");
        }
    }

    /// <summary>修改设置并触发防抖保存。</summary>
    public void Update(Action<AppSettings> mutate)
    {
        lock (_gate)
        {
            mutate(Current);
            _savePending = true;
        }
        _saveTimer.Change(400, Timeout.Infinite);
        Changed?.Invoke();
    }

    public void QueueSave()
    {
        lock (_gate) { _savePending = true; }
        _saveTimer.Change(400, Timeout.Infinite);
    }

    public void Flush()
    {
        lock (_gate)
        {
            if (!_savePending) return;
            _savePending = false;
            try
            {
                AppPaths.EnsureCreated();
                var json = JsonSerializer.Serialize(Current, JsonOptions);
                var tmp = AppPaths.SettingsFile + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, AppPaths.SettingsFile, true);
            }
            catch (Exception ex)
            {
                Log.Warn($"保存设置失败：{ex.Message}");
            }
        }
    }

    public void Dispose()
    {
        _saveTimer.Dispose();
    }
}
