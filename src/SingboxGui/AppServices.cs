using System.Reflection;
using SingboxGui.Models;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui;

/// <summary>全局服务容器。</summary>
public sealed class AppServices : IDisposable
{
    public static AppServices Current { get; private set; } = null!;

    /// <summary>面向用户的显示名，同时用于窗口标题与单实例查找。</summary>
    public const string DisplayName = "SingboxDesk";

    public SettingsService Settings { get; }
    public ProfileService Profiles { get; }
    public CoreService Core { get; }
    public ClashApiClient Clash { get; }
    public SubscriptionService Subscriptions { get; }
    public RuleSetService RuleSets { get; }
    public CoreDownloadService Downloader { get; }

    public event Action? RuntimeSettingsChanged;

    public AppServices()
    {
        AppPaths.EnsureCreated();
        Log.Init();

        Settings = new SettingsService();
        L.Lang = Settings.Current.Language;
        Palette.Refresh(Settings.Current.Theme);

        Profiles = new ProfileService();
        Subscriptions = new SubscriptionService(Settings);
        RuleSets = new RuleSetService();
        Clash = new ClashApiClient();
        Core = new CoreService(Profiles, Settings);
        Downloader = new CoreDownloadService();

        Core.RefreshCoreInfo();
        Clash.Configure(Settings.Current.ClashHost, Settings.Current.ClashPort, Settings.Current.ClashSecret);
        Current = this;
        Log.Info(DisplayName + " 已启动");
    }

    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public ProfileInfo? CurrentProfile
    {
        get
        {
            var id = Settings.Current.LastProfileId;
            var profile = Profiles.Get(id);
            return profile ?? Profiles.Profiles.FirstOrDefault();
        }
    }

    public int GetMixedPort(string? profileId = null)
    {
        try
        {
            var info = Profiles.Get(profileId ?? Settings.Current.LastProfileId);
            if (info is null) return Settings.Current.MixedPort;
            var config = Profiles.ReadConfig(info.Id);
            foreach (var inbound in ConfigFactory.Inbounds(config).OfType<System.Text.Json.Nodes.JsonObject>())
            {
                var type = (string?)inbound["type"];
                if (type is not ("mixed" or "http" or "socks")) continue;
                if (int.TryParse(inbound["listen_port"]?.ToString(), out var port)) return port;
            }
        }
        catch { }
        return Settings.Current.MixedPort;
    }

    public void ApplyRuntimeSettings(bool themeChanged = false)
    {
        L.Lang = Settings.Current.Language;
        if (themeChanged) Palette.Refresh(Settings.Current.Theme);
        Clash.Configure(Settings.Current.ClashHost, Settings.Current.ClashPort, Settings.Current.ClashSecret);
        RuntimeSettingsChanged?.Invoke();
    }

    public void Dispose()
    {
        try { Core.Dispose(); } catch { }
        try { Clash.Dispose(); } catch { }
        try { Downloader.Dispose(); } catch { }
        try { Settings.Dispose(); } catch { }
    }
}
