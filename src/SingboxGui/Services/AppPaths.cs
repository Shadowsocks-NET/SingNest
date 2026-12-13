namespace SingboxGui.Services;

/// <summary>所有本地数据的落盘位置。</summary>
public static class AppPaths
{
    private static string? _overrideRoot;

    /// <summary>可用环境变量 SINGBOX_GUI_HOME 覆盖，便于便携使用与自动化测试。</summary>
    public static string Root
    {
        get
        {
            if (_overrideRoot is not null) return _overrideRoot;
            var env = Environment.GetEnvironmentVariable("SINGBOX_GUI_HOME");
            if (!string.IsNullOrWhiteSpace(env))
            {
                _overrideRoot = Path.GetFullPath(env);
                return _overrideRoot;
            }

            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(baseDir))
                baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            // 目录名沿用历史命名，保证改名后仍能读取已有配置与订阅
            _overrideRoot = Path.Combine(baseDir, "SingboxGui");
            return _overrideRoot;
        }
    }

    public static string ProfilesDir => Path.Combine(Root, "profiles");
    public static string SubscriptionsDir => Path.Combine(Root, "subscriptions");
    public static string RulesDir => Path.Combine(Root, "rules");
    public static string CoreDir => Path.Combine(Root, "core");
    public static string LogsDir => Path.Combine(Root, "logs");
    public static string RunDir => Path.Combine(Root, "run");
    public static string CacheDir => Path.Combine(Root, "cache");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string ProfileIndexFile => Path.Combine(ProfilesDir, "index.json");
    public static string SubscriptionsFile => Path.Combine(SubscriptionsDir, "subscriptions.json");
    public static string RuleLibraryFile => Path.Combine(RulesDir, "library.json");
    public static string GuiLogFile => Path.Combine(LogsDir, "gui.log");

    public static string CoreFileName => OperatingSystem.IsWindows() ? "sing-box.exe" : "sing-box";
    public static string BundledCorePath => Path.Combine(CoreDir, CoreFileName);

    public static void EnsureCreated()
    {
        foreach (var dir in new[] { Root, ProfilesDir, SubscriptionsDir, RulesDir, CoreDir, LogsDir, RunDir, CacheDir })
            Directory.CreateDirectory(dir);
    }

    /// <summary>把任意字符串变成安全的文件名片段。</summary>
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : c).ToArray();
        var cleaned = new string(chars).Trim().Trim('.');
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "profile";
        if (cleaned.Length > 60) cleaned = cleaned[..60];
        return cleaned;
    }

    public static string UniquePath(string dir, string baseName, string extension)
    {
        var candidate = Path.Combine(dir, baseName + extension);
        var i = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(dir, $"{baseName}-{i}{extension}");
            i++;
        }
        return candidate;
    }
}
