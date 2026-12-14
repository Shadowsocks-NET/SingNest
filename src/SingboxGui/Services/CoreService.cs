using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using SingboxGui.Models;

namespace SingboxGui.Services;

public enum CoreState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Error
}

/// <summary>sing-box 内核进程的生命周期管理。</summary>
public sealed class CoreService : IDisposable
{
    private readonly ProfileService _profiles;
    private readonly SettingsService _settings;
    private Process? _process;
    private readonly StringBuilder _stderr = new();
    private readonly object _gate = new();

    public CoreState State { get; private set; } = CoreState.Stopped;
    public string? RunningProfileId { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public string? LastError { get; private set; }
    public int? Pid { get; private set; }
    public string? CorePath { get; private set; }
    public string? CoreVersion { get; private set; }
    public string? RuntimeConfigPath { get; private set; }

    /// <summary>来自内核 stdout/stderr 的每一行（已去掉时间戳前缀之外的原样文本）。</summary>
    public event Action<string>? OutputLine;
    public event Action<CoreState>? StateChanged;

    public CoreService(ProfileService profiles, SettingsService settings)
    {
        _profiles = profiles;
        _settings = settings;
    }

    public string? ResolveCorePath()
    {
        var configured = _settings.Current.CorePath;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (File.Exists(configured)) return configured;
            // 允许配置的是目录
            var inDir = Path.Combine(configured, AppPaths.CoreFileName);
            if (File.Exists(inDir)) return inDir;
        }

        if (File.Exists(AppPaths.BundledCorePath)) return AppPaths.BundledCorePath;

        var local = Path.Combine(AppContext.BaseDirectory, AppPaths.CoreFileName);
        if (File.Exists(local)) return local;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                var candidate = Path.Combine(dir.Trim(), AppPaths.CoreFileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    public void RefreshCoreInfo()
    {
        CorePath = ResolveCorePath();
        if (CorePath is not null)
        {
            try
            {
                var psi = new ProcessStartInfo(CorePath, "version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p is not null)
                {
                    var stdoutTask = p.StandardOutput.ReadToEndAsync();
                    var stderrTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(4000))
                    {
                        try { p.Kill(true); } catch { }
                    }
                    var text = (stdoutTask.Wait(1000) ? stdoutTask.Result : "") + "\n" +
                               (stderrTask.Wait(1000) ? stderrTask.Result : "");
                    var first = text.Split('\n').FirstOrDefault(l => l.Contains("sing-box", StringComparison.OrdinalIgnoreCase))?.Trim();
                    CoreVersion = string.IsNullOrWhiteSpace(first) ? null : first;
                }
            }
            catch (Exception ex)
            {
                CoreVersion = null;
                Log.Warn($"读取内核版本失败：{ex.Message}");
            }
        }
        else
        {
            CoreVersion = null;
        }
    }

    /// <summary>对配置文件执行 sing-box check。</summary>
    public async Task<(bool ok, string message)> CheckFileAsync(string configPath)
    {
        var core = ResolveCorePath();
        if (core is null) return (false, "未找到 sing-box 内核。请在设置中指定可执行文件或下载内核。");
        try
        {
            var psi = new ProcessStartInfo(core)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("check");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(configPath);
            using var p = Process.Start(psi);
            if (p is null) return (false, "无法启动内核进程。");
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return (false, "校验超时。");
            }
            var output = (await stdout + "\n" + await stderr).Trim();
            return p.ExitCode == 0 ? (true, "配置校验通过。") : (false, string.IsNullOrWhiteSpace(output) ? $"校验失败（退出码 {p.ExitCode}）。" : output);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool ok, string message)> CheckTextAsync(string json)
    {
        AppPaths.EnsureCreated();
        var tmp = Path.Combine(AppPaths.RunDir, $"check-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tmp, json);
            return await CheckFileAsync(tmp);
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    public async Task StartAsync(string profileId, bool useTun = false)
    {
        if (State is CoreState.Running or CoreState.Starting)
            throw new InvalidOperationException("内核已在运行。");

        var core = ResolveCorePath() ?? throw new InvalidOperationException("未找到 sing-box 内核。请在设置中指定或下载内核。");
        var profile = _profiles.Get(profileId) ?? throw new InvalidOperationException("配置不存在。");
        var config = _profiles.ReadConfig(profileId);

        if (useTun)
        {
            var inbounds = ConfigFactory.Inbounds(config);
            var hasTun = inbounds.OfType<JsonObject>().Any(i => (string?)i["type"] == "tun");
            if (!hasTun)
            {
                inbounds.Add(ConfigFactory.TunInbound(_settings.Current.TunAutoRoute, _settings.Current.TunStrictRoute));
                if (config["inbounds"] is null) config["inbounds"] = inbounds;
            }
        }

        var runtime = ConfigFactory.BuildRuntimeConfig(config, _settings.Current);
        AppPaths.EnsureCreated();
        var runtimePath = Path.Combine(AppPaths.RunDir, $"{AppPaths.SafeFileName(profileId)}.json");
        File.WriteAllText(runtimePath, runtime.ToJsonString(ProfileService.ConfigJsonOptions));
        RuntimeConfigPath = runtimePath;

        lock (_gate) _stderr.Clear();
        LastError = null;
        Pid = null;
        SetState(CoreState.Starting);

        var workDir = Path.GetDirectoryName(profile.FilePath)!;
        var psi = new ProcessStartInfo(core)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workDir
        };
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(runtimePath);
        psi.ArgumentList.Add("-D");
        psi.ArgumentList.Add(workDir);

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null) OnProcessLine(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (_gate)
                {
                    _stderr.AppendLine(e.Data);
                    if (_stderr.Length > 16384)
                        _stderr.Remove(0, _stderr.Length - 8192);
                }
                OnProcessLine(e.Data);
            }
        };
        process.Exited += (_, _) => OnProcessExited(process);

        lock (_gate)
        {
            _process = process;
        }
        if (!process.Start())
        {
            lock (_gate)
            {
                if (ReferenceEquals(_process, process)) _process = null;
            }
            process.Dispose();
            SetState(CoreState.Error);
            throw new InvalidOperationException("内核启动失败。");
        }
        lock (_gate)
        {
            Pid = process.Id;
            RunningProfileId = profileId;
            StartedAt = DateTime.Now;
            CorePath = core;
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        // 给进程一点时间暴露启动错误
        await Task.Delay(700);
        if (process.HasExited)
        {
            var err = BuildExitError(process.ExitCode);
            lock (_gate)
            {
                if (ReferenceEquals(_process, process))
                {
                    _process = null;
                    Pid = null;
                    StartedAt = null;
                    RunningProfileId = null;
                }
            }
            try { process.Dispose(); } catch { }
            LastError = err;
            SetState(CoreState.Error);
            throw new InvalidOperationException(err);
        }

        SetState(CoreState.Running);
        Log.Info($"内核已启动：{profile.Name} (PID {Pid})");
    }

    private string BuildExitError(int exitCode)
    {
        string detail;
        lock (_gate) detail = _stderr.ToString().Trim();
        if (string.IsNullOrWhiteSpace(detail))
            detail = $"内核进程已退出（退出码 {exitCode}）。";
        else if (detail.Length > 1200)
            detail = detail[^1200..];
        return detail;
    }

    private static readonly System.Text.RegularExpressions.Regex AnsiRegex =
        new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", System.Text.RegularExpressions.RegexOptions.Compiled);

    private void OnProcessLine(string line)
    {
        line = AnsiRegex.Replace(line, "");
        if (!string.IsNullOrWhiteSpace(line)) OutputLine?.Invoke(line);
    }

    private void OnProcessExited(Process process)
    {
        bool shouldReport;
        bool expected;
        lock (_gate)
        {
            if (!ReferenceEquals(_process, process)) return;
            // 启动阶段由 StartAsync 统一处理退出，避免重复触发 Error 事件
            if (State == CoreState.Starting) return;
            expected = State == CoreState.Stopping;
            _process = null;
            Pid = null;
            StartedAt = null;
            RunningProfileId = null;
            shouldReport = true;
        }
        if (!shouldReport) return;

        var exitCode = -1;
        try { exitCode = process.ExitCode; } catch { }
        try { process.Dispose(); } catch { }
        if (!expected)
        {
            LastError = BuildExitError(exitCode);
            Log.Warn($"内核意外退出：{LastError}");
            SetState(CoreState.Error);
        }
        else
        {
            SetState(CoreState.Stopped);
        }
    }

    public async Task StopAsync()
    {
        Process? process;
        lock (_gate)
        {
            process = _process;
            _process = null;
            Pid = null;
            StartedAt = null;
            RunningProfileId = null;
        }
        if (process is null || process.HasExited)
        {
            try { process?.Dispose(); } catch { }
            SetState(CoreState.Stopped);
            return;
        }

        SetState(CoreState.Stopping);
        Log.Info("正在停止内核…");
        try
        {
            process.Kill(entireProcessTree: true);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await process.WaitForExitAsync(cts.Token); } catch { }
        }
        catch (Exception ex)
        {
            Log.Warn($"停止内核时出错：{ex.Message}");
        }
        finally
        {
            try { process.Dispose(); } catch { }
            LastError = null;
            SetState(CoreState.Stopped);
        }
    }

    private void SetState(CoreState state)
    {
        State = state;
        try { StateChanged?.Invoke(state); } catch { }
    }

    public void Dispose()
    {
        try
        {
            if (_process is { HasExited: false }) _process.Kill(true);
            _process?.Dispose();
        }
        catch { }
        _process = null;
    }
}
