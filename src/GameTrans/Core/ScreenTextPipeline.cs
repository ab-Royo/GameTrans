using System.Text;
using System.Text.RegularExpressions;

namespace GameTrans.Core;

/// <summary>
/// F8“先识别、再翻译”链路的纯文本处理：识别结果清理、无文字判定、译文行解析、
/// 未翻译（漏译）检测与双语拼接。全部为无副作用的静态方法，便于自检。
/// </summary>
public static class ScreenTextPipeline
{
    public const string NoTextToken = PromptFragments.NoTextToken;

    /// <summary>允许保留原样的通用电竞缩写；不算“漏译”。</summary>
    private static readonly HashSet<string> KeptAbbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "gg", "wp", "ez", "lol", "afk", "gl", "hf", "ggwp", "glhf", "zzz",
    };

    private static readonly Regex UrlRx = new(@"https?://\S+|www\.\S+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NumberingRx = new(@"^\s*(?:\[\d+\]|\d+\s*[\.\)、:：])\s*",
        RegexOptions.Compiled);

    private static readonly Regex ArrowRx = new(@"^\s*(?:⇢|→|->|=>)\s*", RegexOptions.Compiled);

    /// <summary>清理模型偶尔加上的代码围栏、前后空白与整行标签；并去掉空行。</summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var text = raw.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            int nl = text.IndexOf('\n');
            text = nl >= 0 ? text[(nl + 1)..] : "";
            text = text.TrimEnd();
            if (text.EndsWith("```", StringComparison.Ordinal)) text = text[..^3].TrimEnd();
            text = text.Trim();
        }

        var lines = SplitRaw(text);
        if (lines.Length > 1 && IsLabelLine(lines[0]))
            lines = lines[1..];
        return string.Join("\n", lines);
    }

    private static string[] SplitRaw(string text) =>
        (text ?? "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToArray();

    private static bool IsLabelLine(string line)
    {
        var s = line.Trim().TrimEnd('：', ':').Trim();
        return s is "原文" or "原文如下" or "识别结果" or "识别原文" or "转写结果" or "OCR"
            or "译文" or "译文如下" or "翻译" or "翻译结果"
            or "Source" or "Recognized text" or "Translation" or "Translated text";
    }

    /// <summary>识别结果是否表示“画面里没有可读文字”。</summary>
    public static bool IsNoText(string? raw) => SourceLines(raw).Length == 0;

    /// <summary>识别原文按行拆分；空行与“无文字”标记会被丢弃。</summary>
    public static string[] SourceLines(string? raw)
    {
        var lines = SplitRaw(Clean(raw));
        if (lines.Length == 0) return Array.Empty<string>();
        return lines.Where(l => !IsNoTextLine(l)).ToArray();
    }

    /// <summary>单行是否为模型约定的“无文字”标记（兼容全半角括号与常见说法）。</summary>
    public static bool IsNoTextLine(string line)
    {
        var s = (line ?? "").Trim()
            .Trim('`', '"', '\'', '“', '”', '‘', '’', '「', '」', '『', '』', '《', '》')
            .Trim();
        s = s.Replace(" ", "").Replace("\u3000", "").TrimEnd('。', '.', '!', '！');
        if (s.Length == 0) return true;
        switch (s.ToLowerInvariant())
        {
            case "(无文字)":
            case "（无文字）":
            case "无文字":
            case "(無文字)":
            case "（無文字）":
            case "無文字":
            case "(没有文字)":
            case "（没有文字）":
            case "没有文字":
            case "没有可读文字":
            case "(notext)":
            case "（notext）":
            case "notext":
            case "notextfound":
                return true;
        }

        return s is "画面中没有可读文字" or "画面无文字" or "画面中没有文字" or "图片中没有可读文字" or "图片中没有文字";
    }

    /// <summary>把翻译阶段返回的文本拆成译文行；兼容模型给每行加编号的情况。</summary>
    public static string[] TranslationLines(string? raw)
    {
        var lines = SplitRaw(Clean(raw));
        if (lines.Length == 0) return Array.Empty<string>();
        if (lines.All(NumberingRx.IsMatch))
            lines = lines
                .Select(l => NumberingRx.Replace(l, "", 1).Trim())
                .Where(l => l.Length > 0)
                .ToArray();
        return lines;
    }

    /// <summary>模型若把原文也回显出来（原文 ⇢ 译文），只取箭头后的译文。</summary>
    public static string StripEchoedSource(string translationLine, string sourceLine)
    {
        var t = (translationLine ?? "").Trim();
        var s = (sourceLine ?? "").Trim();
        if (s.Length > 0 && t.StartsWith(s, StringComparison.Ordinal))
        {
            var rest = t[s.Length..].TrimStart();
            var m = ArrowRx.Match(rest);
            if (m.Success) return rest[m.Length..].Trim();
        }

        return t;
    }

    /// <summary>按原文与译文逐行拼接双语结果；行数不一致时返回 null（由调用方回退）。</summary>
    public static string? BuildBilingual(string[] sourceLines, string[] translationLines)
    {
        if (sourceLines.Length == 0 || sourceLines.Length != translationLines.Length) return null;
        var sb = new StringBuilder();
        for (int i = 0; i < sourceLines.Length; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(sourceLines[i]).Append(" ⇢ ").Append(translationLines[i]);
        }

        return sb.ToString();
    }

    /// <summary>
    /// 取出一行聊天里的正文部分（去掉“频道 / 玩家名:”前缀），避免把玩家名、战队标签
    /// 当成未翻译的外语。找不到冒号时返回整行。
    /// </summary>
    public static string MessageText(string? line)
    {
        var s = (line ?? "").Trim();
        if (s.Length == 0) return "";
        int half = s.IndexOf(':');
        int full = s.IndexOf('：');
        int idx = half < 0 ? full : (full < 0 ? half : Math.Min(half, full));
        if (idx <= 0) return s;
        return s[(idx + 1)..].Trim();
    }

    /// <summary>文本中是否包含目标语言的文字。</summary>
    public static bool HasTargetLanguageText(string? text, string target)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var c in text)
        {
            bool hit = target switch
            {
                Languages.Chinese => IsCjk(c),
                Languages.English => IsLatin(c),
                Languages.Korean => IsHangul(c),
                Languages.Japanese => IsKana(c) || IsCjk(c),
                Languages.Russian => IsCyrillic(c),
                _ => false,
            };
            if (hit) return true;
        }

        return false;
    }

    /// <summary>文本中是否含有需要翻译的非目标语言词（玩家 ID 之外的正文用）。</summary>
    public static bool HasTranslatableContent(string? text, string target)
    {
        var s = UrlRx.Replace(text ?? "", " ");
        int i = 0;
        while (i < s.Length)
        {
            if (!char.IsLetter(s[i]))
            {
                i++;
                continue;
            }

            int start = i;
            while (i < s.Length && char.IsLetter(s[i])) i++;
            if (IsTranslatableToken(s[start..i], target)) return true;
        }

        return false;
    }

    private static bool IsTranslatableToken(string token, string target)
    {
        if (HasTargetLanguageText(token, target)) return false;
        bool allLatin = token.All(c =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '\u00C0' && c <= '\u024F'));
        if (allLatin)
            return token.Length >= 4 && !KeptAbbreviations.Contains(token);
        // 韩文、俄文、日文假名等：两个字以上才视为需要翻译的词（单个字可能是语气词或名字）
        return token.Length >= 2;
    }

    /// <summary>
    /// 判断某行译文是否仍像是未翻译的外语：整行照抄原文、译文没有目标语言文字，
    /// 或译文正文里仍夹着明显的外语词（允许保留的缩写除外）。
    /// 只用于决定是否补译一次，不会丢弃已有结果。
    /// </summary>
    public static bool LooksUntranslated(string sourceLine, string translationLine, string target)
    {
        var src = MessageText(sourceLine);
        var dst = MessageText(translationLine);
        if (src.Length == 0) return false;

        bool srcHasTarget = HasTargetLanguageText(src, target);
        bool srcTranslatable = HasTranslatableContent(src, target);

        // 原文已经是目标语言且没有外语可译：无需翻译
        if (srcHasTarget && !srcTranslatable) return false;
        if (dst.Length == 0) return srcTranslatable || !srcHasTarget;

        if (NormalizeForCompare(src) == NormalizeForCompare(dst))
            return srcTranslatable;

        if (!HasTargetLanguageText(dst, target))
            return srcTranslatable || !srcHasTarget;

        return HasTranslatableContent(dst, target);
    }

    private static string NormalizeForCompare(string text) =>
        new((text ?? "").Where(c => char.IsLetterOrDigit(c)).Select(char.ToLowerInvariant).ToArray());

    private static bool IsCjk(char c) =>
        (c >= '\u4E00' && c <= '\u9FFF') || (c >= '\u3400' && c <= '\u4DBF') || (c >= '\uF900' && c <= '\uFAFF');

    private static bool IsHangul(char c) =>
        (c >= '\uAC00' && c <= '\uD7AF') || (c >= '\u1100' && c <= '\u11FF') || (c >= '\u3130' && c <= '\u318F');

    private static bool IsKana(char c) =>
        (c >= '\u3040' && c <= '\u30FF') || (c >= '\u31F0' && c <= '\u31FF');

    private static bool IsCyrillic(char c) => c >= '\u0400' && c <= '\u04FF';

    private static bool IsLatin(char c) =>
        (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '\u00C0' && c <= '\u024F');
}
