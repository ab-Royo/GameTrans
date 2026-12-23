using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GameTrans.Core;

public sealed record TranslationResult(bool Ok, string Text, string? Error, long ElapsedMs, int StatusCode)
{
    public static TranslationResult Fail(string error, long ms = 0, int status = 0) =>
        new(false, "", error, ms, status);
}

/// <summary>
/// DeepSeek 视觉/文本翻译客户端（OpenAI 兼容 Chat Completions）。
/// 文档：POST {base}/chat/completions，content 为 block 数组，image_url 支持 data URL。
/// </summary>
public sealed class DeepSeekClient
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
        // 网络被加速器 / 代理接管时，TCP 连接可能长时间无响应；8 秒内连不上就按网络错误返回，
        // 避免用户以为程序卡死（真正的 HTTP 超时仍由 Api.TimeoutSeconds 控制）。
        ConnectTimeout = TimeSpan.FromSeconds(8),
    })
    {
        Timeout = Timeout.InfiniteTimeSpan, // 由每次请求的 CTS 控制
    };

    public async Task<TranslationResult> TranslateImageAsync(byte[] png, AppSettings s, string apiKey,
        CancellationToken ct)
    {
        if (png is null || png.Length == 0) return TranslationResult.Fail(Loc.T("截图为空", "Screenshot is empty"));
        if (string.IsNullOrWhiteSpace(apiKey))
            return TranslationResult.Fail(Loc.T("未配置 API Key，请到设置里填写", "No API key configured. Open Settings to add one."));

        var b64 = Convert.ToBase64String(png);
        var content = new object[]
        {
            new Dictionary<string, object?>
            {
                ["type"] = "text",
                ["text"] = Prompts.ImageInstruction(s),
            },
            new Dictionary<string, object?>
            {
                ["type"] = "image_url",
                ["image_url"] = new Dictionary<string, object?>
                {
                    ["url"] = "data:image/png;base64," + b64,
                    ["detail"] = s.Api.ScreenshotDetail,
                },
            },
        };

        return await SendAsync(s, apiKey, Prompts.System(s), content, ct).ConfigureAwait(false);
    }

    public async Task<TranslationResult> TranslateTextAsync(string text, AppSettings s, string apiKey,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text))
            return TranslationResult.Fail(Loc.T("没有输入内容", "Nothing to translate"));
        if (string.IsNullOrWhiteSpace(apiKey))
            return TranslationResult.Fail(Loc.T("未配置 API Key，请到设置里填写", "No API key configured. Open Settings to add one."));

        // F9 输入翻译：方向由 Prompt.Input* 决定（默认 中文 → 英文）
        var content = new object[]
        {
            new Dictionary<string, object?>
            {
                ["type"] = "text",
                ["text"] = Prompts.TextInstruction(s) + "\n\n" + text.Trim(),
            },
        };

        return await SendAsync(s, apiKey, Prompts.TextSystem(s), content, ct).ConfigureAwait(false);
    }

    public async Task<TranslationResult> TestAsync(AppSettings s, string apiKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return TranslationResult.Fail(Loc.T("未配置 API Key", "No API key configured"));

        const string probe = "请只回复两个字：正常";
        var content = new object[]
        {
            new Dictionary<string, object?> { ["type"] = "text", ["text"] = probe },
        };

        return await SendAsync(s, apiKey, Prompts.TextSystem(s), content, ct).ConfigureAwait(false);
    }

    private async Task<TranslationResult> SendAsync(AppSettings s, string apiKey, string systemPrompt,
        object[] userContent, CancellationToken outerCt)
    {
        var sw = Stopwatch.StartNew();
        int attempt = 0;
        TranslationResult last = TranslationResult.Fail(Loc.T("未知错误", "Unknown error"));

        while (attempt < 2)
        {
            attempt++;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(s.Api.TimeoutSeconds));

            try
            {
                var body = BuildRequestBody(s, systemPrompt, userContent);

                using var req = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(s.Api.BaseUrl));
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                req.Content = new StringContent(JsonSerializer.Serialize(body, AppSettings.JsonOpts),
                    Encoding.UTF8, "application/json");

                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead,
                    timeoutCts.Token).ConfigureAwait(false);

                var raw = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                var status = (int)resp.StatusCode;

                if (!resp.IsSuccessStatusCode)
                {
                    var msg = ExtractError(raw) ?? $"HTTP {status}";
                    last = TranslationResult.Fail(msg, sw.ElapsedMilliseconds, status);
                    // 429/5xx 重试一次
                    if ((status == 429 || status >= 500) && attempt < 2)
                    {
                        await Task.Delay(700, outerCt).ConfigureAwait(false);
                        continue;
                    }

                    return last;
                }

                var text = ExtractContent(raw);
                if (string.IsNullOrWhiteSpace(text))
                    return TranslationResult.Fail(Loc.T("模型返回了空内容", "The model returned empty content"),
                        sw.ElapsedMilliseconds, status);

                return new TranslationResult(true, text.Trim(), null, sw.ElapsedMilliseconds, status);
            }
            catch (OperationCanceledException) when (outerCt.IsCancellationRequested)
            {
                return TranslationResult.Fail(Loc.T("已取消", "Cancelled"), sw.ElapsedMilliseconds);
            }
            catch (OperationCanceledException)
            {
                last = TranslationResult.Fail(
                    Loc.F("请求超时（{0}s）", "Request timed out after {0}s", s.Api.TimeoutSeconds),
                    sw.ElapsedMilliseconds);
            }
            catch (HttpRequestException ex)
            {
                // 把「不知道这样的主机」等系统错误映射成可执行提示（加速器 / VPN / 代理常见问题）。
                var explanation = NetworkDiagnostics.ExplainRequestFailure(ex, s.Api.BaseUrl);
                last = TranslationResult.Fail(explanation, sw.ElapsedMilliseconds);
                Log.Warn($"网络请求失败（第 {attempt} 次）：{ex.Message}");

                // DNS 解析失败是确定性错误，700 ms 后重试没有意义，直接返回并提示排查方向。
                if (NetworkDiagnostics.IsNameResolutionFailure(ex)) return last;
            }
            catch (Exception ex)
            {
                Log.Error("DeepSeek 请求异常: " + ex);
                return TranslationResult.Fail(Loc.T("请求异常：", "Request failed: ") + ex.Message,
                    sw.ElapsedMilliseconds);
            }

            if (attempt < 2) await Task.Delay(700, outerCt).ConfigureAwait(false);
        }

        return last;
    }

    /// <summary>
    /// 构造 chat/completions 请求体。思考开关使用互斥的两种字段：
    /// 关闭（默认）发送 thinking.type=disabled，避免隐藏思考拖慢翻译；
    /// 打开发送 reasoning_effort=high。
    /// </summary>
    internal static Dictionary<string, object?> BuildRequestBody(AppSettings s, string systemPrompt,
        object[] userContent)
    {
        var body = new Dictionary<string, object?>
        {
            ["model"] = s.Api.Model,
            ["messages"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["role"] = "system",
                    ["content"] = systemPrompt,
                },
                new Dictionary<string, object?>
                {
                    ["role"] = "user",
                    ["content"] = userContent,
                },
            },
            ["max_tokens"] = s.Api.MaxTokens,
            ["temperature"] = s.Api.Temperature,
            ["stream"] = false,
        };
        if (s.Api.EnableThinking)
        {
            body["reasoning_effort"] = "high";
        }
        else
        {
            body["thinking"] = new Dictionary<string, object?> { ["type"] = "disabled" };
        }

        return body;
    }

    private static string BuildEndpoint(string baseUrl)
    {
        var b = (baseUrl ?? "").Trim().TrimEnd('/');
        if (b.Length == 0) b = "https://api.deepseek.com";
        return b.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? b
            : b + "/chat/completions";
    }

    private static string? ExtractContent(string raw)
    {
        try
        {
            var node = JsonNode.Parse(raw);
            var content = node?["choices"]?[0]?["message"]?["content"];
            if (content is JsonValue v) return v.GetValue<string>();

            // 防御：内容为数组时拼接 text 片段
            if (content is JsonArray arr)
            {
                var sb = new StringBuilder();
                foreach (var item in arr)
                {
                    var t = item?["text"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(t)) sb.Append(t);
                }

                return sb.ToString();
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractError(string raw)
    {
        try
        {
            var node = JsonNode.Parse(raw);
            var msg = node?["error"]?["message"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(msg)) return msg;
            var detail = node?["message"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(detail)) return detail;
        }
        catch
        {
        }

        if (raw.Length > 300) raw = raw[..300] + "…";
        return string.IsNullOrWhiteSpace(raw) ? null : raw;
    }
}
