namespace GameTrans.Core;

/// <summary>提示词使用场景。</summary>
public enum PromptScope
{
    /// <summary>F8 画面翻译。</summary>
    Screen,

    /// <summary>F9 输入翻译。</summary>
    Input,
}

/// <summary>可组合的提示词片段类别。</summary>
public enum PromptPart
{
    /// <summary>游戏语境：助手身份、作品名、游戏社区用词习惯。</summary>
    GameContext,

    /// <summary>任务格式：语言方向、任务、分行与输出模式。</summary>
    TaskFormat,

    /// <summary>约束：反胡说、防提示注入、只输出结果。</summary>
    Constraints,

    /// <summary>风格：F8 的原有语气保留，或 F9 的语言预设。</summary>
    Style,

    /// <summary>当前游戏的自定义术语 / 黑话对照。</summary>
    Glossary,

    /// <summary>玩家附加要求或自定义系统提示词。</summary>
    UserExtra,
}

/// <summary>
/// 提示词中的一个独立片段。片段可被增删、替换、重排，也可按类别筛选，
/// 供后续风格预设、多游戏语境与生效提示词预览复用。
/// </summary>
public sealed record PromptFragment(PromptPart Part, string Id, string Content);

/// <summary>组装完成的提示词快照：保留片段列表供预览，Text 为实际发送给模型的系统提示词。</summary>
public sealed class PromptDocument
{
    internal PromptDocument(PromptScope scope, PromptFragment[] fragments, string text, bool isCustomOverride)
    {
        Scope = scope;
        Fragments = fragments;
        Text = text;
        IsCustomOverride = isCustomOverride;
    }

    public PromptScope Scope { get; }

    /// <summary>按组装顺序排列的片段。</summary>
    public IReadOnlyList<PromptFragment> Fragments { get; }

    /// <summary>最终系统提示词正文；片段之间以空行分隔。</summary>
    public string Text { get; }

    /// <summary>F8 使用自定义系统提示词整段覆盖内置模板时为 true。</summary>
    public bool IsCustomOverride { get; }

    public IEnumerable<PromptFragment> Of(PromptPart part) => Fragments.Where(f => f.Part == part);

    public PromptFragment? Find(string id) =>
        Fragments.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));
}

/// <summary>
/// 可组合的提示词构建器。支持按片段增删 / 替换 / 清空某一类别，
/// 最终按添加顺序拼接（片段之间空一行），不会修改传入的设置对象。
/// </summary>
public sealed class PromptComposer
{
    private readonly List<PromptFragment> _fragments = new();

    public IReadOnlyList<PromptFragment> Fragments => _fragments;

    public PromptComposer Add(PromptFragment? fragment)
    {
        if (fragment == null || string.IsNullOrWhiteSpace(fragment.Content)) return this;
        _fragments.Add(fragment with { Content = Normalize(fragment.Content) });
        return this;
    }

    public PromptComposer Add(PromptPart part, string id, string? content) =>
        Add(string.IsNullOrWhiteSpace(content) ? null : new PromptFragment(part, id, content));

    public PromptComposer AddRange(IEnumerable<PromptFragment?>? fragments)
    {
        if (fragments == null) return this;
        foreach (var fragment in fragments) Add(fragment);
        return this;
    }

    /// <summary>移除指定 id 的片段；返回是否确实移除了至少一个。</summary>
    public bool Remove(string id)
    {
        int removed = _fragments.RemoveAll(f => string.Equals(f.Id, id, StringComparison.Ordinal));
        return removed > 0;
    }

    /// <summary>按 id 替换片段；fragment 为 null 时等价于移除。</summary>
    public PromptComposer Replace(string id, PromptFragment? fragment)
    {
        int index = _fragments.FindIndex(f => string.Equals(f.Id, id, StringComparison.Ordinal));
        if (index < 0)
        {
            Add(fragment);
            return this;
        }

        if (fragment == null || string.IsNullOrWhiteSpace(fragment.Content))
        {
            _fragments.RemoveAt(index);
            return this;
        }

        _fragments[index] = fragment with { Content = Normalize(fragment.Content) };
        return this;
    }

    /// <summary>移除某个类别的全部片段（例如切换风格预设前清空旧的 Style 片段）。</summary>
    public int Clear(PromptPart part) => _fragments.RemoveAll(f => f.Part == part);

    public PromptDocument Build(PromptScope scope, bool isCustomOverride = false)
    {
        var fragments = _fragments
            .Where(f => !string.IsNullOrWhiteSpace(f.Content))
            .ToArray();
        var text = string.Join("\n\n", fragments.Select(f => f.Content.Trim()));
        return new PromptDocument(scope, fragments, text, isCustomOverride);
    }

    /// <summary>统一为 \n 换行并去除首尾空白，避免不同片段工厂混用 CRLF。</summary>
    private static string Normalize(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
}

/// <summary>
/// 从设置生成画面翻译 / 输入翻译的提示词文档。当前只读取单一当前游戏与术语表，
/// 后续多游戏语境、风格预设和生效提示词预览可直接复用 PromptDocument.Fragments。
/// </summary>
public static class PromptBuilder
{
    public static PromptDocument Build(AppSettings s, PromptScope scope) =>
        scope == PromptScope.Screen ? BuildScreen(s) : BuildInput(s);

    /// <summary>F8 画面翻译提示词：保留自定义系统提示词覆盖与三种输出模式。</summary>
    public static PromptDocument BuildScreen(AppSettings s)
    {
        if (!string.IsNullOrWhiteSpace(s.Prompt.SystemPrompt))
        {
            return new PromptComposer()
                .Add(PromptPart.UserExtra, "screen.custom-system", s.Prompt.SystemPrompt.Trim())
                .Build(PromptScope.Screen, isCustomOverride: true);
        }

        var composer = new PromptComposer()
            .Add(PromptFragments.GameIdentity(s, PromptScope.Screen));

        if (s.Prompt.OutputMode != "ocr")
            composer.Add(PromptFragments.GameTerms(s, PromptScope.Screen));

        composer
            .AddRange(PromptFragments.ScreenTask(s))
            .Add(PromptFragments.ScreenStyle(s))
            .Add(PromptFragments.AntiHallucination())
            .Add(PromptFragments.Glossary(s))
            .Add(PromptFragments.UserExtra(s));

        return composer.Build(PromptScope.Screen);
    }

    /// <summary>
    /// F8 识别阶段提示词：只转写画面文字。不受自定义系统提示词、目标语言与输出模式影响，
    /// 是“先识别、再翻译”链路的第一阶段。
    /// </summary>
    public static PromptDocument BuildScreenRecognize()
    {
        var composer = new PromptComposer()
            .AddRange(PromptFragments.ScreenRecognize());
        return composer.Build(PromptScope.Screen);
    }

    /// <summary>
    /// F8 翻译阶段提示词：只翻译识别阶段得到的原文文本（不带图片），逐行对应，
    /// 避免模型在“看图 + 翻译”一步里保留外语行或凭空补台词。
    /// </summary>
    public static PromptDocument BuildScreenText(AppSettings s)
    {
        if (!string.IsNullOrWhiteSpace(s.Prompt.SystemPrompt))
        {
            return new PromptComposer()
                .Add(PromptPart.UserExtra, "screen.custom-system", s.Prompt.SystemPrompt.Trim())
                .Build(PromptScope.Screen, isCustomOverride: true);
        }

        var composer = new PromptComposer()
            .Add(PromptFragments.GameIdentity(s, PromptScope.Screen))
            .Add(PromptFragments.GameTerms(s, PromptScope.Screen))
            .AddRange(PromptFragments.ScreenTranslateTask(s))
            .Add(PromptFragments.ScreenStyle(s))
            .Add(PromptFragments.AntiHallucination())
            .Add(PromptFragments.Glossary(s))
            .Add(PromptFragments.UserExtra(s));
        return composer.Build(PromptScope.Screen);
    }

    /// <summary>F9 输入翻译提示词：使用当前语言预设，不读取 F8 的自定义系统提示词。</summary>
    public static PromptDocument BuildInput(AppSettings s)
    {
        var composer = new PromptComposer()
            .Add(PromptFragments.GameIdentity(s, PromptScope.Input));

        if (s.Prompt.OutputMode != "ocr")
            composer.Add(PromptFragments.GameTerms(s, PromptScope.Input));

        composer
            .AddRange(PromptFragments.InputTask(s))
            .Add(PromptFragments.InputStyle(s))
            .Add(PromptFragments.AntiHallucination())
            .Add(PromptFragments.Glossary(s))
            .Add(PromptFragments.UserExtra(s));

        return composer.Build(PromptScope.Input);
    }

    /// <summary>后续“生效提示词预览”可直接使用：按类别返回非空片段。</summary>
    public static IEnumerable<IGrouping<PromptPart, PromptFragment>> GroupByPart(PromptDocument document) =>
        document.Fragments.GroupBy(f => f.Part);
}
