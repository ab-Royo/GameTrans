using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace GameTrans.Core;

/// <summary>
/// 语音识别（ASR）：multipart 上传整段 WAV，返回完整转写文本（不支持流式）。
/// 默认走 DeepSeek 官方接口（POST {base}/v1/tools/asr，与翻译共用同一个 Key）；
/// 也可走自定义 OpenAI 兼容接口（POST {base}/audio/transcriptions，如 Whisper）。
/// 录音只在内存中组装、直接上传，不落盘。
/// </summary>
public sealed class DeepSeekAsrClient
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

    /// <summary>把 WAV 录音转写为文本；结果复用 TranslationResult（Ok/Text/Error）。</summary>
    public async Task<TranslationResult> TranscribeAsync(byte[] wav, AppSettings s, string apiKey,
        CancellationToken ct)
    {
        if (wav is null || wav.Length <= 44)
            return TranslationResult.Fail(Loc.T("没有录到声音", "No audio was recorded"));
        if (string.IsNullOrWhiteSpace(apiKey))
            return TranslationResult.Fail(Loc.T(
                "语音识别需要 DeepSeek API Key，请在设置中填写",
                "Voice recognition needs a DeepSeek API key; add one in Settings"));

        var baseUrl = (s.Api.BaseUrl ?? "").Trim().TrimEnd('/');
        if (!CustomApiProfile.IsSecureUrl(baseUrl))
            return TranslationResult.Fail(Loc.T(
                "DeepSeek 接口地址不是 HTTPS，为防止 API Key 明文外泄已取消语音识别",
                "The DeepSeek API URL does not use HTTPS; voice recognition was cancelled to protect the API key"));
        // BaseUrl 可能带 /v1 后缀，ASR 路径固定为 /v1/tools/asr，避免重复拼接。
        if (baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            baseUrl = baseUrl[..^3];

        return await SendAsync(baseUrl + "/v1/tools/asr", wav, apiKey, null, s, ct)
            .ConfigureAwait(false);
    }

    private static async Task<TranslationResult> SendAsync(string url, byte[] wav, string apiKey,
        string? model, AppSettings s, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(s.Api.TimeoutSeconds, 10, 120)));

        try
        {
            using var form = new MultipartFormDataContent();
            var audio = new ByteArrayContent(wav);
            audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(audio, "file", "voice.wav");
            if (!string.IsNullOrWhiteSpace(model))
                form.Add(new StringContent(model), "model");

            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = form,
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

            using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            long ms = clock.ElapsedMilliseconds;

            if (!response.IsSuccessStatusCode)
            {
                Log.Warn($"语音识别失败 HTTP {(int)response.StatusCode}: {Trim(body, 300)}");
                return TranslationResult.Fail(
                    Loc.F("语音识别失败（HTTP {0}）", "Voice recognition failed (HTTP {0})",
                        (int)response.StatusCode), ms, (int)response.StatusCode);
            }

            using var doc = JsonDocument.Parse(body);
            var text = doc.RootElement.TryGetProperty("text", out var t)
                ? (t.GetString() ?? "").Trim()
                : "";
            if (text.Length == 0)
                return TranslationResult.Fail(
                    Loc.T("没有识别到说话内容", "No speech was recognized"), ms,
                    (int)response.StatusCode);
            return new TranslationResult(true, text, null, ms, (int)response.StatusCode);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return TranslationResult.Fail(
                Loc.T("语音识别超时，请检查网络后重试", "Voice recognition timed out; check the network and retry"),
                clock.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            Log.Error("语音识别异常: " + ex.Message);
            return TranslationResult.Fail(
                Loc.F("语音识别出错：{0}", "Voice recognition error: {0}", ex.Message),
                clock.ElapsedMilliseconds);
        }
    }

    /// <summary>自定义 OpenAI 兼容语音接口：POST {base}/audio/transcriptions，带 model 字段。</summary>
    public async Task<TranslationResult> TranscribeCustomAsync(byte[] wav, AppSettings s, string apiKey,
        CancellationToken ct)
    {
        if (wav is null || wav.Length <= 44)
            return TranslationResult.Fail(Loc.T("没有录到声音", "No audio was recorded"));
        var baseUrl = (s.Voice.CustomBaseUrl ?? "").Trim().TrimEnd('/');
        if (baseUrl.Length == 0)
            return TranslationResult.Fail(Loc.T(
                "自定义语音接口未填写地址，请在设置中填写",
                "The custom voice API URL is empty; add one in Settings"));
        if (!CustomApiProfile.IsSecureUrl(baseUrl))
            return TranslationResult.Fail(Loc.T(
                "自定义语音接口地址不是 HTTPS，为防止 API Key 明文外泄已取消语音识别",
                "The custom voice API URL does not use HTTPS; voice recognition was cancelled to protect the API key"));
        // 地址可填根域名或带 /v1，统一拼到 /v1/audio/transcriptions。
        var url = baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? baseUrl + "/audio/transcriptions"
            : baseUrl + "/v1/audio/transcriptions";
        var model = string.IsNullOrWhiteSpace(s.Voice.CustomModel) ? "whisper-1" : s.Voice.CustomModel.Trim();
        return await SendAsync(url, wav, apiKey, model, s, ct).ConfigureAwait(false);
    }

    private static string Trim(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";
}
