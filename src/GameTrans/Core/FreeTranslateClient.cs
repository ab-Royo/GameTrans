using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace GameTrans.Core;

/// <summary>
/// 翻译引擎选择：deepseek=DeepSeek AI（需 Key）；google/microsoft=免费文本翻译（免 Key）；
/// custom=自定义 AI（OpenAI 兼容接口，可保存多个，当前选中的那个生效）。
/// </summary>
public static class TranslationProviders
{
    public const string DeepSeek = "deepseek";
    public const string Google = "google";
    public const string Microsoft = "microsoft";
    public const string Custom = "custom";

    public static readonly string[] All = { DeepSeek, Google, Microsoft, Custom };

    public static string Normalize(string? value)
    {
        var v = (value ?? "").Trim().ToLowerInvariant();
        return v is Google or Microsoft or Custom ? v : DeepSeek;
    }

    public static bool IsFree(string? value) =>
        Normalize(value) is Google or Microsoft;

    public static bool IsCustom(string? value) => Normalize(value) == Custom;

    /// <summary>免费翻译只做文本翻译，不读取 F9 语言风格、术语表和自定义提示词。</summary>
    public static bool SupportsPromptFeatures(string? value) => !IsFree(value);

    /// <summary>DeepSeek 已配置 Key 且接口地址符合 HTTPS 要求。</summary>
    public static bool IsDeepSeekReady(AppSettings s) =>
        !string.IsNullOrWhiteSpace(SettingsStore.ReadApiKey(s)) &&
        CustomApiProfile.IsSecureUrl(s.Api.BaseUrl);

    /// <summary>自定义接口已填写完整、地址安全且有 Key（本地接口可免 Key）。</summary>
    public static bool IsCustomApiReady(CustomApiProfile? profile) =>
        profile is { IsConfigured: true } && profile.IsUrlSecure &&
        (profile.IsLocal || !string.IsNullOrWhiteSpace(SettingsStore.ReadCustomApiKey(profile)));

    /// <summary>
    /// 循环切换的下一个引擎：DeepSeek → Google 免费 → 微软免费 → 自定义 AI → DeepSeek…
    /// 没有已保存的自定义接口时跳过自定义一档，保持原三引擎循环。
    /// </summary>
    public static string Next(string? value, bool hasCustom = true) => Normalize(value) switch
    {
        DeepSeek => Google,
        Google => Microsoft,
        Microsoft => hasCustom ? Custom : DeepSeek,
        _ => DeepSeek,
    };

    /// <summary>状态栏显示名：免费模式显示引擎名，自定义显示接口名，DeepSeek 模式显示模型名。</summary>
    public static string EngineLabel(AppSettings s) => Normalize(s.Api.Provider) switch
    {
        DeepSeek => s.Api.Model,
        Custom => Display(s),
        _ => Display(s.Api.Provider),
    };

    /// <summary>引擎显示名（带用户可见的能力备注）：下拉、托盘与提示等处用。</summary>
    public static string Display(string? value) => Normalize(value) switch
    {
        Google => Loc.T("Google 免费翻译（效果差）（需外网）",
            "Google Translate (free) (lower quality) (needs proxy)"),
        Microsoft => Loc.T("微软免费翻译（效果差）", "Microsoft Translator (free) (lower quality)"),
        Custom => Loc.T("自定义 AI", "Custom AI"),
        _ => Loc.T("DeepSeek AI（默认）（推荐）", "DeepSeek AI (default) (recommended)"),
    };

    /// <summary>不带能力备注的短名称，用于已有完整说明的句子内部。</summary>
    public static string ShortDisplay(string? value) => Normalize(value) switch
    {
        Google => Loc.T("Google 免费翻译", "Google Translate (free)"),
        Microsoft => Loc.T("微软免费翻译", "Microsoft Translator (free)"),
        Custom => Loc.T("自定义 AI", "Custom AI"),
        _ => Loc.T("DeepSeek AI", "DeepSeek AI"),
    };

    /// <summary>
    /// 网络诊断 / 启动页应探测的当前引擎端点：切换模型后诊断必须跟随新引擎，
    /// 不能仍固定探测 DeepSeek。自定义接口未配置地址时回落 DeepSeek 端点（仅作连通性参考）。
    /// </summary>
    public static string ProbeBaseUrl(AppSettings s) => Normalize(s.Api.Provider) switch
    {
        Google => "https://translate.googleapis.com",
        Microsoft => "https://edge.microsoft.com",
        Custom => string.IsNullOrWhiteSpace(s.Api.CurrentCustomApi?.BaseUrl)
            ? s.Api.BaseUrl
            : s.Api.CurrentCustomApi!.BaseUrl,
        _ => s.Api.BaseUrl,
    };

    /// <summary>带具体接口名的显示名：气泡 / 托盘 / 状态栏用，如「自定义 AI（Gemini）」。</summary>
    public static string Display(AppSettings s)
    {
        if (!IsCustom(s.Api.Provider)) return Display(s.Api.Provider);
        var profile = s.Api.CurrentCustomApi;
        return profile == null
            ? Display(Custom)
            : Loc.F("自定义 AI（{0}）", "Custom AI ({0})", profile.DisplayName);
    }
}

/// <summary>
/// 免费翻译模式：Google / 微软都只能翻译文本、不能看图，
/// 画面翻译先用 Windows 自带 OCR（Windows.Media.Ocr）认字，再把文本发给免费端点。
/// 走系统代理（HttpClient 默认行为），不硬编码任何代理；免密钥。
/// </summary>
public sealed class FreeTranslateClient
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(8),
    })
    {
        Timeout = Timeout.InfiniteTimeSpan, // 由每次请求的 CTS 控制
    };

    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0";

    /// <summary>F8 画面翻译：OCR 认字 → 免费文本翻译。输出模式与 DeepSeek 模式保持一致。</summary>
    public async Task<TranslationResult> TranslateImageAsync(byte[] png, AppSettings s, CancellationToken ct,
        IProgress<string>? progress = null)
    {
        var sw = Stopwatch.StartNew();
        if (png is null || png.Length == 0)
            return TranslationResult.Fail(Loc.T("截图为空", "Screenshot is empty"));

        string ocrText;
        try
        {
            progress?.Report(Loc.T("识图中", "Recognizing image"));
            ocrText = await OcrAsync(png, s.Prompt.SourceLanguage, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return TranslationResult.Fail(Loc.T("已取消", "Cancelled"), sw.ElapsedMilliseconds);
        }
        catch (OcrUnavailableException ex)
        {
            return TranslationResult.Fail(ex.Message, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            Log.Error("OCR 异常: " + ex);
            return TranslationResult.Fail(
                Loc.T("OCR 识别失败：", "OCR failed: ") + ex.Message, sw.ElapsedMilliseconds);
        }

        if (string.IsNullOrWhiteSpace(ocrText))
            return TranslationResult.Fail(
                Loc.T("没有识别到文字：请确认选区里有清晰文字，或在设置里把源语言选成游戏实际语言",
                    "No text recognized. Check the capture region, or set the source language to the game's language."),
                sw.ElapsedMilliseconds);

        Log.Info("F8 OCR 识别原文:\n" + ocrText.Trim());
        if (s.Prompt.OutputMode == "ocr")
            return new TranslationResult(true, ocrText.Trim(), null, sw.ElapsedMilliseconds, 200);

        progress?.Report(Loc.T("翻译中", "Translating"));
        if (s.Prompt.OutputMode == "bilingual")
        {
            var lines = ocrText.Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToArray();
            var pairs = new List<string>();
            foreach (var line in lines)
            {
                var one = await TranslateTextCoreAsync(line, s.Prompt.SourceLanguage,
                    s.Prompt.TargetLanguage, s, ct).ConfigureAwait(false);
                if (!one.Ok) return one with { ElapsedMs = sw.ElapsedMilliseconds };
                pairs.Add(line + " ⇢ " + one.Text.Trim());
            }

            return new TranslationResult(true, string.Join("\n", pairs), null,
                sw.ElapsedMilliseconds, 200);
        }

        var r = await TranslateTextCoreAsync(ocrText, s.Prompt.SourceLanguage,
            s.Prompt.TargetLanguage, s, ct).ConfigureAwait(false);
        return r with { ElapsedMs = sw.ElapsedMilliseconds };
    }

    /// <summary>F9 输入翻译：方向与 DeepSeek 模式一致（默认 中文 → 英文）。</summary>
    public async Task<TranslationResult> TranslateTextAsync(string text, AppSettings s, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text))
            return TranslationResult.Fail(Loc.T("没有输入内容", "Nothing to translate"));
        if (s.Prompt.OutputMode == "ocr")
            return new TranslationResult(true, text.Trim(), null, 0, 200);

        return await TranslateTextCoreAsync(text.Trim(), s.Prompt.InputSourceLanguage,
            s.Prompt.InputTargetLanguage, s, ct).ConfigureAwait(false);
    }

    /// <summary>设置页「测试连接」：免费模式发一句短文本验证端点可达。</summary>
    public async Task<TranslationResult> TestAsync(AppSettings s, CancellationToken ct)
    {
        var r = await TranslateTextCoreAsync("hello", Languages.English, Languages.Chinese, s, ct)
            .ConfigureAwait(false);
        return r;
    }

    private async Task<TranslationResult> TranslateTextCoreAsync(string text, string source,
        string target, AppSettings s, CancellationToken outerCt)
    {
        var sw = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(10, s.Api.TimeoutSeconds)));
        var ct = timeoutCts.Token;

        try
        {
            // 长文本按行分块，避免单次请求 URL / 请求体过长（中文 URL 编码后每字约 9 字节，块不宜过大）。
            var chunks = ChunkByLines(text, 600);
            var parts = new List<string>();
            foreach (var chunk in chunks)
            {
                var translated = TranslationProviders.Normalize(s.Api.Provider) == TranslationProviders.Microsoft
                    ? await MicrosoftTranslateAsync(chunk, source, target, ct).ConfigureAwait(false)
                    : await GoogleTranslateAsync(chunk, source, target, ct).ConfigureAwait(false);
                parts.Add(translated);
            }

            var result = string.Join("\n", parts).Trim();
            if (result.Length == 0)
                return TranslationResult.Fail(
                    Loc.T("翻译服务返回了空内容", "The translation service returned empty content"),
                    sw.ElapsedMilliseconds);
            return new TranslationResult(true, result, null, sw.ElapsedMilliseconds, 200);
        }
        catch (OperationCanceledException) when (outerCt.IsCancellationRequested)
        {
            return TranslationResult.Fail(Loc.T("已取消", "Cancelled"), sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            return TranslationResult.Fail(
                Loc.T("请求超时：免费翻译端点连不上，请检查网络/代理节点",
                    "Request timed out. Check your network/proxy."),
                sw.ElapsedMilliseconds);
        }
        catch (FreeTranslateException ex)
        {
            return TranslationResult.Fail(ex.Message, sw.ElapsedMilliseconds, ex.StatusCode);
        }
        catch (HttpRequestException ex)
        {
            Log.Warn("免费翻译网络请求失败：" + ex.Message);
            var hint = TranslationProviders.Normalize(s.Api.Provider) == TranslationProviders.Google
                ? Loc.T("连不上 Google 翻译：请确认代理节点可用（Google 需走代理），或改用微软免费翻译",
                    "Cannot reach Google Translate. Check your proxy, or switch to Microsoft (free).")
                : Loc.T("连不上微软翻译：请检查网络/代理节点",
                    "Cannot reach Microsoft Translator. Check your network/proxy.");
            return TranslationResult.Fail(hint, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            Log.Error("免费翻译异常: " + ex);
            return TranslationResult.Fail(
                Loc.T("请求异常：", "Request failed: ") + ex.Message, sw.ElapsedMilliseconds);
        }
    }

    private static List<string> ChunkByLines(string text, int maxChars)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();
        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            // 单行本身超长时硬切，避免一块仍超过端点 URL 长度上限。
            var pieces = new List<string>();
            for (int i = 0; i < rawLine.Length; i += maxChars)
                pieces.Add(rawLine.Substring(i, Math.Min(maxChars, rawLine.Length - i)));
            if (pieces.Count == 0) pieces.Add("");
            foreach (var line in pieces)
            {
            if (current.Length > 0 && current.Length + line.Length + 1 > maxChars)
            {
                chunks.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0) current.Append('\n');
            current.Append(line);
            }
        }

        if (current.Length > 0) chunks.Add(current.ToString());
        if (chunks.Count == 0) chunks.Add(text);
        return chunks;
    }

    // ---------------- Google 免费端点 ----------------

    private static string GoogleLang(string code, bool isSource) => Languages.Normalize(code) switch
    {
        Languages.Chinese => "zh-CN",
        Languages.English => "en",
        Languages.Korean => "ko",
        Languages.Japanese => "ja",
        Languages.Russian => "ru",
        _ => isSource ? "auto" : "zh-CN",
    };

    private static async Task<string> GoogleTranslateAsync(string text, string source, string target,
        CancellationToken ct)
    {
        // 主端点 gtx；被限流/返回验证页时切 clients5 备用端点。
        try
        {
            var result = await GoogleGtxAsync(text, source, target, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(result)) return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 落到备用端点
        }

        return await GoogleClients5Async(text, source, target, ct).ConfigureAwait(false);
    }

    private static async Task<string> GoogleGtxAsync(string text, string source, string target,
        CancellationToken ct)
    {
        var url = "https://translate.googleapis.com/translate_a/single?client=gtx"
                  + "&sl=" + Uri.EscapeDataString(GoogleLang(source, isSource: true))
                  + "&tl=" + Uri.EscapeDataString(GoogleLang(target, isSource: false))
                  + "&dt=t&q=" + Uri.EscapeDataString(text);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd(UserAgent);
        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new FreeTranslateException(
                Loc.F("Google 翻译请求失败（HTTP {0}），请稍后再试或换微软免费翻译",
                    "Google Translate failed (HTTP {0}). Retry later or switch to Microsoft (free).",
                    (int)resp.StatusCode),
                (int)resp.StatusCode);

        // 返回形如 [[["译文","原文",null,null,10],...],null,"en",...]
        var root = JsonNode.Parse(raw) as JsonArray;
        var segments = root?[0] as JsonArray;
        if (segments == null) return "";
        var sb = new StringBuilder();
        foreach (var seg in segments)
        {
            var piece = (seg as JsonArray)?[0]?.GetValue<string>();
            if (!string.IsNullOrEmpty(piece)) sb.Append(piece);
        }

        return sb.ToString();
    }

    private static async Task<string> GoogleClients5Async(string text, string source, string target,
        CancellationToken ct)
    {
        var url = "https://clients5.google.com/translate_a/t?client=dict-chrome-ex"
                  + "&sl=" + Uri.EscapeDataString(GoogleLang(source, isSource: true))
                  + "&tl=" + Uri.EscapeDataString(GoogleLang(target, isSource: false))
                  + "&q=" + Uri.EscapeDataString(text);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd(UserAgent);
        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new FreeTranslateException(
                Loc.F("Google 翻译请求失败（HTTP {0}），请稍后再试或换微软免费翻译",
                    "Google Translate failed (HTTP {0}). Retry later or switch to Microsoft (free).",
                    (int)resp.StatusCode),
                (int)resp.StatusCode);

        // 返回形如 ["译文"] 或 [["译文","en"]]
        try
        {
            var root = JsonNode.Parse(raw) as JsonArray;
            var first = root?[0];
            if (first is JsonValue v) return v.GetValue<string>();
            if (first is JsonArray arr && arr.Count > 0)
                return arr[0]?.GetValue<string>() ?? "";
            return "";
        }
        catch (Exception ex) when (ex is not FreeTranslateException)
        {
            throw new FreeTranslateException(
                Loc.T("Google 翻译返回内容无法解析", "Could not parse Google Translate response"), 0);
        }
    }

    // ---------------- 微软免费端点（Edge 翻译） ----------------

    private static string MicrosoftLang(string code) => Languages.Normalize(code) switch
    {
        Languages.Chinese => "zh-Hans",
        Languages.English => "en",
        Languages.Korean => "ko",
        Languages.Japanese => "ja",
        Languages.Russian => "ru",
        _ => "",
    };

    private static async Task<string> MicrosoftTranslateAsync(string text, string source, string target,
        CancellationToken ct)
    {
        // Edge 浏览器内置翻译端点：免令牌、免密钥，请求体为字符串数组。
        var to = MicrosoftLang(target);
        if (to.Length == 0) to = "zh-Hans";
        var from = MicrosoftLang(source);
        var url = "https://edge.microsoft.com/translate/translatetext"
                  + "?to=" + Uri.EscapeDataString(to)
                  + "&isEnterpriseClient=false"
                  + (from.Length > 0 ? "&from=" + Uri.EscapeDataString(from) : "");

        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.UserAgent.ParseAdd(UserAgent);
        req.Content = new StringContent(JsonSerializer.Serialize(new[] { text }),
            Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new FreeTranslateException(
                Loc.F("微软翻译请求失败（HTTP {0}），请稍后再试或换 Google 免费翻译",
                    "Microsoft Translator failed (HTTP {0}). Retry later or switch to Google (free).",
                    (int)resp.StatusCode),
                (int)resp.StatusCode);

        try
        {
            var root = JsonNode.Parse(raw) as JsonArray;
            var translated = root?[0]?["translations"]?[0]?["text"]?.GetValue<string>();
            return translated ?? "";
        }
        catch (Exception ex) when (ex is not FreeTranslateException)
        {
            throw new FreeTranslateException(
                Loc.T("微软翻译返回内容无法解析", "Could not parse Microsoft Translator response"), 0);
        }
    }

    // ---------------- Windows OCR ----------------

    private sealed class OcrUnavailableException(string message) : Exception(message);

    private sealed class FreeTranslateException(string message, int statusCode) : Exception(message)
    {
        public int StatusCode { get; } = statusCode;
    }

    private static string[] OcrLanguageTags(string source) =>
        Languages.Normalize(source) switch
        {
            Languages.English => new[] { "en-US", "en" },
            Languages.Japanese => new[] { "ja", "ja-JP" },
            Languages.Korean => new[] { "ko", "ko-KR" },
            Languages.Russian => new[] { "ru", "ru-RU" },
            Languages.Chinese => new[] { "zh-Hans-CN", "zh-Hans", "zh-CN" },
            // 自动：英文优先，其次日文等；多个引擎都试，取识别质量分最高的结果。
            _ => new[] { "en-US", "ja", "ko", "ru", "zh-Hans-CN" },
        };

    /// <summary>按 Windows OCR 的最大图像边长等比缩小，避免大选区直接抛异常。</summary>
    internal static (uint Width, uint Height) FitOcrSize(uint width, uint height, uint maxDimension)
    {
        if (width == 0 || height == 0 || maxDimension == 0 ||
            (width <= maxDimension && height <= maxDimension))
            return (width, height);

        double scale = Math.Min((double)maxDimension / width, (double)maxDimension / height);
        return ((uint)Math.Max(1, Math.Floor(width * scale)),
            (uint)Math.Max(1, Math.Floor(height * scale)));
    }

    private static async Task<string> OcrAsync(byte[] png, string source, CancellationToken ct)
    {
        SoftwareBitmap bitmap;
        using (var stream = new InMemoryRandomAccessStream())
        {
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(png);
                await writer.StoreAsync();
                writer.DetachStream();
            }

            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var (scaledWidth, scaledHeight) = FitOcrSize(
                decoder.PixelWidth, decoder.PixelHeight, OcrEngine.MaxImageDimension);
            if (scaledWidth != decoder.PixelWidth || scaledHeight != decoder.PixelHeight)
            {
                var transform = new BitmapTransform
                {
                    ScaledWidth = scaledWidth,
                    ScaledHeight = scaledHeight,
                };
                bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.IgnoreExifOrientation,
                    ColorManagementMode.DoNotColorManage);
            }
            else
            {
                var decoded = await decoder.GetSoftwareBitmapAsync();
                if (decoded.BitmapPixelFormat == BitmapPixelFormat.Bgra8)
                {
                    bitmap = decoded;
                }
                else
                {
                    bitmap = SoftwareBitmap.Convert(decoded, BitmapPixelFormat.Bgra8,
                        BitmapAlphaMode.Premultiplied);
                    decoded.Dispose();
                }
            }
        }

        using (bitmap)
        {
            var tags = OcrLanguageTags(source);
            var available = OcrEngine.AvailableRecognizerLanguages
                .Select(l => l.LanguageTag)
                .ToArray();

            string bestText = "";
            int bestScore = -1;
            bool anyEngine = false;

            foreach (var tag in tags)
            {
                ct.ThrowIfCancellationRequested();
                var language = new Language(tag);
                if (!OcrEngine.IsLanguageSupported(language)) continue;
                var engine = OcrEngine.TryCreateFromLanguage(language);
                if (engine == null) continue;
                anyEngine = true;

                var result = await engine.RecognizeAsync(bitmap);
                var text = string.Join("\n",
                    result.Lines.Select(l => l.Text.Trim()).Where(l => l.Length > 0));
                int score = OcrScore(text);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestText = text;
                }

                // 指定了源语言时只用对应引擎，不再逐个试。
                if (Languages.Normalize(source) != Languages.Auto) break;
            }

            if (!anyEngine)
            {
                var wanted = Languages.Normalize(source) == Languages.Auto
                    ? Loc.T("英文/日文", "English/Japanese")
                    : Languages.Display(source);
                throw new OcrUnavailableException(Loc.F(
                    "缺少 Windows OCR 语言包（{0}）：请到 Windows 设置 → 时间和语言 → 语言和区域，添加对应语言并安装可选功能里的 OCR/文字识别；已安装的 OCR 语言：{1}",
                    "Missing Windows OCR language pack ({0}). Add the language under Windows Settings → Time & language → Language & region, including the OCR optional feature. Installed OCR languages: {1}",
                    wanted,
                    available.Length > 0 ? string.Join(", ", available) : Loc.T("无", "none")));
            }

            return bestText;
        }
    }

    /// <summary>粗略质量分：有效字符越多越好，假名/谚文出现说明日/韩引擎命中，给额外权重。</summary>
    private static int OcrScore(string text)
    {
        int score = 0;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch)) continue;
            score += 1;
            if (ch is >= '぀' and <= 'ヿ' or >= '가' and <= '힣') score += 2;
        }

        return score;
    }
}
