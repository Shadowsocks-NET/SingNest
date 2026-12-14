using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace SingboxGui.Services;

public static class AutostartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // 沿用旧值名，避免升级后新旧两个启动项同时存在
    private const string ValueName = "SingboxGui";

    private static string BuildCommand()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return "";

        // 框架依赖运行时，Environment.ProcessPath 指向 dotnet.exe，需要带上 dll。
        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var dll = ResolveEntryDll();
            return $"\"{exe}\" \"{dll}\" --minimized";
        }

        return $"\"{exe}\" --minimized";
    }

    internal static string ResolveEntryDll()
    {
        var loc = Assembly.GetEntryAssembly()?.Location;
        return !string.IsNullOrWhiteSpace(loc)
            ? loc
            : Path.Combine(AppContext.BaseDirectory, "SingboxDesk.dll");
    }

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static bool IsEnabled()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch { return false; }
    }

    public static (bool ok, string message) Set(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return (false, "当前平台不支持开机启动设置。");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (key is null) return (false, "无法写入注册表启动项。");
            if (enabled)
            {
                var cmd = BuildCommand();
                if (string.IsNullOrWhiteSpace(cmd)) return (false, "无法确定程序路径。");
                key.SetValue(ValueName, cmd, RegistryValueKind.String);
                return (true, "已开启开机启动。");
            }
            key.DeleteValue(ValueName, false);
            return (true, "已关闭开机启动。");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}

public static class AdminHelper
{
    [DllImport("libc")]
    private static extern uint geteuid();

    public static bool IsElevated()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        try
        {
            return geteuid() == 0;
        }
        catch
        {
            return string.Equals(Environment.UserName, "root", StringComparison.Ordinal);
        }
    }

    /// <summary>以管理员身份重新启动自己（仅 Windows 支持 UAC 提权）。</summary>
    public static bool RestartElevated(string[] args)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return false;
            var arguments = "";
            if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                arguments = $"\"{AutostartService.ResolveEntryDll()}\" ";
            }
            var argList = new List<string>(args);
            if (!argList.Contains("--replace", StringComparer.OrdinalIgnoreCase)) argList.Add("--replace");
            if (argList.Count > 0)
                arguments += string.Join(' ', argList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));

            var psi = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"以管理员身份重启失败：{ex.Message}");
            return false;
        }
    }
}
