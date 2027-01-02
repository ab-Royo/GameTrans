using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GameTrans.Core;

public sealed record TranslationResult(bool Ok, string Text, string? Error, long ElapsedMs, int StatusCode,
    string? SourceText = null)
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
        CancellationToken ct, IProgress<string>? progress = null)
    {
        if (TranslationProviders.IsFree(s.Api.Provider))
            return await _free.TranslateImageAsync(png, s, ct, progress).ConfigureAwait(false);

        if (png is null || png.Length == 0) return TranslationResult.Fail(Loc.T("截图为空", "Screenshot is empty"));
        var target = ResolveTarget(s, apiKey, out var error);
        if (target == null) return TranslationResult.Fail(error!);

        // 两阶段管线开关：DeepSeek 默认开启；自定义接口默认关闭（各自在高级参数里可改）。
        // 自定义系统提示词是整段覆盖：始终保留旧版单次视觉调用，由用户提示词决定输出形式。
        bool twoStage = target.IsCustom
            ? s.Api.CurrentCustomApi?.TwoStagePipeline == true
            : s.Api.TwoStagePipeline;
        if (!string.IsNullOrWhiteSpace(s.Prompt.SystemPrompt) || !twoStage)
        {
            progress?.Report(Loc.T("请求中", "Requesting"));
            return await TranslateImageDirectAsync(png, s, target, ct).ConfigureAwait(false);
        }

        var sw = Stopwatch.StartNew();
        var mode = s.Prompt.OutputMode;

        // 第一阶段：只识别并转写画面里真实存在的文字，不要求翻译，模型没有“编台词”的任务动机。
        progress?.Report(Loc.T("识图中", "Recognizing image"));
        var recognize = await SendAsync(s, target, Prompts.RecognizeSystem(),
            BuildImageContent(png, target, Prompts.RecognizeInstruction()), isImage: true, ct)
            .ConfigureAwait(false);
        if (!recognize.Ok)
            return recognize with { ElapsedMs = sw.ElapsedMilliseconds };

        var sourceLines = ScreenTextPipeline.SourceLines(recognize.Text);
        if (sourceLines.Length == 0)
            return new TranslationResult(true, Loc.T("未识别到文字", "No readable text found"), null,
                sw.ElapsedMilliseconds, recognize.StatusCode, ScreenTextPipeline.NoTextToken);

        var sourceText = string.Join("\n", sourceLines);
        if (mode == "ocr")
            return new TranslationResult(true, sourceText, null, sw.ElapsedMilliseconds, recognize.StatusCode, sourceText);

        // 第二阶段：只把识别出的原文文本交给模型翻译，不再附带图片，杜绝凭空补行。
        progress?.Report(Loc.T("翻译中", "Translating"));
        bool missedCheck = !target.IsCustom && s.Api.MissedTranslationCheck;
        var translation = await TranslateRecognizedTextAsync(sourceText, sourceLines, s, target, ct, progress,
                missedCheck)
            .ConfigureAwait(false);
        if (!translation.Ok)
            return TranslationResult.Fail(translation.Error ?? Loc.T("翻译失败", "Translation failed"),
                sw.ElapsedMilliseconds, translation.StatusCode) with { SourceText = sourceText };

        string finalText;
        if (mode == "bilingual")
            finalText = ScreenTextPipeline.BuildBilingual(sourceLines, translation.Lines!) ?? translation.Text;
        else
            finalText = translation.Lines is { Length: > 0 } ? string.Join("\n", translation.Lines) : translation.Text;

        return new TranslationResult(true, finalText, null, sw.ElapsedMilliseconds, translation.StatusCode,
            sourceText);
    }

    /// <summary>旧版单次视觉调用：仅在用户整段覆盖了自定义系统提示词时使用。</summary>
    private async Task<TranslationResult> TranslateImageDirectAsync(byte[] png, AppSettings s, AiTarget target,
        CancellationToken ct)
    {
        var content = BuildImageContent(png, target, Prompts.ImageInstruction(s));
        return await SendAsync(s, target, Prompts.System(s), content, isImage: true, ct)
            .ConfigureAwait(false);
    }

    private static object[] BuildImageContent(byte[] png, AiTarget target, string instruction)
    {
        var b64 = Convert.ToBase64String(png);
        var imageUrl = new Dictionary<string, object?>
        {
            ["url"] = "data:image/png;base64," + b64,
        };

        if (!target.IsCustom)
        {
            // DeepSeek 画面识别默认 auto：F8 选区常见宽扁聊天条（如 940x160），auto 容易降采样，
            // 小字看不清就会漏译或乱猜；识别阶段按 high 发送以保留文字细节。
            imageUrl["detail"] = target.ScreenshotDetail == "auto" ? "high" : target.ScreenshotDetail;
        }
        else if (target.ScreenshotDetail != "auto")
        {
            // 自定义接口对 detail 字段支持不一：auto 时省略，明确选了档位才发送。
            imageUrl["detail"] = target.ScreenshotDetail;
        }

        return new object[]
        {
            new Dictionary<string, object?>
            {
                ["type"] = "text",
                ["text"] = instruction,
            },
            new Dictionary<string, object?>
            {
                ["type"] = "image_url",
                ["image_url"] = imageUrl,
            },
        };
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

    private sealed record TextStageResult(bool Ok, string Text, string? Error, int StatusCode, string[]? Lines);

    /// <summary>
    /// 第二阶段：只翻译识别出的原文文本。批量请求要求逐行一一对应；行数不一致时回退逐行翻译；
    /// 对仍然照抄外语的行补译一次，解决“有外语不翻译”。
    /// </summary>
    private async Task<TextStageResult> TranslateRecognizedTextAsync(string sourceText, string[] sourceLines,
        AppSettings s, AiTarget target, CancellationToken ct, IProgress<string>? progress, bool missedCheck)
    {
        var system = Prompts.ScreenTextSystem(s);
        var instruction = Prompts.ScreenTranslateInstruction(s, sourceLines.Length);
        var batch = await SendAsync(s, target, system,
                new object[] { TextBlock(instruction + "\n\n" + sourceText) }, isImage: false, ct)
            .ConfigureAwait(false);
        if (!batch.Ok)
            return new TextStageResult(false, "", batch.Error, batch.StatusCode, null);

        var lines = ScreenTextPipeline.TranslationLines(batch.Text);
        if (lines.Length == sourceLines.Length)
        {
            for (int i = 0; i < lines.Length; i++)
                lines[i] = ScreenTextPipeline.StripEchoedSource(lines[i], sourceLines[i]);

            // 漏译校验默认关闭：只有明确开启时才逐行检测并补译，避免额外请求与延迟。
            if (missedCheck)
            {
                var missed = Enumerable.Range(0, sourceLines.Length)
                    .Where(i => ScreenTextPipeline.LooksUntranslated(sourceLines[i], lines[i], s.Prompt.TargetLanguage))
                    .ToArray();
                if (missed.Length > 0)
                {
                    progress?.Report(Loc.T("翻译中", "Translating"));
                    await RetranslateLinesAsync(sourceLines, lines, missed, s, target, ct).ConfigureAwait(false);
                }
            }

            return new TextStageResult(true, string.Join("\n", lines), null, batch.StatusCode, lines);
        }

        // 行数不一致：无法与原文一一对应，逐行翻译（最多 4 路并行）保证不丢行、不改行序。
        progress?.Report(Loc.T("翻译中", "Translating"));
        var perLine = new string[sourceLines.Length];
        var errors = new List<string>();
        using (var gate = new SemaphoreSlim(4))
        {
            var tasks = Enumerable.Range(0, sourceLines.Length).Select(async i =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var one = await TranslateLineAsync(sourceLines[i], strict: false, s, target, ct)
                        .ConfigureAwait(false);
                    if (!one.Ok)
                    {
                        lock (errors) errors.Add(one.Error ?? Loc.T("翻译失败", "Translation failed"));
                        return;
                    }

                    perLine[i] = ScreenTextPipeline.StripEchoedSource(one.Text, sourceLines[i]);
                }
                finally
                {
                    gate.Release();
                }
            }).ToArray();
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        if (errors.Count > 0)
            return new TextStageResult(false, "", errors[0], batch.StatusCode, null);
        return new TextStageResult(true, string.Join("\n", perLine), null, batch.StatusCode, perLine);
    }

    /// <summary>对仍照抄外语的行做一次单行补译；补译失败时保留已有译文。</summary>
    private async Task RetranslateLinesAsync(string[] sourceLines, string[] lines, int[] indexes,
        AppSettings s, AiTarget target, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(indexes.Select(async i =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var one = await TranslateLineAsync(sourceLines[i], strict: true, s, target, ct).ConfigureAwait(false);
                if (!one.Ok) return;
                var t = ScreenTextPipeline.StripEchoedSource(one.Text, sourceLines[i]);
                if (t.Length > 0) lines[i] = t;
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);
    }

    private async Task<TranslationResult> TranslateLineAsync(string line, bool strict, AppSettings s, AiTarget target,
        CancellationToken ct)
    {
        var content = new object[] { TextBlock(Prompts.ScreenTranslateLineInstruction(s, line, strict)) };
        return await SendAsync(s, target, Prompts.ScreenTextSystem(s), content, isImage: false, ct)
            .ConfigureAwait(false);
    }

    private static Dictionary<string, object?> TextBlock(string text) =>
        new() { ["type"] = "text", ["text"] = text };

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
