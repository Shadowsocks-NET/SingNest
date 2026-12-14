using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace SingboxGui.Services;

/// <summary>从 GitHub Releases 下载并安装 sing-box 内核。</summary>
public sealed class CoreDownloadService : IDisposable
{
    private readonly HttpClient _http;

    public CoreDownloadService()
    {
        _http = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SingboxDesk/1.0");
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public sealed record ReleaseInfo(string Tag, string Version, string AssetName, string DownloadUrl, long Size);

    private static string RidSuffix()
    {
        var arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
            System.Runtime.InteropServices.Architecture.X86 => "386",
            _ => "amd64"
        };
        if (OperatingSystem.IsWindows()) return $"windows-{arch}";
        if (OperatingSystem.IsMacOS()) return $"darwin-{arch}";
        return $"linux-{arch}";
    }

    public async Task<ReleaseInfo> GetLatestAsync(CancellationToken ct = default)
    {
        var text = await _http.GetStringAsync("https://api.github.com/repos/SagerNet/sing-box/releases/latest", ct);
        var root = JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("GitHub API 返回无效数据。");
        var tag = (string?)root["tag_name"] ?? throw new InvalidDataException("未找到最新版本号。");
        var version = tag.TrimStart('v');
        var suffix = RidSuffix();
        var assets = root["assets"] as JsonArray ?? new JsonArray();

        JsonObject? match = null;
        JsonObject? fallback = null;
        var exactZip = $"-{suffix}.zip";
        var exactTar = $"-{suffix}.tar.gz";
        foreach (var a in assets.OfType<JsonObject>())
        {
            var name = (string?)a["name"] ?? "";
            if (!name.Contains(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (name.Contains("legacy", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.EndsWith(exactZip, StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(exactTar, StringComparison.OrdinalIgnoreCase))
            {
                match = a;
                break;
            }
            if (fallback is null &&
                (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                 name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)))
            {
                fallback = a;
            }
        }
        match ??= fallback;

        if (match is null)
            throw new InvalidDataException($"未找到适用于 {suffix} 的发布包。");

        return new ReleaseInfo(
            tag,
            version,
            (string?)match["name"] ?? "",
            (string?)match["browser_download_url"] ?? throw new InvalidDataException("发布包缺少下载地址。"),
            (long?)match["size"] ?? 0);
    }

    public async Task<string> DownloadAndInstallAsync(IProgress<(double progress, string status)>? progress = null, CancellationToken ct = default)
    {
        AppPaths.EnsureCreated();
        progress?.Report((0, "正在获取最新版本信息…"));
        var release = await GetLatestAsync(ct);

        var tempRoot = Path.Combine(Path.GetTempPath(), "singbox-gui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var archive = Path.Combine(tempRoot, release.AssetName);

        try
        {
            progress?.Report((0.02, $"正在下载 {release.AssetName}…"));
            using (var resp = await _http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? release.Size;
                await using var input = await resp.Content.ReadAsStreamAsync(ct);
                await using var output = File.Create(archive);
                var buffer = new byte[81920];
                long read = 0;
                int n;
                var lastReport = DateTime.UtcNow;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    read += n;
                    if (DateTime.UtcNow - lastReport > TimeSpan.FromMilliseconds(200))
                    {
                        lastReport = DateTime.UtcNow;
                        var p = total > 0 ? (double)read / total : 0;
                        progress?.Report((0.02 + p * 0.78, $"已下载 {read / 1024d / 1024d:F1} / {total / 1024d / 1024d:F1} MB"));
                    }
                }
            }

            progress?.Report((0.82, "正在解压…"));
            var extractDir = Path.Combine(tempRoot, "extract");
            Directory.CreateDirectory(extractDir);
            if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                ZipFile.ExtractToDirectory(archive, extractDir, true);
            }
            else
            {
                await using var fs = File.OpenRead(archive);
                await using var gz = new GZipStream(fs, CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(gz, extractDir, true, ct);
            }

            var found = Directory.EnumerateFiles(extractDir, AppPaths.CoreFileName, SearchOption.AllDirectories).FirstOrDefault()
                        ?? Directory.EnumerateFiles(extractDir, "sing-box*", SearchOption.AllDirectories)
                            .FirstOrDefault(f => !f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
            if (found is null) throw new FileNotFoundException("发布包中未找到 sing-box 可执行文件。");

            progress?.Report((0.94, "正在安装内核…"));
            var destination = AppPaths.BundledCorePath;
            if (File.Exists(destination))
            {
                try { File.Move(destination, destination + ".old", true); } catch { }
            }
            File.Copy(found, destination, true);
            if (!OperatingSystem.IsWindows())
            {
                try { File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute); } catch { }
            }

            try { if (File.Exists(destination + ".old")) File.Delete(destination + ".old"); } catch { }

            progress?.Report((1, $"已安装 sing-box {release.Version}"));
            Log.Info($"内核下载完成：{release.Version} -> {destination}");
            return destination;
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    /// <summary>查询远端最新版本号，不下载。</summary>
    public async Task<string?> GetLatestVersionAsync(CancellationToken ct = default)
    {
        try
        {
            var info = await GetLatestAsync(ct);
            return info.Version;
        }
        catch (Exception ex)
        {
            Log.Warn($"检查内核更新失败：{ex.Message}");
            return null;
        }
    }

    public void Dispose() => _http.Dispose();
}
