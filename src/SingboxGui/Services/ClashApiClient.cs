using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace SingboxGui.Services;

public readonly record struct TrafficSample(long Up, long Down);

public sealed class ClashConnectionSummary
{
    public long DownloadTotal { get; init; }
    public long UploadTotal { get; init; }
    public int ActiveCount { get; init; }
}

public sealed class ClashProxyInfo
{
    public string Name { get; init; } = "";
    public string Type { get; init; } = "";
    public string? Now { get; init; }
    public List<string> All { get; init; } = new();
    public bool IsGroup => Type is "Selector" or "URLTest" or "Fallback" or "LoadBalance";
}

/// <summary>sing-box 内置 Clash API 的最小客户端。</summary>
public sealed class ClashApiClient : IDisposable
{
    private sealed record EndpointConfig(string BaseUrl, string Secret);

    private readonly HttpClient _http;
    private volatile EndpointConfig? _config;
    private CancellationTokenSource? _trafficCts;

    public ClashApiClient()
    {
        _http = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SingboxDesk/1.0");
    }

    public bool IsRunning => _trafficCts is { IsCancellationRequested: false };

    public event Action<TrafficSample>? Traffic;
    public event Action<string>? TrafficError;

    public void Configure(string host, int port, string secret)
    {
        var next = new EndpointConfig($"http://{host}:{port}", secret ?? "");
        var prev = _config;
        _config = next;

        if (IsRunning && prev is not null && (prev.BaseUrl != next.BaseUrl || prev.Secret != next.Secret))
        {
            StopTraffic();
            StartTraffic();
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativeUrl)
    {
        var cfg = _config ?? throw new InvalidOperationException("Clash API 尚未初始化。");
        var req = new HttpRequestMessage(method, cfg.BaseUrl + relativeUrl);
        if (!string.IsNullOrWhiteSpace(cfg.Secret))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Secret);
        return req;
    }

    public async Task<string?> GetVersionAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Get, "/version");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var text = await resp.Content.ReadAsStringAsync(ct);
            return ((string?)JsonNode.Parse(text)?["version"]) ?? "unknown";
        }
        catch
        {
            return null;
        }
    }

    public async Task<ClashConnectionSummary?> GetConnectionsAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Get, "/connections");
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var node = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)) as JsonObject;
            if (node is null) return null;
            return new ClashConnectionSummary
            {
                DownloadTotal = (long?)node["downloadTotal"] ?? 0,
                UploadTotal = (long?)node["uploadTotal"] ?? 0,
                ActiveCount = (node["connections"] as JsonArray)?.Count ?? 0
            };
        }
        catch
        {
            return null;
        }
    }

    public async Task<Dictionary<string, ClashProxyInfo>?> GetProxiesAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Get, "/proxies");
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var root = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)) as JsonObject;
            if (root?["proxies"] is not JsonObject proxies) return null;
            var result = new Dictionary<string, ClashProxyInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in proxies)
            {
                if (value is not JsonObject o) continue;
                result[name] = new ClashProxyInfo
                {
                    Name = name,
                    Type = (string?)o["type"] ?? "",
                    Now = (string?)o["now"],
                    All = (o["all"] as JsonArray)?.Select(x => (string?)x ?? "").Where(x => x.Length > 0).ToList() ?? new List<string>()
                };
            }
            return result;
        }
        catch
        {
            return null;
        }
    }

    public async Task<(int delay, string? error)> GetDelayAsync(string tag, string url, int timeoutMs, CancellationToken ct = default)
    {
        try
        {
            var escaped = Uri.EscapeDataString(tag);
            var relativeUrl = $"/proxies/{escaped}/delay?timeout={timeoutMs}&url={Uri.EscapeDataString(url)}";
            using var req = CreateRequest(HttpMethod.Get, relativeUrl);
            using var resp = await _http.SendAsync(req, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            var node = JsonNode.Parse(text) as JsonObject;
            if (node?["delay"] is not null)
                return ((int?)node["delay"] ?? 0, null);
            return (0, (string?)node?["message"] ?? $"HTTP {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            return (0, ex.Message);
        }
    }

    public async Task<bool> SelectAsync(string group, string tag, CancellationToken ct = default)
    {
        try
        {
            var body = new JsonObject { ["name"] = tag }.ToJsonString();
            using var req = CreateRequest(HttpMethod.Put, $"/proxies/{Uri.EscapeDataString(group)}");
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>连接 /traffic 长连接，自动重连。</summary>
    public void StartTraffic()
    {
        if (IsRunning) return;
        var cts = new CancellationTokenSource();
        var prev = Interlocked.Exchange(ref _trafficCts, cts);
        if (prev is not null)
        {
            try { prev.Cancel(); } catch { }
            prev.Dispose();
        }
        var token = cts.Token;
        _ = Task.Run(() => TrafficLoopAsync(token), token);
    }

    private async Task TrafficLoopAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Get, "/traffic");
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                delay = TimeSpan.FromSeconds(1);
                while (!ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(ct);
                    if (line is null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        var node = JsonNode.Parse(line) as JsonObject;
                        if (node is null) continue;
                        var sample = new TrafficSample((long?)node["up"] ?? 0, (long?)node["down"] ?? 0);
                        Traffic?.Invoke(sample);
                    }
                    catch { }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested) TrafficError?.Invoke(ex.Message);
            }

            try { await Task.Delay(delay, ct); } catch { break; }
            if (delay < TimeSpan.FromSeconds(10)) delay += TimeSpan.FromSeconds(1);
        }
    }

    public void StopTraffic()
    {
        var cts = Interlocked.Exchange(ref _trafficCts, null);
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
    }

    public void Dispose()
    {
        StopTraffic();
        _http.Dispose();
    }
}
