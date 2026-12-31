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
/// AI 翻译客户端（OpenAI 兼容 Chat Completions）：DeepSeek 与自定义 AI 共用同一格式，
/// POST {base}/chat/completions，content 为 block 数组，image_url 支持 data URL；
/// Google / 微软免费模式分发给 <see cref="FreeTranslateClient"/>。
/// </summary>
public sealed class DeepSeekClient
{
    private readonly FreeTranslateClient _free = new();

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
        if (TranslationProviders.IsFree(s.Api.Provider))
            return await _free.TranslateImageAsync(png, s, ct).ConfigureAwait(false);

        if (png is null || png.Length == 0) return TranslationResult.Fail(Loc.T("截图为空", "Screenshot is empty"));
        var target = ResolveTarget(s, apiKey, out var error);
        if (target == null) return TranslationResult.Fail(error!);

        var b64 = Convert.ToBase64String(png);
        var imageUrl = new Dictionary<string, object?>
        {
            ["url"] = "data:image/png;base64," + b64,
        };
        // 自定义接口对 detail 字段支持不一：auto 时省略，明确选了档位才发送。
        if (!target.IsCustom || target.ScreenshotDetail != "auto")
            imageUrl["detail"] = target.ScreenshotDetail;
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
                ["image_url"] = imageUrl,
            },
        };

        return await SendAsync(s, target, Prompts.System(s), content, isImage: true, ct)
            .ConfigureAwait(false);
    }

    public async Task<TranslationResult> TranslateTextAsync(string text, AppSettings s, string apiKey,
        CancellationToken ct)
    {
        if (TranslationProviders.IsFree(s.Api.Provider))
            return await _free.TranslateTextAsync(text, s, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(text))
            return TranslationResult.Fail(Loc.T("没有输入内容", "Nothing to translate"));
        var target = ResolveTarget(s, apiKey, out var error);
        if (target == null) return TranslationResult.Fail(error!);

        // F9 输入翻译：方向由 Prompt.Input* 决定（默认 中文 → 英文）
        var content = new object[]
        {
            new Dictionary<string, object?>
            {
                ["type"] = "text",
                ["text"] = Prompts.TextInstruction(s) + "\n\n" + text.Trim(),
            },
        };

        return await SendAsync(s, target, Prompts.TextSystem(s), content, isImage: false, ct)
            .ConfigureAwait(false);
    }

    public async Task<TranslationResult> TestAsync(AppSettings s, string apiKey, CancellationToken ct)
    {
        if (TranslationProviders.IsFree(s.Api.Provider))
            return await _free.TestAsync(s, ct).ConfigureAwait(false);

        var target = ResolveTarget(s, apiKey, out var error);
        if (target == null) return TranslationResult.Fail(error!);

        const string probe = "请只回复两个字：正常";
        var content = new object[]
        {
            new Dictionary<string, object?> { ["type"] = "text", ["text"] = probe },
        };

        return await SendAsync(s, target, Prompts.TextSystem(s), content, isImage: false, ct)
            .ConfigureAwait(false);
    }

    /// <summary>一次 AI 请求的实际目标：DeepSeek 用顶层配置，自定义 AI 用当前选中的接口配置。</summary>
    internal sealed record AiTarget(string BaseUrl, string Model, string ApiKey, bool IsCustom,
        int MaxTokens, double Temperature, int TimeoutSeconds, string ScreenshotDetail, bool EnableThinking);

    /// <summary>
    /// 解析当前引擎的请求目标并做前置校验；校验不过返回 null 并给出中文错误说明。
    /// 自定义接口的 Key 在此从 DPAPI 密文解密（仅内存），本地接口允许无 Key。
    /// </summary>
    private static AiTarget? ResolveTarget(AppSettings s, string deepSeekApiKey, out string? error)
    {
        error = null;
        if (!TranslationProviders.IsCustom(s.Api.Provider))
        {
            var deepSeekUrl = string.IsNullOrWhiteSpace(s.Api.BaseUrl)
                ? ApiSites.Resolve(s.Api.Site).BaseUrl
                : s.Api.BaseUrl.Trim();
            // DeepSeek 的自定义网关同样不能经明文 HTTP 携带 API Key。
            if (!CustomApiProfile.IsSecureUrl(deepSeekUrl))
            {
                error = Loc.T("DeepSeek 接口地址不是 HTTPS：为防止 API Key 明文外泄，远程接口必须使用 https:// 地址（本地接口可用 http://localhost）。请到设置里修改接口地址",
                    "The DeepSeek API URL does not use HTTPS. To keep the API key from leaking in plain text, remote APIs must use an https:// URL (local APIs may use http://localhost). Fix the URL in Settings.");
                return null;
            }

            if (string.IsNullOrWhiteSpace(deepSeekApiKey))
            {
                error = Loc.T("未配置 API Key，请到设置里填写",
                    "No API key configured. Open Settings to add one.");
                return null;
            }

            return new AiTarget(deepSeekUrl, s.Api.Model, deepSeekApiKey.Trim(), IsCustom: false,
                s.Api.MaxTokens, s.Api.Temperature, s.Api.TimeoutSeconds, s.Api.ScreenshotDetail,
                s.Api.EnableThinking);
        }

        var profile = s.Api.CurrentCustomApi;
        if (profile == null)
        {
            error = Loc.T("还没有自定义 AI 接口：请到设置 → 模型接口 → 自定义 AI 接口里添加一个",
                "No custom AI API yet. Add one under Settings → Model API → Custom AI APIs.");
            return null;
        }

        if (!profile.IsConfigured)
        {
            error = Loc.F("自定义接口「{0}」还没填完整：请在设置里补上 Base URL 和模型名",
                "Custom API \"{0}\" is incomplete: fill in its Base URL and model name in Settings.",
                profile.DisplayName);
            return null;
        }

        // 远程自定义接口强制 HTTPS：HTTP 明文会把 API Key 暴露给中间人；
        // 本机回环（本地 Ollama）允许 HTTP。旧配置里已保存的 http 远程地址在此拦截。
        if (!profile.IsUrlSecure)
        {
            error = Loc.F("自定义接口「{0}」的地址不是 HTTPS：为防止 API Key 明文外泄，远程接口必须使用 https:// 地址（本地接口如 Ollama 可用 http://localhost）。请到设置里修改接口地址",
                "Custom API \"{0}\" does not use HTTPS. To keep the API key from leaking in plain text, remote APIs must use an https:// URL (local APIs such as Ollama may use http://localhost). Fix the URL in Settings.",
                profile.DisplayName);
            return null;
        }

        var key = SettingsStore.ReadCustomApiKey(profile);
        if (string.IsNullOrWhiteSpace(key) && !profile.IsLocal)
        {
            error = Loc.F("自定义接口「{0}」未填写 API Key，请到设置里填写（本地接口如 Ollama 可不填）",
                "Custom API \"{0}\" has no API key. Add one in Settings (local APIs such as Ollama may skip it).",
                profile.DisplayName);
            return null;
        }

        return new AiTarget(profile.BaseUrl, profile.Model, key.Trim(), IsCustom: true,
            profile.MaxTokens, profile.Temperature, profile.TimeoutSeconds, profile.ScreenshotDetail,
            profile.EnableThinking);
    }

    private async Task<TranslationResult> SendAsync(AppSettings s, AiTarget target, string systemPrompt,
        object[] userContent, bool isImage, CancellationToken outerCt)
    {
        var sw = Stopwatch.StartNew();
        int attempt = 0;
        TranslationResult last = TranslationResult.Fail(Loc.T("未知错误", "Unknown error"));

        while (attempt < 2)
        {
            attempt++;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(target.TimeoutSeconds));

            try
            {
                var body = BuildRequestBody(s, target, systemPrompt, userContent);

                using var req = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(target.BaseUrl));
                if (target.ApiKey.Length > 0)
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", target.ApiKey);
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
                    if (isImage && target.IsCustom && LooksLikeVisionUnsupported(status, msg))
                        msg += Loc.T("（可能是该模型不支持图片输入：F8 画面翻译需要视觉模型，请换一个支持看图的模型，或改用 Google / 微软免费翻译）",
                            " (the model may not support image input: F8 screen translation needs a vision model; pick one that can read images, or use Google / Microsoft free modes)");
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
                    Loc.F("请求超时（{0}s）", "Request timed out after {0}s", target.TimeoutSeconds),
                    sw.ElapsedMilliseconds);
            }
            catch (HttpRequestException ex)
            {
                // 把「不知道这样的主机」等系统错误映射成可执行提示（加速器 / VPN / 代理常见问题）。
                var explanation = NetworkDiagnostics.ExplainRequestFailure(ex, target.BaseUrl);
                last = TranslationResult.Fail(explanation, sw.ElapsedMilliseconds);
                Log.Warn($"网络请求失败（第 {attempt} 次）：{ex.Message}");

                // DNS 解析失败是确定性错误，700 ms 后重试没有意义，直接返回并提示排查方向。
                if (NetworkDiagnostics.IsNameResolutionFailure(ex)) return last;
            }
            catch (Exception ex)
            {
                Log.Error("AI 请求异常: " + ex);
                return TranslationResult.Fail(Loc.T("请求异常：", "Request failed: ") + ex.Message,
                    sw.ElapsedMilliseconds);
            }

            if (attempt < 2) await Task.Delay(700, outerCt).ConfigureAwait(false);
        }

        return last;
    }

    /// <summary>
    /// 构造 chat/completions 请求体。DeepSeek 的思考开关使用互斥的两种字段：
    /// 关闭（默认）发送 thinking.type=disabled，避免隐藏思考拖慢翻译；
    /// 打开发送 reasoning_effort=high。自定义接口不发送这两个 DeepSeek 专有字段，
    /// 避免被对方以未知参数拒绝。
    /// </summary>
    internal static Dictionary<string, object?> BuildRequestBody(AppSettings s, AiTarget target,
        string systemPrompt, object[] userContent)
    {
        var body = new Dictionary<string, object?>
        {
            ["model"] = target.Model,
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
            ["max_tokens"] = target.MaxTokens,
            ["temperature"] = target.Temperature,
            ["stream"] = false,
        };
        if (!target.IsCustom)
        {
            if (target.EnableThinking)
            {
                body["reasoning_effort"] = "high";
            }
            else
            {
                body["thinking"] = new Dictionary<string, object?> { ["type"] = "disabled" };
            }
        }
        else if (target.EnableThinking)
        {
            // 自定义 AI 仅在用户明确开启时发送；不发送 DeepSeek 专用的 thinking 字段。
            body["reasoning_effort"] = "high";
        }

        return body;
    }

    /// <summary>粗判「模型不支持图片」类错误：400/404/422 且报错提到图片/视觉/多模态等关键词。</summary>
    private static bool LooksLikeVisionUnsupported(int status, string message)
    {
        if (status is not (400 or 404 or 422)) return false;
        var m = message.ToLowerInvariant();
        return m.Contains("image") || m.Contains("vision") || m.Contains("multimodal")
               || m.Contains("multi-modal") || m.Contains("图片") || m.Contains("视觉")
               || m.Contains("content type") || m.Contains("unsupported");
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
