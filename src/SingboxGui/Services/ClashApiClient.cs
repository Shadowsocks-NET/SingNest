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
    private HttpClient? _http;
    private string _baseUrl = "";
    private string _secret = "";
    private CancellationTokenSource? _trafficCts;

    public bool IsRunning => _trafficCts is not null && !_trafficCts.IsCancellationRequested;

    public event Action<TrafficSample>? Traffic;
    public event Action<string>? TrafficError;

    public void Configure(string host, int port, string secret)
    {
        _baseUrl = $"http://{host}:{port}";
        _secret = secret ?? "";
        _http?.Dispose();
        _http = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SingboxDesk/1.0");
        if (!string.IsNullOrWhiteSpace(_secret))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _secret);
    }

    private HttpClient Http => _http ?? throw new InvalidOperationException("Clash API 尚未初始化。");

    public async Task<string?> GetVersionAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, _baseUrl + "/version");
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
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
            using var resp = await Http.GetAsync(_baseUrl + "/connections", ct);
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
            using var resp = await Http.GetAsync(_baseUrl + "/proxies", ct);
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
            var requestUrl = $"{_baseUrl}/proxies/{escaped}/delay?timeout={timeoutMs}&url={Uri.EscapeDataString(url)}";
            using var resp = await Http.GetAsync(requestUrl, ct);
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
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await Http.PutAsync($"{_baseUrl}/proxies/{Uri.EscapeDataString(group)}", content, ct);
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
        _trafficCts = new CancellationTokenSource();
        var token = _trafficCts.Token;
        _ = Task.Run(() => TrafficLoopAsync(token), token);
    }

    private async Task TrafficLoopAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, _baseUrl + "/traffic");
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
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
        try { _trafficCts?.Cancel(); } catch { }
        _trafficCts?.Dispose();
        _trafficCts = null;
    }

    public void Dispose()
    {
        StopTraffic();
        _http?.Dispose();
        _http = null;
    }
}
