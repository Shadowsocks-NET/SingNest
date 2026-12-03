using System.Text.Json.Serialization;

namespace SingboxGui.Models;

public sealed class AppSettings
{
    /// <summary>留空表示自动在数据目录 core/、程序目录与 PATH 中查找。</summary>
    public string CorePath { get; set; } = "";

    /// <summary>system | light | dark</summary>
    public string Theme { get; set; } = "system";

    /// <summary>zh | en</summary>
    public string Language { get; set; } = "zh";

    /// <summary>debug | info | warn | error</summary>
    public string LogLevel { get; set; } = "info";

    public bool LaunchAtLogin { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool TrayEnabled { get; set; } = true;
    public bool AutoConnect { get; set; }
    public string? LastProfileId { get; set; }
    public string? StartProfileId { get; set; }

    /// <summary>由 GUI 管理的 Windows 系统代理。</summary>
    public bool SystemProxy { get; set; }
    public int MixedPort { get; set; } = 2080;
    public string MixedListen { get; set; } = "127.0.0.1";

    public string ClashHost { get; set; } = "127.0.0.1";
    public int ClashPort { get; set; } = 9090;
    public string ClashSecret { get; set; } = "";

    public bool AllowLan { get; set; }
    public bool EnableTun { get; set; }
    public bool TunStrictRoute { get; set; } = true;
    public bool TunAutoRoute { get; set; } = true;

    public bool AutoUpdateSubscriptions { get; set; }
    public bool ConfirmDelete { get; set; } = true;
    public int TrafficIntervalMs { get; set; } = 1000;
    public int MaxLogLines { get; set; } = 800;
    public string DelayTestUrl { get; set; } = "https://www.gstatic.com/generate_204";
    public int DelayTimeoutMs { get; set; } = 5000;

    [JsonIgnore]
    public string ClashBaseUrl => $"http://{ClashHost}:{ClashPort}";

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
