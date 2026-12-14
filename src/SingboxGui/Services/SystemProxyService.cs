using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace SingboxGui.Services;

/// <summary>Windows 系统代理（WinINET）开关。开启前会备份用户原有设置。</summary>
public static class SystemProxyService
{
    private const string RegPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private static readonly string BackupFile = Path.Combine(AppPaths.Root, "system-proxy-backup.json");

    [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    private const int InternetOptionRefresh = 37;
    private const int InternetOptionSettingsChanged = 39;

    public sealed class ProxyBackup
    {
        public bool Enabled { get; set; }
        public string? Server { get; set; }
        public string? Override { get; set; }
    }

    [SupportedOSPlatform("windows")]
    private static RegistryKey OpenSettings(bool writable) => Registry.CurrentUser.OpenSubKey(RegPath, writable)
        ?? throw new InvalidOperationException("无法打开 Internet Settings 注册表项。");

    [SupportedOSPlatform("windows")]
    public static ProxyBackup? ReadCurrent()
    {
        using var key = OpenSettings(false);
        return new ProxyBackup
        {
            Enabled = (key.GetValue("ProxyEnable") as int? ?? 0) != 0,
            Server = key.GetValue("ProxyServer") as string,
            Override = key.GetValue("ProxyOverride") as string
        };
    }

    [SupportedOSPlatform("windows")]
    private static void Notify()
    {
        try
        {
            InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
        }
        catch { }
    }

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static bool IsEnabled(string host, int port)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var current = ReadCurrent();
            return current is { Enabled: true } && (current.Server ?? "").Contains($"{host}:{port}");
        }
        catch
        {
            return false;
        }
    }

    public static (bool ok, string message) Enable(string host, int port, string bypass = "<local>;localhost;127.*;10.*;172.16.*;192.168.*")
    {
        if (!OperatingSystem.IsWindows()) return (false, "当前平台不支持自动设置系统代理。");
        try
        {
            AppPaths.EnsureCreated();
            if (!File.Exists(BackupFile))
            {
                var backup = ReadCurrent();
                File.WriteAllText(BackupFile, System.Text.Json.JsonSerializer.Serialize(backup, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }

            using var key = OpenSettings(true);
            key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            key.SetValue("ProxyServer", $"{host}:{port}", RegistryValueKind.String);
            key.SetValue("ProxyOverride", bypass, RegistryValueKind.String);
            Notify();
            Log.Info($"已启用系统代理 {host}:{port}");
            return (true, $"系统代理已指向 {host}:{port}");
        }
        catch (Exception ex)
        {
            Log.Warn($"设置系统代理失败：{ex.Message}");
            return (false, ex.Message);
        }
    }

    public static (bool ok, string message) Disable()
    {
        if (!OperatingSystem.IsWindows()) return (false, "当前平台不支持自动设置系统代理。");
        try
        {
            using var key = OpenSettings(true);
            if (File.Exists(BackupFile))
            {
                var restored = false;
                try
                {
                    var backup = System.Text.Json.JsonSerializer.Deserialize<ProxyBackup>(File.ReadAllText(BackupFile));
                    if (backup is not null)
                    {
                        key.SetValue("ProxyEnable", backup.Enabled ? 1 : 0, RegistryValueKind.DWord);
                        if (!string.IsNullOrEmpty(backup.Server)) key.SetValue("ProxyServer", backup.Server, RegistryValueKind.String);
                        else key.DeleteValue("ProxyServer", false);
                        if (!string.IsNullOrEmpty(backup.Override)) key.SetValue("ProxyOverride", backup.Override, RegistryValueKind.String);
                        else key.DeleteValue("ProxyOverride", false);
                        restored = true;
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"读取系统代理备份失败，将直接关闭代理：{ex.Message}");
                }
                finally
                {
                    try { File.Delete(BackupFile); } catch { }
                }
                if (!restored)
                {
                    key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                }
            }
            else
            {
                key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            }
            Notify();
            Log.Info("已关闭系统代理");
            return (true, "系统代理已关闭");
        }
        catch (Exception ex)
        {
            Log.Warn($"关闭系统代理失败：{ex.Message}");
            return (false, ex.Message);
        }
    }

    /// <summary>程序异常退出后清理残留。返回是否执行过恢复。</summary>
    public static bool CleanupIfOwned()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            if (File.Exists(BackupFile))
            {
                Disable();
                return true;
            }
        }
        catch { }
        return false;
    }
}
