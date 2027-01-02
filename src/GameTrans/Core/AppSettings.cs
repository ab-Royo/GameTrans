using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameTrans.Core;

public sealed class AppSettings
{
    public UiOptions Ui { get; set; } = new();
    public ApiOptions Api { get; set; } = new();
    public PromptOptions Prompt { get; set; } = new();
    public OverlayOptions Overlay { get; set; } = new();
    public HotkeyOptions Hotkeys { get; set; } = new();
    public BehaviorOptions Behavior { get; set; } = new();

    /// <summary>目标游戏列表与当前选择；识别区域、术语表按游戏分别保存。</summary>
    public GamesOptions Games { get; set; } = new();

    /// <summary>当前目标游戏档案。</summary>
    [JsonIgnore]
    public GameProfile CurrentGame => Games.CurrentProfile;

    /// <summary>当前游戏的识别区域（旧代码的便捷入口，读写都落到当前游戏档案）。</summary>
    [JsonIgnore]
    public RegionOptions Region => CurrentGame.Region;

    /// <summary>当前游戏的术语表（旧代码的便捷入口，读写都落到当前游戏档案）。</summary>
    [JsonIgnore]
    public List<GlossaryEntry> Glossary
    {
        get => CurrentGame.Glossary;
        set => CurrentGame.Glossary = value ?? new List<GlossaryEntry>();
    }

    public static JsonSerializerOptions JsonOpts { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>夹紧取值范围，避免手改配置文件后崩溃。</summary>
    public void Normalize()
    {
        Ui.Language = Loc.NormalizeLanguage(Ui.Language);
        Api.Provider = TranslationProviders.Normalize(Api.Provider);
        Api.Site = ApiSites.Normalize(Api.Site, Ui.Language);
        if (string.IsNullOrWhiteSpace(Api.BaseUrl) || Api.BaseUrl.Trim().Equals("https://api.deepseek.com", StringComparison.OrdinalIgnoreCase))
            Api.BaseUrl = ApiSites.Resolve(Api.Site).BaseUrl;
        Api.BaseUrl = string.IsNullOrWhiteSpace(Api.BaseUrl) ? "https://api.deepseek.com" : Api.BaseUrl.Trim();
        Api.Model = string.IsNullOrWhiteSpace(Api.Model) ? "deepseek-flash" : Api.Model.Trim();
        Api.MaxTokens = Math.Clamp(Api.MaxTokens, 64, 8192);
        Api.Temperature = Math.Clamp(Api.Temperature, 0.0, 2.0);
        Api.TimeoutSeconds = Math.Clamp(Api.TimeoutSeconds, 5, 300);
        Api.ScreenshotDetail = (Api.ScreenshotDetail ?? "").Trim().ToLowerInvariant();
        if (Api.ScreenshotDetail is not ("high" or "low" or "original" or "auto"))
            Api.ScreenshotDetail = "auto";
        Api.NormalizeCustomApis();

        Prompt.SourceLanguage = Languages.NormalizeSource(Prompt.SourceLanguage);
        Prompt.TargetLanguage = Languages.NormalizeTarget(Prompt.TargetLanguage);
        Prompt.InputSourceLanguage = Languages.NormalizeSource(Prompt.InputSourceLanguage);
        Prompt.InputTargetLanguage = Languages.NormalizeTarget(Prompt.InputTargetLanguage);
        if (string.IsNullOrWhiteSpace(Prompt.TargetLanguage)) Prompt.TargetLanguage = Languages.Chinese;
        if (string.IsNullOrWhiteSpace(Prompt.InputSourceLanguage)) Prompt.InputSourceLanguage = Languages.Chinese;
        if (string.IsNullOrWhiteSpace(Prompt.InputTargetLanguage)) Prompt.InputTargetLanguage = Languages.English;
        if (string.IsNullOrWhiteSpace(Prompt.SourceLanguage)) Prompt.SourceLanguage = Languages.Auto;
        if (Prompt.OutputMode is not ("translated" or "bilingual" or "ocr")) Prompt.OutputMode = "translated";
        Prompt.InputStyle = InputStylePresets.Normalize(Prompt.InputStyle);

        Overlay.BgColor = ColorUtil.NormalizeHex(Overlay.BgColor, "#0B0B0F");
        Overlay.TextColor = ColorUtil.NormalizeHex(Overlay.TextColor, "#FFFFFF");
        Overlay.BorderColor = ColorUtil.NormalizeHex(Overlay.BorderColor, "#7C6BFF");
        Overlay.BgOpacity = Math.Clamp(Overlay.BgOpacity, 0.0, 1.0);
        Overlay.FontSize = Math.Clamp(Overlay.FontSize, 8.0, 96.0);
        Overlay.Padding = Math.Clamp(Overlay.Padding, 0.0, 64.0);
        Overlay.CornerRadius = Math.Clamp(Overlay.CornerRadius, 0.0, 48.0);
        Overlay.BorderThickness = Math.Clamp(Overlay.BorderThickness, 0.0, 8.0);
        if (string.IsNullOrWhiteSpace(Overlay.FontFamily)) Overlay.FontFamily = "Microsoft YaHei UI";
        if (Overlay.TextAlign is not ("left" or "center" or "right")) Overlay.TextAlign = "left";
        if (Overlay.OverflowMode is not ("expand" or "shrink")) Overlay.OverflowMode = "expand";
        if (Overlay.Placement is not ("overlay" or "above" or "below" or "left" or "right"))
            Overlay.Placement = "overlay";
        Overlay.MinFontSize = Math.Clamp(Overlay.MinFontSize, 6.0, 48.0);
        Behavior.InputOpacity = Math.Clamp(Behavior.InputOpacity, 0.3, 1.0);

        if (Hotkeys.TranslateVk == 0) Hotkeys.TranslateVk = 0x77; // F8
        if (Hotkeys.InputVk == 0) Hotkeys.InputVk = 0x78;         // F9
        if (Hotkeys.RegionVk == 0) Hotkeys.RegionMods = 0;        // 0 = 未绑定，保持可选

        Games ??= new GamesOptions();
        Games.Normalize();
    }
}

public sealed class UiOptions
{
    /// <summary>界面语言：zh=简体中文，en=English。</summary>
    public string Language { get; set; } = Loc.Chinese;
}

public sealed class ApiOptions
{
    /// <summary>
    /// 翻译引擎：deepseek=DeepSeek AI（默认，需 API Key）；
    /// google=Google 免费翻译、microsoft=微软免费翻译（免 Key，画面翻译先经 Windows OCR）；
    /// custom=自定义 AI（OpenAI 兼容接口，见 CustomApis）。
    /// 旧配置没有此字段时默认 deepseek，行为与旧版一致。
    /// </summary>
    public string Provider { get; set; } = TranslationProviders.DeepSeek;

    /// <summary>已保存的自定义 AI 接口列表（可多个，设置页增删改）。</summary>
    public List<CustomApiProfile> CustomApis { get; set; } = new();

    /// <summary>当前选中的自定义接口 Id；引擎为 custom 时使用它。</summary>
    public string CustomApiId { get; set; } = "";

    /// <summary>目标 API 预设：cn=DeepSeek 中国站，intl=DeepSeek 国际站；空值按界面语言取默认。</summary>
    public string Site { get; set; } = "";

    public string BaseUrl { get; set; } = "https://api.deepseek.com";
    public string Model { get; set; } = "deepseek-flash";

    /// <summary>DPAPI 加密后的 Base64；明文永不落盘。</summary>
    public string ApiKeyProtected { get; set; } = "";

    /// <summary>截图细节（请求中的 image_url.detail）：auto / high / original / low，默认 auto。</summary>
    public string ScreenshotDetail { get; set; } = "auto";

    public int MaxTokens { get; set; } = 2048;
    public double Temperature { get; set; } = 0.2;
    public int TimeoutSeconds { get; set; } = 90;

    /// <summary>
    /// 是否打开模型思考：关闭时发送 thinking.type=disabled（默认，保证翻译速度），
    /// 打开时发送 reasoning_effort=high（会显著增加延迟）。
    /// </summary>
    public bool EnableThinking { get; set; }

    /// <summary>
    /// F8 画面翻译是否使用“先识图转写、再纯文本翻译”的两阶段管线；默认开启。
    /// 关闭后恢复单次视觉请求（模型看图并直接翻译）。
    /// </summary>
    public bool TwoStagePipeline { get; set; } = true;

    /// <summary>
    /// 两阶段翻译后是否逐行检查仍照抄外语的漏译行并补译一次；默认关闭。
    /// 关闭时只做批量翻译，不额外发起补译请求。
    /// </summary>
    public bool MissedTranslationCheck { get; set; }

    /// <summary>当前选中的自定义接口；未选中或已被删除时为 null。</summary>
    [JsonIgnore]
    public CustomApiProfile? CurrentCustomApi =>
        CustomApis?.FirstOrDefault(p => p != null &&
            string.Equals(p.Id, CustomApiId, StringComparison.Ordinal));

    /// <summary>清理自定义接口列表：补 Id、去重、夹紧字段，并校正当前选择。</summary>
    public void NormalizeCustomApis()
    {
        CustomApis ??= new List<CustomApiProfile>();
        var cleaned = new List<CustomApiProfile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in CustomApis)
        {
            if (p == null) continue;
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N");
            if (!seen.Add(p.Id)) continue;
            p.Name = (p.Name ?? "").Trim();
            if (p.Name.Length > CustomApiProfile.MaxNameLength)
                p.Name = p.Name[..CustomApiProfile.MaxNameLength].Trim();
            p.BaseUrl = (p.BaseUrl ?? "").Trim();
            p.Model = (p.Model ?? "").Trim();
            p.ApiKeyProtected ??= "";
            p.MaxTokens = Math.Clamp(p.MaxTokens, 64, 8192);
            p.Temperature = Math.Clamp(p.Temperature, 0.0, 2.0);
            p.TimeoutSeconds = Math.Clamp(p.TimeoutSeconds, 5, 300);
            p.ScreenshotDetail = (p.ScreenshotDetail ?? "").Trim().ToLowerInvariant();
            if (p.ScreenshotDetail is not ("high" or "low" or "original" or "auto"))
                p.ScreenshotDetail = "auto";
            cleaned.Add(p);
            if (cleaned.Count >= CustomApiProfile.MaxProfiles) break;
        }

        CustomApis = cleaned;
        if (CurrentCustomApi == null)
            CustomApiId = CustomApis.FirstOrDefault()?.Id ?? "";
    }
}

/// <summary>
/// 一个自定义 AI 接口配置（OpenAI 兼容 Chat Completions）。
/// API Key 只以 DPAPI 密文（Base64）落盘，明文永不写入配置文件或日志。
/// </summary>
public sealed class CustomApiProfile
{
    public const int MaxNameLength = 40;
    public const int MaxProfiles = 20;

    /// <summary>稳定标识，切换 / 删除时定位用。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>显示名，如「Gemini」「本地 Ollama」。</summary>
    public string Name { get; set; } = "";

    /// <summary>接口根地址，如 https://generativelanguage.googleapis.com/v1beta/openai（请求时拼 /chat/completions）。</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>模型名，如 gemini-2.5-flash；F8 画面翻译需要支持图片输入的视觉模型。</summary>
    public string Model { get; set; } = "";

    /// <summary>DPAPI 加密后的 Base64；本地接口（如 Ollama）可为空。</summary>
    public string ApiKeyProtected { get; set; } = "";

    /// <summary>该自定义接口的请求体 max_tokens，默认 2048。</summary>
    public int MaxTokens { get; set; } = 2048;

    /// <summary>该自定义接口的请求体 temperature，默认 0.2。</summary>
    public double Temperature { get; set; } = 0.2;

    /// <summary>该自定义接口的请求超时（秒），默认 90。</summary>
    public int TimeoutSeconds { get; set; } = 90;

    /// <summary>该自定义接口的 image_url.detail：auto / high / original / low，默认 auto。</summary>
    public string ScreenshotDetail { get; set; } = "auto";

    /// <summary>是否对自定义接口发送 reasoning_effort=high（仅支持该参数的模型可开启）。</summary>
    public bool EnableThinking { get; set; }

    /// <summary>
    /// 该接口的 F8 是否使用“先识图转写、再纯文本翻译”的两阶段管线；默认关闭，
    /// 保持单次视觉请求（部分自定义接口对多轮文本请求的兼容性未知）。
    /// </summary>
    public bool TwoStagePipeline { get; set; }

    /// <summary>是否已填够可调用的字段（名称可空，地址与模型必填）。</summary>
    [JsonIgnore]
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(Model);

    /// <summary>
    /// 接口地址是否允许携带 API Key 发出：远程接口必须 HTTPS，防止 Key 明文外泄；
    /// 本机回环地址（localhost / 127.0.0.1 / ::1，如本地 Ollama）允许 HTTP。
    /// 地址为空或不是合法绝对 URL 时返回 false。
    /// </summary>
    [JsonIgnore]
    public bool IsUrlSecure => IsSecureUrl(BaseUrl);

    /// <summary>同 <see cref="IsUrlSecure"/>，供设置页在保存 / 测试前校验草稿地址。</summary>
    public static bool IsSecureUrl(string? url) =>
        Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    /// <summary>是否指向本机（Ollama 等本地接口通常不需要 API Key）。</summary>
    [JsonIgnore]
    public bool IsLocal =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback;

    /// <summary>界面显示名：名称为空时回退到模型名 / 接口地址。</summary>
    [JsonIgnore]
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(Name) ? Name
        : !string.IsNullOrWhiteSpace(Model) ? Model
        : Loc.T("未命名接口", "Unnamed API");

    public CustomApiProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        BaseUrl = BaseUrl,
        Model = Model,
        ApiKeyProtected = ApiKeyProtected,
        MaxTokens = MaxTokens,
        Temperature = Temperature,
        TimeoutSeconds = TimeoutSeconds,
        ScreenshotDetail = ScreenshotDetail,
        EnableThinking = EnableThinking,
        TwoStagePipeline = TwoStagePipeline,
    };

}

public sealed class PromptOptions
{
    /// <summary>auto 或具体语言代码（zh/en/ko/ja/ru）。</summary>
    public string SourceLanguage { get; set; } = Languages.Auto;

    /// <summary>画面翻译的目标语言（默认中文）。</summary>
    public string TargetLanguage { get; set; } = Languages.Chinese;

    /// <summary>F9 输入翻译的源语言（默认中文）。</summary>
    public string InputSourceLanguage { get; set; } = Languages.Chinese;

    /// <summary>F9 输入翻译的目标语言（默认英文）。</summary>
    public string InputTargetLanguage { get; set; } = Languages.English;

    /// <summary>translated=仅译文；bilingual=原文+译文；ocr=仅识别。</summary>
    public string OutputMode { get; set; } = "translated";

    /// <summary>
    /// F9 输入翻译的语言预设：natural=自然（默认）；pro=职业玩家；aggressive=攻击性。
    /// 只影响输入翻译，F8 画面翻译保持原有语气规则。
    /// </summary>
    public string InputStyle { get; set; } = InputStylePresets.Natural;

    /// <summary>附加指令，例如术语表、语气要求。</summary>
    public string ExtraInstruction { get; set; } = "";

    /// <summary>自定义 system 提示词；为空时使用内置模板。</summary>
    public string SystemPrompt { get; set; } = "";
}

public sealed class OverlayOptions
{
    public string BgColor { get; set; } = "#0B0B0F";
    public double BgOpacity { get; set; } = 0.62;
    public string TextColor { get; set; } = "#FFFFFF";
    public string FontFamily { get; set; } = "Microsoft YaHei UI";
    public double FontSize { get; set; } = 20;
    public double Padding { get; set; } = 10;
    public double CornerRadius { get; set; } = 8;
    public double BorderThickness { get; set; } = 1;
    public string BorderColor { get; set; } = "#7C6BFF";
    public string TextAlign { get; set; } = "left";

    /// <summary>右下角显示耗时/模型等状态。</summary>
    public bool ShowStatus { get; set; } = true;

    /// <summary>文字投影，亮色背景下更易读。</summary>
    public bool TextShadow { get; set; } = true;

    /// <summary>字号随选区高度自动放大（小选区不会过小，大选区不会过空）。</summary>
    public bool AutoScaleFont { get; set; } = true;

    /// <summary>译文超出选区时：expand=向下扩展叠加层（推荐，字不变小）；shrink=缩字塞进选区。</summary>
    public string OverflowMode { get; set; } = "expand";

    /// <summary>
    /// 叠加层相对识别区域的位置：overlay=覆盖选区（默认，沿用旧版行为）；
    /// above / below / left / right=贴在选区外侧，不遮挡原文。
    /// </summary>
    public string Placement { get; set; } = "overlay";

    /// <summary>缩放模式下的最小字号，低于它宁可裁剪也不继续缩。</summary>
    public double MinFontSize { get; set; } = 13;

    /// <summary>垂直对齐：top/center/bottom。</summary>
    public string VerticalAlign { get; set; } = "center";

    /// <summary>文字整体缩放上限（防止超小区域字号爆炸）。</summary>
    public bool ClickThrough { get; set; } = true;

    /// <summary>
    /// 叠加层从截图 / 录制中排除（<c>WDA_EXCLUDEFROMCAPTURE</c>）。默认开启。
    ///
    /// 代价：NVIDIA App / GeForce Experience 的即时重放（桌面捕获）会把该窗口判定为受保护内容，
    /// 在叠加层出现时强制关闭录制。使用 NVIDIA 录制时请关闭本项，改由「截图前先隐藏叠加层」兜底。
    /// </summary>
    public bool ExcludeFromCapture { get; set; } = true;
}

public sealed class HotkeyOptions
{
    public uint TranslateVk { get; set; } = 0x77; // F8
    public uint TranslateMods { get; set; }
    public uint InputVk { get; set; } = 0x78;     // F9
    public uint InputMods { get; set; }

    /// <summary>重新设置识别区域的热键；0 表示未绑定（默认）。</summary>
    public uint RegionVk { get; set; }
    public uint RegionMods { get; set; }

    [JsonIgnore]
    public string TranslateText => KeyName.Format(TranslateMods, TranslateVk);

    [JsonIgnore]
    public string InputText => KeyName.Format(InputMods, InputVk);

    [JsonIgnore]
    public bool HasRegionHotkey => RegionVk != 0;

    [JsonIgnore]
    public string RegionText => RegionVk == 0 ? Loc.T("未绑定", "Not bound") : KeyName.Format(RegionMods, RegionVk);

}

public sealed class RegionOptions
{
    public bool HasRegion { get; set; }
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }

    [JsonIgnore] public int Width => Math.Max(0, Right - Left);
    [JsonIgnore] public int Height => Math.Max(0, Bottom - Top);
    [JsonIgnore] public bool IsUsable => HasRegion && Width >= 8 && Height >= 8;

    public void Normalize()
    {
        if (Left > Right) (Left, Right) = (Right, Left);
        if (Top > Bottom) (Top, Bottom) = (Bottom, Top);
        if (Width < 8 || Height < 8) HasRegion = false;
    }
}

public sealed class BehaviorOptions
{
    /// <summary>启动时最小化到托盘（不显示启动页）。</summary>
    public bool StartMinimized { get; set; }

    /// <summary>启动时显示启动页。</summary>
    public bool ShowStartupWindow { get; set; } = true;

    /// <summary>
    /// 打开启动页时在后台检查 GitHub Releases 是否有新版本（默认关闭）。
    /// 只请求公开版本号，不上传本地数据；结果只在启动页显示，不弹窗。
    /// </summary>
    public bool CheckUpdates { get; set; }

    /// <summary>F9 输入框的不透明度。</summary>
    public double InputOpacity { get; set; } = 0.88;

    /// <summary>翻译成功后在叠加层提示耗时。</summary>
    public bool ShowLatency { get; set; } = true;

    /// <summary>F9 结果自动写入剪贴板。</summary>
    public bool CopyInputResult { get; set; } = true;

    /// <summary>
    /// 模拟输入：F9 翻译完成后直接把译文用模拟键盘键入游戏，不写入剪贴板（默认关闭）。
    /// 适合游戏里无法粘贴、或粘贴会触发反作弊提示的场景；需要游戏聊天输入框处于打开状态。
    /// </summary>
    public bool SimulateInput { get; set; }
}

public sealed class GlossaryEntry
{
    /// <summary>原文词/缩写/黑话。</summary>
    public string Term { get; set; } = "";

    /// <summary>它在游戏里的实际含义（中文说明）。</summary>
    public string Meaning { get; set; } = "";
}

/// <summary>内置游戏与旧版默认作品名的判定常量。</summary>
public static class Games
{
    /// <summary>内置的「通用」游戏：所有未单独建档的作品都用它，不可删除。</summary>
    public const string Generic = "通用";

    /// <summary>1.7.x 及更早版本的默认目标作品名；升级时其区域与术语表并入「通用」。</summary>
    public const string LegacyDefaultName = "战狗";

    /// <summary>游戏名称长度上限，避免超长名称撑破下拉框 / 编辑器。</summary>
    public const int MaxNameLength = 40;

    public static bool IsGeneric(string? name) =>
        string.Equals((name ?? "").Trim(), Generic, StringComparison.Ordinal);

    public static bool IsLegacyDefault(string? name) =>
        string.Equals((name ?? "").Trim(), LegacyDefaultName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>单个目标游戏的档案：该游戏独立的识别区域与术语表。</summary>
public sealed class GameProfile
{
    public string Name { get; set; } = "";

    /// <summary>该游戏的识别区域；不同游戏互不影响。</summary>
    public RegionOptions Region { get; set; } = new();

    /// <summary>该游戏的黑话 / 术语对照表，注入提示词。</summary>
    public List<GlossaryEntry> Glossary { get; set; } = new();

    [JsonIgnore]
    public bool IsGeneric => Games.IsGeneric(Name);

    /// <summary>界面显示名（内置「通用」随界面语言显示）。</summary>
    [JsonIgnore]
    public string DisplayName => IsGeneric ? Loc.T("通用", "General") : Name;

    /// <summary>夹紧并清理该游戏的数据，避免手改配置导致崩溃。</summary>
    public void Normalize()
    {
        Region ??= new RegionOptions();
        if (Region.HasRegion) Region.Normalize();

        Glossary ??= new List<GlossaryEntry>();
        Glossary = Glossary
            .Where(g => g != null && !string.IsNullOrWhiteSpace(g.Term))
            .Take(200)
            .ToList();
        foreach (var g in Glossary)
        {
            g.Term = g.Term.Trim();
            g.Meaning = (g.Meaning ?? "").Trim();
        }
    }

    public GameProfile Clone()
    {
        var region = Region ?? new RegionOptions();
        return new GameProfile
        {
            Name = Name,
            Region = new RegionOptions
            {
                HasRegion = region.HasRegion,
                Left = region.Left,
                Top = region.Top,
                Right = region.Right,
                Bottom = region.Bottom,
            },
            Glossary = (Glossary ?? new List<GlossaryEntry>())
                .Select(g => new GlossaryEntry { Term = g.Term, Meaning = g.Meaning })
                .ToList(),
        };
    }
}

/// <summary>游戏编辑器返回的结果：编辑后的游戏列表与（重命名 / 删除后）当前游戏。</summary>
public sealed class GamesEditResult
{
    public required List<GameProfile> Games { get; init; }
    public required string Current { get; init; }
}

/// <summary>目标游戏列表与当前选择。</summary>
public sealed class GamesOptions
{
    public string Current { get; set; } = Games.Generic;

    public List<GameProfile> List { get; set; } = new();

    /// <summary>当前游戏档案；列表损坏时自动补回内置「通用」。</summary>
    [JsonIgnore]
    public GameProfile CurrentProfile
    {
        get
        {
            List ??= new List<GameProfile>();
            var profile = Find(Current);
            if (profile != null) return profile;
            profile = Find(Games.Generic);
            if (profile == null)
            {
                profile = new GameProfile { Name = Games.Generic };
                List.Insert(0, profile);
            }

            Current = profile.Name;
            return profile;
        }
    }

    /// <summary>按名称查找游戏（忽略首尾空白与大小写）。</summary>
    public GameProfile? Find(string? name)
    {
        var key = (name ?? "").Trim();
        if (key.Length == 0) return null;
        return List?.FirstOrDefault(g => g != null &&
            string.Equals(g.Name, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>切换当前游戏；返回是否真的发生变化。</summary>
    public bool SetCurrent(string? name)
    {
        var profile = Find(name);
        if (profile == null) return false;
        if (string.Equals(Current, profile.Name, StringComparison.Ordinal)) return false;
        Current = profile.Name;
        return true;
    }

    /// <summary>新增游戏（重名时直接返回已有档案）。</summary>
    public GameProfile Add(string name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) trimmed = Games.Generic;
        var existing = Find(trimmed);
        if (existing != null) return existing;
        var profile = new GameProfile { Name = trimmed };
        List.Add(profile);
        return profile;
    }

    /// <summary>删除游戏（内置「通用」不可删除）；返回是否删除成功。</summary>
    public bool Remove(string name)
    {
        if (Games.IsGeneric(name)) return false;
        var profile = Find(name);
        if (profile == null) return false;
        List.Remove(profile);
        if (string.Equals(Current, profile.Name, StringComparison.Ordinal)) Current = Games.Generic;
        return true;
    }

    /// <summary>清理列表：去空、去重、内置「通用」置顶，并校正当前选择。</summary>
    public void Normalize()
    {
        List ??= new List<GameProfile>();
        var cleaned = new List<GameProfile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in List)
        {
            if (profile == null) continue;
            profile.Name = (profile.Name ?? "").Trim();
            if (profile.Name.Length == 0) continue;
            if (profile.Name.Length > Games.MaxNameLength)
                profile.Name = profile.Name[..Games.MaxNameLength].Trim();
            if (Games.IsGeneric(profile.Name)) profile.Name = Games.Generic;
            if (!seen.Add(profile.Name)) continue;
            profile.Normalize();
            cleaned.Add(profile);
        }

        List = cleaned;
        var generic = List.FirstOrDefault(g => Games.IsGeneric(g.Name));
        if (generic == null)
        {
            generic = new GameProfile { Name = Games.Generic };
            List.Insert(0, generic);
        }
        else
        {
            List.Remove(generic);
            List.Insert(0, generic);
        }

        Current = (Find(Current) ?? generic).Name;
    }

    /// <summary>
    /// 把 1.7.x 及更早版本的单一「目标作品」配置迁移为游戏列表：
    /// 自定义作品名新建一个游戏档案，旧的默认作品名 / 空名并入内置「通用」。
    /// </summary>
    public static GamesOptions FromLegacy(string? gameName, RegionOptions? region, List<GlossaryEntry>? glossary)
    {
        var games = new GamesOptions();
        var generic = new GameProfile { Name = Games.Generic };
        games.List.Add(generic);

        var name = (gameName ?? "").Trim();
        if (name.Length > 0 && !Games.IsGeneric(name) && !Games.IsLegacyDefault(name))
        {
            games.List.Add(new GameProfile
            {
                Name = name,
                Region = region ?? new RegionOptions(),
                Glossary = glossary ?? new List<GlossaryEntry>(),
            });
            games.Current = name;
        }
        else
        {
            generic.Region = region ?? new RegionOptions();
            generic.Glossary = glossary ?? new List<GlossaryEntry>();
            games.Current = Games.Generic;
        }

        return games;
    }
}

public static class KeyName
{
    public static string Format(uint mods, uint vk)
    {
        var parts = new List<string>();
        if ((mods & Win32.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & Win32.MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & Win32.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & Win32.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(VkName(vk));
        return string.Join("+", parts);
    }

    public static string VkName(uint vk) => vk switch
    {
        0x04 => Loc.T("鼠标中键", "Mouse Middle"),
        0x05 => Loc.T("鼠标侧键1", "Mouse Side 1"),
        0x06 => Loc.T("鼠标侧键2", "Mouse Side 2"),
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x13 => "Pause",
        0x14 => "CapsLock",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "PgUp",
        0x22 => "PgDn",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x2D => "Ins",
        0x2E => "Del",
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        _ => "0x" + vk.ToString("X2"),
    };
}

public static class ColorUtil
{
    public static string NormalizeHex(string? hex, string fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var h = hex.Trim();
        if (!h.StartsWith('#')) h = "#" + h;
        if (h.Length == 4)
        {
            // #abc -> #aabbcc
            h = $"#{h[1]}{h[1]}{h[2]}{h[2]}{h[3]}{h[3]}";
        }
        if (h.Length != 7) return fallback;
        for (int i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(h[i])) return fallback;
        }
        return h.ToUpperInvariant();
    }
}
