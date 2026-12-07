using System.Diagnostics;
using System.Text.Json;

namespace GameTrans.Core;

/// <summary>一次更新检查的状态。</summary>
public enum UpdateStatus
{
    /// <summary>尚未检查。</summary>
    Unknown,

    /// <summary>正在检查。</summary>
    Checking,

    /// <summary>已是最新版本。</summary>
    UpToDate,

    /// <summary>发现新版本。</summary>
    NewVersion,

    /// <summary>所有更新源都无法访问或解析失败。</summary>
    Failed,
}

/// <summary>
/// 一次更新检查的结果。只保存版本号与链接，不落盘、不上传任何本地数据。
/// </summary>
public sealed class UpdateProbe
{
    public UpdateStatus Status { get; init; } = UpdateStatus.Unknown;

    /// <summary>远端最新版本（保留 tag 原样，例如 v1.9.0）。</summary>
    public string LatestVersion { get; init; } = "";

    /// <summary>GitHub 发布页地址（找不到时回落到 Releases 列表）。</summary>
    public string ReleaseUrl { get; init; } = AppLinks.Releases;

    /// <summary>发布标题，例如「1.9.0：……」。</summary>
    public string ReleaseTitle { get; init; } = "";

    /// <summary>命中的更新源名称（日志与排查用）。</summary>
    public string Source { get; init; } = "";

    public long ElapsedMs { get; init; }

    /// <summary>失败原因（仅排查用，界面只显示简短提示）。</summary>
    public string Error { get; init; } = "";

    public bool HasUpdate => Status == UpdateStatus.NewVersion;

    public static UpdateProbe Failed(string error, long elapsedMs = 0) => new()
    {
        Status = UpdateStatus.Failed,
        Error = error ?? "",
        ElapsedMs = elapsedMs,
    };
}

/// <summary>
/// 检查 GitHub Releases 是否有新版本。
///
/// 国内直连 api.github.com 常被阻断或超时，因此按顺序尝试多个更新源，命中第一个即返回：
/// <list type="number">
///   <item>GitHub API 直连</item>
///   <item>gh-proxy.com（GitHub API 镜像）</item>
///   <item>r.jina.ai（通用网页读取代理，返回 GitHub API 的 JSON 文本）</item>
///   <item>jsDelivr Data API（只提供 tag 列表，作为最后的版本号兜底）</item>
/// </list>
/// 全程只发送 GET 请求获取公开的版本信息，不携带 API Key、配置或任何本机数据；
/// 结果只在启动页展示，不弹窗、不写盘。
/// </summary>
public static class UpdateChecker
{
    /// <summary>单个更新源的超时。直连被阻断时不会让检查长时间挂起。</summary>
    public const int PerSourceTimeoutMs = 6000;

    private const string GitHubLatestApi =
        "https://api.github.com/repos/ab-Royo/GameTrans/releases/latest";

    private const string JsDelivrPackageApi =
        "https://data.jsdelivr.com/v1/packages/gh/ab-Royo/GameTrans";

    private static readonly HttpClient Http = CreateHttpClient();

    internal enum ParseKind
    {
        GitHubApi,
        JinaReader,
        JsDelivr,
    }

    internal sealed record Source(string Name, string Url, ParseKind Kind);

    /// <summary>按优先级排列的更新源；顺序即回退顺序。</summary>
    internal static readonly Source[] Sources =
    {
        new("GitHub", GitHubLatestApi, ParseKind.GitHubApi),
        new("gh-proxy", "https://gh-proxy.com/" + GitHubLatestApi, ParseKind.GitHubApi),
        new("Jina", "https://r.jina.ai/" + GitHubLatestApi, ParseKind.JinaReader),
        new("jsDelivr", JsDelivrPackageApi, ParseKind.JsDelivr),
    };

    internal sealed record ReleaseInfo(string Version, string Url, string Title);

    public static async Task<UpdateProbe> CheckAsync(CancellationToken ct = default)
    {
        var clock = Stopwatch.StartNew();
        var current = ParseVersion(AppInfo.Version) ?? new Version(0, 0, 0);
        var lastError = "";

        foreach (var source in Sources)
        {
            ct.ThrowIfCancellationRequested();
            var sourceClock = Stopwatch.StartNew();
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(PerSourceTimeoutMs);

                using var request = new HttpRequestMessage(HttpMethod.Get, source.Url);
                // GitHub API 要求 User-Agent；Jina / jsDelivr 也接受标准 Accept。
                request.Headers.TryAddWithoutValidation("User-Agent",
                    $"GameTrans/{AppInfo.Version} (+{AppLinks.Repository})");
                request.Headers.TryAddWithoutValidation("Accept",
                    "application/vnd.github+json, application/json, text/plain");

                using var response = await Http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    lastError = $"{source.Name}: HTTP {(int)response.StatusCode}";
                    Log.Warn($"更新源 {source.Name} 返回 HTTP {(int)response.StatusCode}" +
                             $"（{sourceClock.ElapsedMilliseconds} ms）");
                    continue;
                }

                var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                var release = Parse(source.Kind, text);
                if (release == null || string.IsNullOrWhiteSpace(release.Version))
                {
                    lastError = $"{source.Name}: 响应无法解析出版本号";
                    Log.Warn($"更新源 {source.Name} 响应无法解析（{sourceClock.ElapsedMilliseconds} ms）");
                    continue;
                }

                var latest = ParseVersion(release.Version);
                if (latest == null)
                {
                    lastError = $"{source.Name}: 无法识别版本号 {release.Version}";
                    Log.Warn(lastError);
                    continue;
                }

                var status = latest > current ? UpdateStatus.NewVersion : UpdateStatus.UpToDate;
                Log.Info($"更新检查命中 {source.Name}（{sourceClock.ElapsedMilliseconds} ms）：" +
                         $"最新 {release.Version}，当前 {AppInfo.Version}");
                return new UpdateProbe
                {
                    Status = status,
                    LatestVersion = release.Version.Trim(),
                    ReleaseUrl = string.IsNullOrWhiteSpace(release.Url) ? AppLinks.Releases : release.Url,
                    ReleaseTitle = release.Title ?? "",
                    Source = source.Name,
                    ElapsedMs = clock.ElapsedMilliseconds,
                };
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lastError = $"{source.Name}: 超时（{PerSourceTimeoutMs} ms）";
                Log.Warn($"更新源 {source.Name} 超时（{sourceClock.ElapsedMilliseconds} ms）");
            }
            catch (Exception ex)
            {
                lastError = $"{source.Name}: {ex.Message}";
                Log.Warn($"更新源 {source.Name} 失败（{sourceClock.ElapsedMilliseconds} ms）：{ex.Message}");
            }
        }

        Log.Warn("更新检查失败：" + lastError);
        return UpdateProbe.Failed(lastError, clock.ElapsedMilliseconds);
    }

    internal static ReleaseInfo? Parse(ParseKind kind, string text) => kind switch
    {
        ParseKind.GitHubApi => ParseGitHubJson(text),
        ParseKind.JinaReader => ParseJinaReader(text),
        ParseKind.JsDelivr => ParseJsDelivr(text),
        _ => null,
    };

    /// <summary>解析 GitHub Releases API 的 JSON。</summary>
    internal static ReleaseInfo? ParseGitHubJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var tag = root.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == JsonValueKind.String
                ? tagEl.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(tag)) return null;

            var url = root.TryGetProperty("html_url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String
                ? urlEl.GetString()
                : null;
            var title = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? nameEl.GetString()
                : null;

            return new ReleaseInfo(tag.Trim(), url ?? AppLinks.Releases, title ?? tag.Trim());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// r.jina.ai 会把 GitHub API 的 JSON 包在 Markdown 里返回，这里截取最外层 JSON 对象再解析。
    /// </summary>
    internal static ReleaseInfo? ParseJinaReader(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        int open = text.IndexOf('{');
        int close = text.LastIndexOf('}');
        if (open < 0 || close <= open) return null;
        return ParseGitHubJson(text[open..(close + 1)]);
    }

    /// <summary>jsDelivr 只返回 tag 列表：取其中最大的版本号，并拼出对应 Release 链接。</summary>
    internal static ReleaseInfo? ParseJsDelivr(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (!doc.RootElement.TryGetProperty("versions", out var versions) ||
                versions.ValueKind != JsonValueKind.Array)
                return null;

            Version? best = null;
            string? bestTag = null;
            foreach (var item in versions.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("version", out var versionEl) ||
                    versionEl.ValueKind != JsonValueKind.String)
                    continue;

                var tag = versionEl.GetString();
                var parsed = ParseVersion(tag);
                if (parsed == null) continue;
                if (best == null || parsed > best)
                {
                    best = parsed;
                    bestTag = tag!.Trim();
                }
            }

            if (bestTag == null) return null;
            var tagName = bestTag.StartsWith('v') || bestTag.StartsWith('V') ? bestTag : "v" + bestTag;
            return new ReleaseInfo(bestTag, $"{AppLinks.Releases}/tag/{tagName}", bestTag);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>把 tag 归一化为可比较的版本号；无法识别时返回 null。</summary>
    public static Version? ParseVersion(string? tag)
    {
        var s = (tag ?? "").Trim();
        if (s.Length == 0) return null;
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) s = s[..cut];
        if (!Version.TryParse(s, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }

    /// <summary>远端版本是否高于当前版本（供自检与界面判断共用）。</summary>
    public static bool IsNewer(string? latestTag, string? currentTag)
    {
        var latest = ParseVersion(latestTag);
        var current = ParseVersion(currentTag);
        return latest != null && current != null && latest > current;
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(PerSourceTimeoutMs),
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }
}
