namespace GameTrans.Core;

/// <summary>
/// 自定义 AI 接口预置模板：只预填名称 / Base URL / 示例模型名，
/// API Key 一律由用户自己填写（模板不含任何密钥）。
/// 均为 OpenAI 兼容 Chat Completions 端点（POST {base}/chat/completions）。
/// </summary>
public sealed record CustomAiTemplate(string Name, string BaseUrl, string Model, string NoteZh, string NoteEn)
{
    public string Note => Loc.T(NoteZh, NoteEn);
}

public static class CustomAiTemplates
{
    public static readonly CustomAiTemplate[] All =
    {
        new("Gemini",
            "https://generativelanguage.googleapis.com/v1beta/openai",
            "gemini-2.5-flash",
            "Google AI Studio 申请 Key；需代理节点可达",
            "Key from Google AI Studio; needs a reachable proxy"),
        new("通义千问",
            "https://dashscope.aliyuncs.com/compatible-mode/v1",
            "qwen-vl-max",
            "阿里云百炼申请 Key；示例为视觉模型",
            "Key from Alibaba Cloud Bailian; example is a vision model"),
        new("智谱",
            "https://open.bigmodel.cn/api/paas/v4",
            "glm-4v-flash",
            "智谱开放平台申请 Key；示例为视觉模型",
            "Key from Zhipu open platform; example is a vision model"),
        new("OpenRouter",
            "https://openrouter.ai/api/v1",
            "google/gemini-2.5-flash",
            "一个 Key 转接多家模型；需代理节点可达",
            "One key for many models; needs a reachable proxy"),
        new("Ollama（本地）",
            "http://localhost:11434/v1",
            "qwen2.5vl:7b",
            "本机 Ollama 服务，通常不用填 Key；先 ollama pull 对应视觉模型",
            "Local Ollama service, usually no key needed; pull a vision model first"),
    };

    /// <summary>按模板生成一个新的接口配置（Key 为空，用户自己填）。</summary>
    public static CustomApiProfile CreateProfile(CustomAiTemplate template) => new()
    {
        Name = template.Name,
        BaseUrl = template.BaseUrl,
        Model = template.Model,
        ApiKeyProtected = "",
    };
}
