using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameTrans.Core;

namespace GameTrans.UI;

public sealed class SettingsWindow : Window
{
    private readonly AppSettings _s;
    private readonly Action<AppSettings> _onSave;
    private readonly Action<ApiOptions>? _onApiSaved;
    private readonly Action? _onRestartElevated;
    private readonly DeepSeekClient _client = new();

    // 所有可复用状态都由 BuildBody 重建，切换界面语言时整页重建，避免控件被重复挂载。
    private PasswordBox? _keyBox;
    private string _keyPassword = "";
    private OverlayContent? _preview;
    private TextBlock? _testLabel;
    private TextBlock? _regionLabel;
    private Button? _hotkeyTranslateBtn;
    private Button? _hotkeyInputBtn;
    private Button? _hotkeyRegionBtn;
    private Button? _hotkeyEngineBtn;
    private readonly Dictionary<string, Button> _enginePills = new();
    private readonly Dictionary<string, Button> _themePills = new();
    private TextBlock? _customTestLabel;
    private ScrollViewer? _scroll;
    private TextBox? _baseUrlBox;
    private StackPanel? _siteLinks;
    private Border? _simulateWarning;
    private CheckBox? _thinkingCheck;
    private TextBlock? _thinkingHint;
    private FoldPanel? _apiAdvanced;
    private FoldPanel? _promptAdvanced;
    private DropDown? _screenshotDetailDrop;
    private DropDown? _inputStyleDrop;
    private TextBlock? _inputStyleHint;

    // 自定义 AI 接口编辑状态：明文 Key 只在内存字典里，保存时才 DPAPI 加密落盘。
    private readonly Dictionary<string, string> _customKeys = new();
    private string? _editingCustomId;
    private FoldPanel? _customFold;
    private DropDown? _customDrop;
    private DropDown? _templateDrop;
    private TextBox? _customNameBox;
    private TextBox? _customBaseBox;
    private TextBox? _customModelBox;
    private PasswordBox? _customKeyBox;
    private TextBlock? _customHint;
    private bool _refreshingCustom;

    private bool _siteTouched;
    private bool _saved;
    private readonly string _languageAtOpen;
    private readonly string _themeAtOpen;

    private int _capturingHotkey; // 0=无 1=翻译 2=输入 3=重新选区 4=切换引擎

    /// <summary>英文标签更长，标签列适当加宽。</summary>
    private static double LabelW => Loc.IsEnglish ? 122 : 88;

    public SettingsWindow(AppSettings current, Action<AppSettings> onSave, Action? onRestartElevated = null,
        Action<ApiOptions>? onApiSaved = null)
    {
        _s = Clone(current);
        _onSave = onSave;
        _onApiSaved = onApiSaved;
        _onRestartElevated = onRestartElevated;
        _languageAtOpen = _s.Ui.Language;
        _themeAtOpen = _s.Ui.Theme;
        _keyPassword = SettingsStore.ReadApiKey(_s);
        foreach (var profile in _s.Api.CustomApis)
            _customKeys[profile.Id] = SettingsStore.ReadCustomApiKey(profile);
        _editingCustomId = _s.Api.CurrentCustomApi?.Id;
        // 已经手工偏离过默认站的配置视为「用户明确选择」，切换界面语言时不再自动跟随
        _siteTouched = _s.Api.Site != ApiSites.DefaultFor(_s.Ui.Language).Code;

        WindowStyle = WindowStyle.SingleBorderWindow;
        Width = 780;
        Height = 830;
        MinWidth = 700;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Bg;
        FontFamily = Theme.Font;
        Foreground = Theme.Text;
        ShowInTaskbar = true;

        PreviewKeyDown += OnPreviewKey;
        PreviewMouseDown += OnPreviewMouseDown;
        Loaded += (_, _) => WindowPlacement.FitToCursorMonitor(this);
        Closed += (_, _) =>
        {
            // 取消/关闭而不保存时还原临时切换的界面语言；
            // 但 API 配置（DeepSeek + 自定义接口列表）例外：粘贴的 Key 保存后必须存在，
            // 切换 / 新增 / 直接关窗口都不能让它消失，所以关窗时把 API 区单独落盘。
            if (!_saved)
            {
                PersistApiSection(showToast: false);
                Loc.SetLanguage(_languageAtOpen);
                Theme.ApplyMode(_themeAtOpen == "light");
            }
        };

        BuildBody();
    }

    private static StackPanel Gap(double h) =>
        new() { Height = h, Orientation = Orientation.Vertical };

    /// <summary>窄方块内的上下排字段：小标签在上、控件整行，避免标签列挤占宽度。</summary>
    private static StackPanel StackField(string label, UIElement control)
    {
        var sp = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 0, 8) };
        var lb = Theme.L(label, 12, Theme.Sub);
        lb.Margin = new Thickness(0, 0, 0, 4);
        sp.Children.Add(lb);
        sp.Children.Add(control);
        return sp;
    }

    private static AppSettings Clone(AppSettings s) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, AppSettings.JsonOpts),
            AppSettings.JsonOpts) ?? new AppSettings();

    // ---------------- 整体布局 ----------------

    /// <summary>按当前界面语言重建整个设置页（切换语言时就地刷新）。</summary>
    private void BuildBody()
    {
        if (_capturingHotkey != 0) _capturingHotkey = 0;

        Title = Loc.T("GameTrans 设置", "GameTrans Settings");
        double scrollOffset = _scroll?.VerticalOffset ?? 0;

        // 先卸下旧内容，避免旧控件仍挂在逻辑树上
        if (Content != null) Content = null;

        var root = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(16) };
        root.Children.Add(BuildInterfaceCard());
        root.Children.Add(Gap(12));
        root.Children.Add(BuildEngineCard());
        root.Children.Add(Gap(12));
        root.Children.Add(BuildApiCard());
        root.Children.Add(Gap(12));
        root.Children.Add(BuildHotkeyCard());
        root.Children.Add(Gap(12));
        root.Children.Add(BuildPromptCard());
        root.Children.Add(Gap(12));
        root.Children.Add(BuildOverlayCard());
        root.Children.Add(Gap(12));
        root.Children.Add(BuildAboutCard());

        var scroll = new ScrollViewer
        {
            Content = root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Theme.Bg,
        };
        scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = Theme.ScrollBarStyle;
        _scroll = scroll;

        var saveBtn = Theme.Btn(Loc.T("保存", "Save"), Save, true, 96);
        var cancelBtn = Theme.Btn(Loc.T("取消", "Cancel"), Close, false, 96);
        var bottom = new Border
        {
            Background = Theme.PanelBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10, 16, 10),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { cancelBtn, saveBtn },
            },
        };

        var layout = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        layout.Children.Add(bottom);
        layout.Children.Add(scroll);
        Content = layout;

        RefreshRegionLabel();
        RefreshPreview();

        Dispatcher.BeginInvoke(new Action(() => scroll.ScrollToVerticalOffset(scrollOffset)),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---------------- 界面语言 ----------------

    private UIElement BuildInterfaceCard()
    {
        var labels = new[] { Loc.NativeName(Loc.Chinese), Loc.NativeName(Loc.English) };
        var current = Loc.NativeName(_s.Ui.Language);
        var dd = new DropDown(labels, current, v =>
        {
            var code = string.Equals(v, labels[1], StringComparison.Ordinal) ? Loc.English : Loc.Chinese;
            SelectLanguage(code);
        }, 220);
        dd.HorizontalAlignment = HorizontalAlignment.Stretch;

        // 外观胶囊二选一（预览图样式）：选中紫色，点击立即预览，取消恢复，保存落盘。
        _themePills.Clear();
        var seg = new Grid();
        seg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        seg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var (code, label) in new[]
                 {
                     ("dark", Loc.T("黑夜模式", "Dark")),
                     ("light", Loc.T("白天模式", "Light")),
                 })
        {
            var captured = code;
            var pill = Theme.Pill(label, _s.Ui.Theme == code, () => SelectTheme(captured));
            pill.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(pill, code == "dark" ? 0 : 1);
            _themePills[code] = pill;
            seg.Children.Add(pill);
        }
        var segHost = new Border
        {
            Background = Theme.PanelBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(3),
            Child = seg,
        };

        return Theme.Card(Loc.T("语言与外观", "Language & appearance"),
            Theme.Field(Loc.T("语言", "Language"), dd, LabelW),
            Theme.Field(Loc.T("外观", "Appearance"), segHost, LabelW));
    }

    private void SelectTheme(string code)
    {
        if (_s.Ui.Theme == code) return;
        _s.Ui.Theme = code;
        Theme.ApplyMode(_s.Ui.IsLight);
        Background = Theme.Bg;
        Foreground = Theme.Text;
        BuildBody();
    }

    // ---------------- 翻译引擎（胶囊） ----------------

    private UIElement BuildEngineCard()
    {
        _enginePills.Clear();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var code in TranslationProviders.All)
        {
            var label = code switch
            {
                TranslationProviders.Google => Loc.T("Google 免费", "Google free"),
                TranslationProviders.Microsoft => Loc.T("微软免费", "Microsoft free"),
                TranslationProviders.Custom => Loc.T("自定义 AI", "Custom AI"),
                _ => "DeepSeek AI",
            };
            var captured = code;
            var pill = Theme.Pill(label,
                TranslationProviders.Normalize(_s.Api.Provider) == code,
                () => SelectProvider(captured));
            if (row.Children.Count > 0) pill.Margin = new Thickness(8, 0, 0, 0);
            _enginePills[code] = pill;
            row.Children.Add(pill);
        }

        var hint = Theme.L(Loc.F(
            "各引擎配置独立保存，互不覆盖 · {0} 循环切换",
            "Each engine keeps its own settings · {0} cycles engines", _s.Hotkeys.EngineText),
            12, Theme.Sub);
        hint.Margin = new Thickness(0, 8, 0, 0);

        return Theme.Card(Loc.T("翻译引擎", "Engine"), row, hint);
    }

    private void SelectProvider(string code)
    {
        _s.Api.Provider = code;
        RefreshEnginePills();
        RefreshPreview();
    }

    private void RefreshEnginePills()
    {
        foreach (var (code, pill) in _enginePills)
            Theme.RefreshPill(pill, TranslationProviders.Normalize(_s.Api.Provider) == code);
    }

    /// <summary>切换界面语言（下拉框与自检共用）：更新配置、按需跟随默认站点，并就地重建页面。</summary>
    private void SelectLanguage(string code)
    {
        if (code == _s.Ui.Language) return;

        _s.Ui.Language = code;
        Loc.SetLanguage(code);
        if (!_siteTouched)
        {
            var site = ApiSites.DefaultFor(code);
            _s.Api.Site = site.Code;
            _s.Api.BaseUrl = site.BaseUrl;
        }

        BuildBody();
    }

    /// <summary>测试钩子：按与下拉框相同的流程切换语言。</summary>
    internal void SelectLanguageForTest(string code) => SelectLanguage(Loc.NormalizeLanguage(code));

    // ---------------- 接口 ----------------

    private PasswordBox CreateKeyBox()
    {
        var box = new PasswordBox
        {
            Password = _keyPassword,
            FontFamily = Theme.Mono,
            FontSize = 13,
            PasswordChar = '●',
            Padding = new Thickness(6, 4, 6, 4),
            Background = Theme.InputBg,
            Foreground = Theme.Text,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
        };
        box.PasswordChanged += (_, _) => _keyPassword = box.Password;
        return box;
    }

    private UIElement BuildApiCard()
    {
        var keyBox = CreateKeyBox();
        _keyBox = keyBox;
        var testLabel = new TextBlock
        {
            FontSize = 12,
            Foreground = Theme.Sub,
            TextWrapping = TextWrapping.Wrap,
        };
        _testLabel = testLabel;

        var testBtn = Theme.Btn(Loc.T("✓ 测试 DeepSeek", "✓ Test DeepSeek"),
            () => _ = TestAsync(TranslationProviders.DeepSeek, _testLabel), false, 140);

        var baseUrlBox = Theme.T("");
        _baseUrlBox = baseUrlBox;
        baseUrlBox.Text = _s.Api.BaseUrl;
        baseUrlBox.TextChanged += (_, _) => _s.Api.BaseUrl = baseUrlBox.Text;

        var model = Theme.T("");
        model.Text = _s.Api.Model;
        model.TextChanged += (_, _) => _s.Api.Model = model.Text;

        var detail = new DropDown(new[] { "auto", "high", "original", "low" }, _s.Api.ScreenshotDetail,
            v => _s.Api.ScreenshotDetail = v, 150);
        _screenshotDetailDrop = detail;

        var siteLabels = ApiSites.All.Select(s => s.Display).ToArray();
        var site = new DropDown(siteLabels, ApiSites.Resolve(_s.Api.Site).Display, v =>
        {
            var picked = ApiSites.Resolve(ApiSites.CodeFromDisplay(v));
            _siteTouched = true;
            _s.Api.Site = picked.Code;
            _s.Api.BaseUrl = picked.BaseUrl;
            if (_baseUrlBox != null) _baseUrlBox.Text = picked.BaseUrl;
            RefreshSiteLinks();
        }, 180);

        var siteLinks = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8),
        };
        _siteLinks = siteLinks;
        RefreshSiteLinks();

        site.HorizontalAlignment = HorizontalAlignment.Stretch;

        var maxTokens = Theme.T(_s.Api.MaxTokens.ToString());
        maxTokens.TextChanged += (_, _) =>
        {
            if (int.TryParse(maxTokens.Text, out var v)) _s.Api.MaxTokens = v;
        };

        var temp = Theme.T(_s.Api.Temperature.ToString("0.##"));
        temp.TextChanged += (_, _) =>
        {
            if (Theme.TryParseDouble(temp.Text, out var v)) _s.Api.Temperature = v;
        };

        var timeout = Theme.T(_s.Api.TimeoutSeconds.ToString());
        timeout.TextChanged += (_, _) =>
        {
            if (int.TryParse(timeout.Text, out var v)) _s.Api.TimeoutSeconds = v;
        };

        var thinking = Theme.Chk(Loc.T("打开思考", "Enable thinking"), _s.Api.EnableThinking, v =>
            _s.Api.EnableThinking = v);
        _thinkingCheck = thinking;
        var thinkingHint = Theme.L(Loc.T(
                "此选项会显著增加翻译延迟，不建议开启。",
                "This option significantly increases translation latency and is not recommended."),
            12, Theme.Sub);
        _thinkingHint = thinkingHint;

        var detailHint = Theme.L(Loc.T(
            "默认 auto（当前等同 original）；high / original 保留原图像素；low 缩放至 512×512，小字号文本可能损失细节。",
            "Default auto (currently equivalent to original); high / original keeps the original pixels; low downscales to 512×512 and may lose small text."),
            12, Theme.Sub);

        var advancedContent = new StackPanel { Orientation = Orientation.Vertical };
        advancedContent.Children.Add(StackField("max_tokens", maxTokens));
        advancedContent.Children.Add(StackField("temperature", temp));
        advancedContent.Children.Add(StackField(Loc.T("超时(秒)", "Timeout (s)"), timeout));
        advancedContent.Children.Add(StackField(Loc.T("截图细节", "Image detail"), detail));
        advancedContent.Children.Add(detailHint);
        var apiAdvanced = new FoldPanel(Loc.T("高级参数", "Advanced"), advancedContent)
        {
            Margin = new Thickness(0, 4, 0, 0),
        };
        _apiAdvanced = apiAdvanced;

        var siteNote = Theme.L(Loc.T(
            "中国站与国际站共用官方 API 端点 https://api.deepseek.com；此选项决定开放平台入口、文档语言与账号区域，API Key 也按站点对应的账号申请。",
            "Both sites share the official endpoint https://api.deepseek.com. This option selects the open-platform entry, docs language and account region; request the API key on the matching platform."),
            12, Theme.Sub);

        // 接口配置左右并排两个方块（预览图样式）：表面只留 Key/选择/保存测试，
        // 其余字段收进各自「更多」展开区，功能与持久化逻辑不变。
        var deepSeekMore = new StackPanel { Orientation = Orientation.Vertical };
        deepSeekMore.Children.Add(StackField(Loc.T("目标 API", "Target API"), site));
        deepSeekMore.Children.Add(StackField("Base URL", baseUrlBox));
        deepSeekMore.Children.Add(siteLinks);
        deepSeekMore.Children.Add(siteNote);
        deepSeekMore.Children.Add(new Border { Height = 6 });
        deepSeekMore.Children.Add(StackField(Loc.T("DeepSeek 模型", "DeepSeek model"), model));
        deepSeekMore.Children.Add(thinking);
        deepSeekMore.Children.Add(thinkingHint);
        deepSeekMore.Children.Add(apiAdvanced);
        var saveDeepSeekBtn = Theme.Btn(Loc.T("保存 DeepSeek 配置", "Save DeepSeek settings"),
            () => PersistApiSection(showToast: true), false, 170);
        deepSeekMore.Children.Add(new Border { Height = 8 });
        deepSeekMore.Children.Add(saveDeepSeekBtn);

        var deepSeekContent = new StackPanel { Orientation = Orientation.Vertical };
        deepSeekContent.Children.Add(Theme.L(
            Loc.T("✦ DeepSeek AI 独立配置", "✦ DeepSeek AI (separate)"), 14, Theme.Text, true));
        deepSeekContent.Children.Add(new Border { Height = 10 });
        deepSeekContent.Children.Add(StackField("API Key", keyBox));
        deepSeekContent.Children.Add(testBtn);
        deepSeekContent.Children.Add(testLabel);
        deepSeekContent.Children.Add(new FoldPanel(Loc.T("更多", "More"), deepSeekMore)
        {
            Margin = new Thickness(0, 6, 0, 0),
        });
        var deepSeekSection = new Border
        {
            Background = Theme.InputBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 14),
            Child = deepSeekContent,
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var customSection = BuildCustomApiSection();
        Grid.SetColumn(deepSeekSection, 0);
        Grid.SetColumn((UIElement)customSection, 2);
        grid.Children.Add(deepSeekSection);
        grid.Children.Add((UIElement)customSection);

        return Theme.Card(Loc.T("接口配置", "API settings"), grid);
    }


    // ---------------- 自定义 AI 接口 ----------------

    /// <summary>当前正在编辑的自定义接口（与「当前使用」保持一致）。</summary>
    private CustomApiProfile? EditingCustom =>
        _s.Api.CustomApis.FirstOrDefault(p => p.Id == _editingCustomId);

    private string CustomLabel(int index, CustomApiProfile profile)
    {
        bool hasKey = _customKeys.TryGetValue(profile.Id, out var k) &&
                      !string.IsNullOrWhiteSpace(k);
        string status = hasKey
            ? Loc.T("（已保存 Key）", " (key saved)")
            : profile.IsLocal
                ? Loc.T("（本地免 Key）", " (local, no key)")
                : Loc.T("（未填 Key）", " (no key yet)");
        return $"{index + 1}. {profile.DisplayName}{status}";
    }

    /// <summary>
    /// 自定义 AI 接口编辑区：已保存接口下拉（增删改）+ 预置模板一键填充
    /// + 名称 / Base URL / API Key / 模型名。选中即为当前使用接口。
    /// </summary>
    private UIElement BuildCustomApiSection()
    {
        var more = new StackPanel { Orientation = Orientation.Vertical };

        var intro = Theme.L(Loc.T(
            "与 DeepSeek 完全分开；F8 需视觉模型，Key 加密保存。",
            "Separate from DeepSeek; F8 needs a vision model; keys are encrypted."),
            12, Theme.Sub);
        intro.TextWrapping = TextWrapping.Wrap;
        more.Children.Add(intro);
        more.Children.Add(new Border { Height = 8 });

        // 已保存接口选择 + 新增 / 删除
        var customDrop = new DropDown(Array.Empty<string>(), "", label =>
        {
            int index = CustomLabels().IndexOf(label);
            if (index < 0 || index >= _s.Api.CustomApis.Count) return;
            SelectCustom(_s.Api.CustomApis[index].Id);
        }, 220);
        _customDrop = customDrop;
        var addBtn = Theme.Btn(Loc.T("新增", "Add"), AddCustom, false, 72);
        var deleteBtn = Theme.Btn(Loc.T("删除", "Delete"), DeleteCustom, false, 72);
        customDrop.HorizontalAlignment = HorizontalAlignment.Stretch;

        // 预置模板：只用来新增接口，绝不覆盖已保存接口（旧版会把当前接口改名并清空 Key）。
        // 下拉默认停在占位项，选完自动回到占位项，避免看起来像「当前接口是 Gemini」。
        var templatePlaceholder = Loc.T("选择模板新增接口…", "Pick a template to add…");
        var templateLabels = new[] { templatePlaceholder }
            .Concat(CustomAiTemplates.All.Select(tpl => tpl.Name)).ToArray();
        var templateDrop = new DropDown(templateLabels, templatePlaceholder, label =>
        {
            var template = CustomAiTemplates.All.FirstOrDefault(tpl => tpl.Name == label);
            if (template != null) ApplyCustomTemplate(template);
            _templateDrop?.SetItems(templateLabels, templatePlaceholder);
        }, 220);
        _templateDrop = templateDrop;
        var templateHint = Theme.L(Loc.T(
            "选模板会新增一个接口（自动填名称 / 地址 / 示例模型，Key 自己填），不会覆盖已保存的接口和 Key；已有同模板接口时直接切换到它。",
            "Picking a template adds a new API (name / URL / example model prefilled; add your own key). It never overwrites a saved API or its key; if that template already exists, it just switches to it."),
            12, Theme.Sub);
        templateHint.TextWrapping = TextWrapping.Wrap;
        templateDrop.HorizontalAlignment = HorizontalAlignment.Stretch;
        more.Children.Add(StackField(Loc.T("预置模板", "Template"), templateDrop));
        more.Children.Add(templateHint);
        more.Children.Add(new Border { Height = 6 });

        var nameBox = Theme.T("");
        _customNameBox = nameBox;
        nameBox.TextChanged += (_, _) =>
        {
            if (_refreshingCustom || EditingCustom == null) return;
            EditingCustom.Name = nameBox.Text;
            RefreshCustomDrop();
        };
        more.Children.Add(StackField(Loc.T("接口名称", "API name"), nameBox));

        var baseBox = Theme.T("");
        _customBaseBox = baseBox;
        baseBox.TextChanged += (_, _) =>
        {
            if (_refreshingCustom || EditingCustom == null) return;
            EditingCustom.BaseUrl = baseBox.Text;
            RefreshCustomHint();
        };
        more.Children.Add(StackField(Loc.T("接口地址", "API URL"), baseBox));

        var keyBox = new PasswordBox
        {
            FontFamily = Theme.Mono,
            FontSize = 13,
            PasswordChar = '●',
            Padding = new Thickness(6, 4, 6, 4),
            Background = Theme.InputBg,
            Foreground = Theme.Text,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
        };
        _customKeyBox = keyBox;
        keyBox.PasswordChanged += (_, _) =>
        {
            if (_refreshingCustom || EditingCustom == null) return;
            _customKeys[EditingCustom.Id] = keyBox.Password;
            RefreshCustomDrop();
            RefreshCustomHint();
        };
        more.Children.Add(StackField(Loc.T("接口 Key", "API key"), keyBox));

        var modelBox = Theme.T("");
        _customModelBox = modelBox;
        modelBox.TextChanged += (_, _) =>
        {
            if (_refreshingCustom || EditingCustom == null) return;
            EditingCustom.Model = modelBox.Text;
            RefreshCustomHint();
        };
        more.Children.Add(StackField(Loc.T("接口模型", "API model"), modelBox));

        var hint = Theme.L("", 12, Theme.Sub);
        hint.TextWrapping = TextWrapping.Wrap;
        _customHint = hint;
        more.Children.Add(hint);
        more.Children.Add(new Border { Height = 6 });

        // 自定义接口自己的测试按钮：只测当前选中的自定义接口，与 DeepSeek 测试分开。
        var customTestLabel = new TextBlock
        {
            FontSize = 12,
            Foreground = Theme.Sub,
            TextWrapping = TextWrapping.Wrap,
        };
        _customTestLabel = customTestLabel;
        var customTestBtn = Theme.Btn(Loc.T("测试自定义接口", "Test custom API"),
            () => _ = TestAsync(TranslationProviders.Custom, _customTestLabel), false, 150);
        var saveCustomBtn = Theme.Btn(Loc.T("保存接口列表", "Save API list"),
            () => PersistApiSection(showToast: true), true, 140);
        var persistHint = Theme.L(Loc.T(
            "粘贴 Key 后点「保存接口列表」立即存盘；切换接口、新增接口、关窗口时也会自动保存，已保存的接口不会消失。",
            "After pasting a key, click Save API list to store it immediately. Switching APIs, adding one, or closing this window also auto-saves; saved APIs never disappear."),
            12, Theme.Sub);
        persistHint.TextWrapping = TextWrapping.Wrap;
        more.Children.Add(persistHint);

        var fold = new FoldPanel(Loc.T("更多", "More"), more)
        {
            Margin = new Thickness(0, 6, 0, 0),
        };
        _customFold = fold;

        var content = new StackPanel { Orientation = Orientation.Vertical };
        content.Children.Add(Theme.L(
            Loc.T("✦ 自定义 AI 接口", "✦ Custom AI APIs"), 14, Theme.Text, true));
        content.Children.Add(new Border { Height = 10 });
        content.Children.Add(StackField(Loc.T("已保存接口", "Saved APIs"), customDrop));
        content.Children.Add(Theme.Row(8, saveCustomBtn, customTestBtn));
        content.Children.Add(customTestLabel);
        content.Children.Add(fold);
        var addRow = Theme.Row(8, addBtn, deleteBtn);
        addRow.Margin = new Thickness(0, 8, 0, 0);
        more.Children.Insert(0, addRow);

        RefreshCustomDrop();
        RefreshCustomFields();
        return new Border
        {
            Background = Theme.InputBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 14),
            Child = content,
        };
    }

    private List<string> CustomLabels() =>
        _s.Api.CustomApis.Select((profile, i) => CustomLabel(i, profile)).ToList();

    private void RefreshCustomDrop()
    {
        if (_customDrop == null) return;
        var labels = CustomLabels();
        if (labels.Count == 0)
        {
            _customDrop.SetItems(
                new[] { Loc.T("（暂无，点新增或选模板）", "(none yet — Add or pick a template)") },
                Loc.T("（暂无，点新增或选模板）", "(none yet — Add or pick a template)"));
            return;
        }

        int index = _s.Api.CustomApis.FindIndex(p => p.Id == _editingCustomId);
        _customDrop.SetItems(labels, labels[Math.Max(0, index)]);
    }

    /// <summary>把编辑区字段刷成当前编辑接口的值（程序赋值不触发回写）。</summary>
    private void RefreshCustomFields()
    {
        var profile = EditingCustom;
        _refreshingCustom = true;
        try
        {
            if (_customNameBox != null)
            {
                _customNameBox.Text = profile?.Name ?? "";
                _customNameBox.IsEnabled = profile != null;
            }

            if (_customBaseBox != null)
            {
                _customBaseBox.Text = profile?.BaseUrl ?? "";
                _customBaseBox.IsEnabled = profile != null;
            }

            if (_customModelBox != null)
            {
                _customModelBox.Text = profile?.Model ?? "";
                _customModelBox.IsEnabled = profile != null;
            }

            if (_customKeyBox != null)
            {
                _customKeyBox.Password = profile != null &&
                                         _customKeys.TryGetValue(profile.Id, out var plain)
                    ? plain
                    : "";
                _customKeyBox.IsEnabled = profile != null;
            }
        }
        finally
        {
            _refreshingCustom = false;
        }

        RefreshCustomHint();
    }

    private void RefreshCustomHint()
    {
        if (_customHint == null) return;
        var profile = EditingCustom;
        if (profile == null)
        {
            _customHint.Text = Loc.T(
                "还没有自定义接口：点「新增」自己填，或从预置模板选一个。",
                "No custom API yet: click Add to fill one in, or pick a template.");
            return;
        }

        bool hasKey = _customKeys.TryGetValue(profile.Id, out var plain) &&
                      !string.IsNullOrWhiteSpace(plain);
        _customHint.Text = !profile.IsConfigured
            ? Loc.T("还差接口地址或模型名，填完整后点下方「测试自定义接口」验证。",
                "API URL or model is still missing. Fill both, then use Test custom API below.")
            : !hasKey && !profile.IsLocal
                ? Loc.T("还没填 API Key（本地接口如 Ollama 可不填）。填好后把引擎切到「自定义 AI」即可使用。",
                    "No API key yet (local APIs such as Ollama may skip it). Add one, then switch the engine to Custom AI.")
                : Loc.F("当前接口「{0}」已就绪：引擎选「自定义 AI」或按 F10 切到它即可；下方按钮只测这个自定义接口。",
                    "API \"{0}\" is ready: select the Custom AI engine or press F10 to reach it. The button below tests only this custom API.",
                    profile.DisplayName);
    }

    /// <summary>选中某个已保存接口：同时设为当前使用接口并刷新编辑区。</summary>
    private void SelectCustom(string id, bool persist = true)
    {
        _editingCustomId = id;
        _s.Api.CustomApiId = id;
        RefreshCustomDrop();
        RefreshCustomFields();
        // 切换接口时把当前列表（含刚粘贴的 Key）立即落盘，切换不会让已保存接口消失。
        if (persist) PersistApiSection(showToast: false);
    }

    /// <summary>
    /// 把 API 区（DeepSeek 配置 + 全部自定义接口及各自 Key）单独落盘并同步运行中配置，
    /// 不影响设置页其他未保存的修改。新增 / 切换 / 删除接口、点保存按钮、关窗口时调用，
    /// 保证粘贴保存的 API 一直存在，不会因切换或新增新接口而消失。
    /// </summary>
    private void PersistApiSection(bool showToast)
    {
        _s.Api.NormalizeCustomApis();
        SettingsStore.SaveApiKey(_s, _keyPassword);
        foreach (var profile in _s.Api.CustomApis)
            SettingsStore.SaveCustomApiKey(profile,
                _customKeys.TryGetValue(profile.Id, out var plain) ? plain : "");
        if (_onApiSaved != null)
        {
            var apiClone = JsonSerializer.Deserialize<ApiOptions>(
                JsonSerializer.Serialize(_s.Api, AppSettings.JsonOpts), AppSettings.JsonOpts);
            if (apiClone != null) _onApiSaved(apiClone);
        }

        if (showToast)
            ToastWindow.ShowToast(Loc.F(
                "已保存：DeepSeek 配置 + {0} 个自定义接口，切换 / 新增不会消失。",
                "Saved: DeepSeek settings + {0} custom API(s). Switching or adding more will not lose them.",
                _s.Api.CustomApis.Count), false);
    }

    /// <summary>自检钩子：给当前编辑接口填一个测试 Key（不回显内容）。</summary>
    internal void SetCustomKeyForTest(string plain)
    {
        if (EditingCustom == null) throw new InvalidOperationException("没有正在编辑的自定义接口");
        _customKeys[EditingCustom.Id] = plain;
        RefreshCustomDrop();
        RefreshCustomHint();
    }

    private void AddCustom()
    {
        if (_s.Api.CustomApis.Count >= CustomApiProfile.MaxProfiles)
        {
            ToastWindow.ShowToast(Loc.F("最多保存 {0} 个自定义接口",
                "At most {0} custom APIs can be saved", CustomApiProfile.MaxProfiles), true);
            return;
        }

        var profile = new CustomApiProfile
        {
            Name = Loc.F("自定义接口 {0}", "Custom API {0}", _s.Api.CustomApis.Count + 1),
        };
        _s.Api.CustomApis.Add(profile);
        _customKeys[profile.Id] = "";
        SelectCustom(profile.Id, persist: false);
        PersistApiSection(showToast: false);
    }

    private void DeleteCustom()
    {
        var profile = EditingCustom;
        if (profile == null) return;
        _s.Api.CustomApis.Remove(profile);
        _customKeys.Remove(profile.Id);
        var next = _s.Api.CustomApis.FirstOrDefault();
        _editingCustomId = next?.Id;
        _s.Api.CustomApiId = next?.Id ?? "";
        RefreshCustomDrop();
        RefreshCustomFields();
        PersistApiSection(showToast: false);
    }

    /// <summary>
    /// 套用预置模板：只新增接口，绝不覆盖已保存接口的名称 / 地址 / 模型 / Key。
    /// 已有同地址接口时直接切换到它（旧版会把当前接口改成模板并清空 Key，
    /// 导致智谱接口被 Gemini 模板冲掉）。
    /// </summary>
    private void ApplyCustomTemplate(CustomAiTemplate template)
    {
        static string Norm(string? url) => (url ?? "").Trim().TrimEnd('/').ToLowerInvariant();
        var existing = _s.Api.CustomApis.FirstOrDefault(
            p => Norm(p.BaseUrl) == Norm(template.BaseUrl));
        if (existing != null)
        {
            SelectCustom(existing.Id, persist: false);
            PersistApiSection(showToast: false);
            ToastWindow.ShowToast(Loc.F(
                "已有接口「{0}」，已切换到它，没有覆盖任何配置。",
                "API \"{0}\" already exists; switched to it without overwriting anything.",
                existing.DisplayName), false);
            return;
        }

        if (_s.Api.CustomApis.Count >= CustomApiProfile.MaxProfiles)
        {
            ToastWindow.ShowToast(Loc.F("最多保存 {0} 个自定义接口",
                "At most {0} custom APIs can be saved", CustomApiProfile.MaxProfiles), true);
            return;
        }

        var profile = CustomAiTemplates.CreateProfile(template);
        _s.Api.CustomApis.Add(profile);
        _customKeys[profile.Id] = "";
        SelectCustom(profile.Id, persist: false);
        PersistApiSection(showToast: false);
        ToastWindow.ShowToast(Loc.F("已新增接口「{0}」：{1}。请填写接口 Key 后保存。",
            "Added API \"{0}\": {1}. Add its API key, then Save.",
            template.Name, template.Note), false);
    }

    /// <summary>自检钩子：按模板名走与下拉框相同的套用流程。</summary>
    internal void ApplyCustomTemplateForTest(string templateName)
    {
        var template = CustomAiTemplates.All.FirstOrDefault(tpl => tpl.Name == templateName)
                       ?? throw new InvalidOperationException("找不到模板: " + templateName);
        ApplyCustomTemplate(template);
    }

    /// <summary>自检钩子：当前草稿中的自定义接口（名称 + 是否有 Key），不暴露 Key 内容。</summary>
    internal string[] CustomProfilesForTest => _s.Api.CustomApis
        .Select(p => p.DisplayName + "|" +
                     (_customKeys.TryGetValue(p.Id, out var k) && !string.IsNullOrWhiteSpace(k)
                         ? "key" : "nokey"))
        .ToArray();

    /// <summary>自检钩子：读取 / 切换“打开思考”复选框，验证界面与配置同步。</summary>
    internal bool ThinkingCheckedForTest => _thinkingCheck?.IsChecked == true;

    internal string ThinkingHintForTest => _thinkingHint?.Text ?? "";

    internal bool ThinkingOptionForTest => _s.Api.EnableThinking;

    internal void ToggleThinkingForTest(bool on)
    {
        if (_thinkingCheck != null) _thinkingCheck.IsChecked = on;
    }

    internal bool ApiAdvancedExpandedForTest => _apiAdvanced?.IsExpanded == true;

    internal bool PromptAdvancedExpandedForTest => _promptAdvanced?.IsExpanded == true;

    internal void ToggleApiAdvancedForTest() => _apiAdvanced?.Toggle();

    internal void TogglePromptAdvancedForTest() => _promptAdvanced?.Toggle();

    internal string ScreenshotDetailValueForTest => _screenshotDetailDrop?.Value ?? "";

    internal string ScreenshotDetailOptionForTest => _s.Api.ScreenshotDetail;

    /// <summary>按当前目标 API 刷新「开放平台 / 文档 / 官网」跳转链接。</summary>
    private void RefreshSiteLinks()
    {
        if (_siteLinks == null) return;
        _siteLinks.Children.Clear();
        var site = ApiSites.Resolve(_s.Api.Site);

        _siteLinks.Children.Add(Theme.Link(
            Loc.F("开放平台 {0} ↗", "Open platform {0} ↗", site.PlatformHost), site.PlatformUrl));
        _siteLinks.Children.Add(new Border { Width = 14 });
        _siteLinks.Children.Add(Theme.Link(Loc.T("API 文档 ↗", "API docs ↗"), site.DocsUrl));
        _siteLinks.Children.Add(new Border { Width = 14 });
        _siteLinks.Children.Add(Theme.Link(Loc.T("官网 ↗", "Website ↗"), site.WebsiteUrl));
    }

    /// <summary>
    /// 分区测试：DeepSeek 区按钮只测 DeepSeek，自定义区按钮只测当前选中的自定义接口，
    /// 不受当前翻译引擎选择影响，避免测错对象还以为是另一个接口通了。
    /// </summary>
    private async Task TestAsync(string provider, TextBlock? label)
    {
        if (label == null) return;
        label.Foreground = Theme.Sub;
        label.Text = Loc.T("测试中…", "Testing…");
        var probe = Clone(_s);
        probe.Api.Provider = provider;
        probe.Api.TimeoutSeconds = Math.Max(15, probe.Api.TimeoutSeconds);
        foreach (var profile in probe.Api.CustomApis)
            if (_customKeys.TryGetValue(profile.Id, out var plain))
                SettingsStore.SaveCustomApiKey(profile, plain);
        var r = await _client.TestAsync(probe, _keyPassword, CancellationToken.None);
        if (r.Ok)
        {
            label.Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0xE0, 0x9E));
            label.Text = Loc.F("连接正常 · {0} ms · 返回：{1}", "Connected · {0} ms · reply: {1}",
                r.ElapsedMs, r.Text.Replace("\n", " "));
        }
        else
        {
            label.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
            label.Text = Loc.T("连接失败：", "Connection failed: ") + r.Error;
        }
    }

    // ---------------- 翻译行为 ----------------

    private UIElement BuildPromptCard()
    {
        var gameLabels = _s.Games.List.Select(g => g.DisplayName).ToArray();
        var gameDrop = new DropDown(gameLabels, _s.Games.CurrentProfile.DisplayName,
            SwitchGameByDisplay, 200);
        var editGamesBtn = Theme.Btn(Loc.T("编辑…", "Edit…"), EditGames, false, 72);

        var src = LanguageDrop(_s.Prompt.SourceLanguage, allowAuto: true,
            v => _s.Prompt.SourceLanguage = v, 150);
        var dst = LanguageDrop(_s.Prompt.TargetLanguage, allowAuto: false,
            v => _s.Prompt.TargetLanguage = v, 150);
        var inSrc = LanguageDrop(_s.Prompt.InputSourceLanguage, allowAuto: true,
            v => _s.Prompt.InputSourceLanguage = v, 150);
        var inDst = LanguageDrop(_s.Prompt.InputTargetLanguage, allowAuto: false,
            v => _s.Prompt.InputTargetLanguage = v, 150);

        var styleValues = InputStylePresets.All.Select(p => p.Code).ToArray();
        var styleLabels = InputStylePresets.All.Select(p => p.DisplayName).ToArray();
        var styleDrop = MappedDrop(styleValues, styleLabels, _s.Prompt.InputStyle, v =>
        {
            _s.Prompt.InputStyle = v;
            RefreshInputStyleHint();
        }, 230);
        _inputStyleDrop = styleDrop;
        var styleHint = Theme.L("", 12, Theme.Sub);
        styleHint.TextWrapping = TextWrapping.Wrap;
        _inputStyleHint = styleHint;
        RefreshInputStyleHint();

        var screenLabel = Loc.F("截图翻译 {0}", "Screen {0}", _s.Hotkeys.TranslateText);
        var inputLabel = Loc.F("输入翻译 {0}", "Input {0}", _s.Hotkeys.InputText);
        var sourceLabel = Theme.L(Loc.T("源语言", "Source"), 12, Theme.Sub);
        var targetLabel = Theme.L(Loc.T("目标语言", "Target"), 12, Theme.Sub);

        int GlossaryCount() => _s.Glossary?.Count(g => !string.IsNullOrWhiteSpace(g.Term)) ?? 0;
        Button? glossBtn = null;
        glossBtn = Theme.Btn(GlossaryButtonText(GlossaryCount()), () =>
        {
            var edited = GlossaryWindow.Edit(_s.Glossary, _s.Games.CurrentProfile.DisplayName, this);
            if (edited == null) return;
            _s.Glossary = edited;
            if (glossBtn != null) glossBtn.Content = GlossaryButtonText(GlossaryCount());
            RefreshPreview();
        }, false, 320);

        var modeValues = new[] { "translated", "bilingual", "ocr" };
        var modeLabels = new[]
        {
            Loc.T("仅译文（默认）", "Translated only (default)"),
            Loc.T("原文 + 译文", "Original + translation"),
            Loc.T("仅识别（不翻译）", "Recognize only (no translation)"),
        };
        var mode = MappedDrop(modeValues, modeLabels, _s.Prompt.OutputMode, v => _s.Prompt.OutputMode = v, 230);

        var modeHint = Theme.L(Loc.T(
            "仅译文：只输出目标语言译文（默认）；原文 + 译文：逐行输出「原文 ⇢ 译文」；仅识别：只转写原文，不做翻译。",
            "Translated only: output the target language only (default); Original + translation: one line per pair; Recognize only: transcribe the original text."),
            12, Theme.Sub);

        var extra = Theme.T(_s.Prompt.ExtraInstruction, double.NaN, true, 3);
        extra.TextChanged += (_, _) => _s.Prompt.ExtraInstruction = extra.Text;

        var sys = Theme.T(_s.Prompt.SystemPrompt, double.NaN, true, 5);
        sys.TextChanged += (_, _) => _s.Prompt.SystemPrompt = sys.Text;

        var simulate = Theme.Chk(
            Loc.F("模拟输入：{0} 译文直接键入游戏（不写剪贴板）",
                "Simulated input: type the {0} result into the game (no clipboard)", _s.Hotkeys.InputText),
            _s.Behavior.SimulateInput, v =>
            {
                _s.Behavior.SimulateInput = v;
                UpdateSimulateWarning();
            });
        var simulateHint = Theme.L(Loc.F(
            "开启后，{0} 翻译完成会把译文自动模拟键入当前游戏窗口；请先在游戏里打开聊天输入框，程序不会自动按 Enter 发送。默认关闭，使用「复制到剪贴板 + 手动粘贴」。",
            "When enabled, the {0} translation is typed into the current game window by simulated keystrokes; open the in-game chat box first — the app does not press Enter for you. Off by default (clipboard + manual paste).",
            _s.Hotkeys.InputText), 12, Theme.Sub);
        var simulateWarning = BuildSimulateWarning();

        var advancedContent = new StackPanel { Orientation = Orientation.Vertical };
        advancedContent.Children.Add(Theme.Field(Loc.T("附加指令", "Extra instructions"), extra, LabelW));
        advancedContent.Children.Add(Theme.Field(Loc.T("自定义提示词", "Custom prompt"), sys, LabelW));
        advancedContent.Children.Add(Theme.L(Loc.T("留空时使用内置模板（含分行保持与术语约束）。",
            "Leave empty to use the built-in template (keeps line breaks and glossary constraints)."), 12, Theme.Sub));
        var promptAdvanced = new FoldPanel(Loc.T("高级", "Advanced"), advancedContent)
        {
            Margin = new Thickness(0, 6, 0, 0),
        };
        _promptAdvanced = promptAdvanced;

        return Theme.Card(Loc.T("翻译行为", "Translation"),
            Theme.Field(Loc.T("目标游戏", "Target game"), Theme.Row(10, gameDrop, editGamesBtn), LabelW),
            Theme.L(Loc.T(
                "写入提示词以约束该作品的术语与语气。「通用」不带具体作品名。识别区域与术语表按游戏分别保存，切换游戏会同时切换这两项；点「编辑…」可新增、重命名或删除游戏。",
                 "Added to the prompt to constrain terms and tone; \"General\" uses no specific title. The capture region and glossary are stored per game and switch together with it; click Edit… to add, rename or delete games."),
                12, Theme.Sub),
            new Border { Height = 8 },
            Theme.Field(screenLabel, Theme.Row(8, sourceLabel, src, Theme.L("→", 13, Theme.Sub), targetLabel, dst), LabelW),
            Theme.Field(inputLabel, Theme.Row(8, Theme.L(Loc.T("源语言", "Source"), 12, Theme.Sub), inSrc,
                Theme.L("→", 13, Theme.Sub), Theme.L(Loc.T("目标语言", "Target"), 12, Theme.Sub), inDst), LabelW),
            Theme.Field(Loc.T("语言预设（F9）", "Language preset (F9)"), styleDrop, LabelW),
            styleHint,
            simulate,
            simulateHint,
            simulateWarning,
            new Border { Height = 8 },
            Theme.Field(Loc.T("输出模式", "Output mode"), mode, LabelW),
            modeHint,
            Theme.Field(Loc.T("术语表", "Glossary"), glossBtn!, LabelW),
            Theme.L(Loc.T("术语表属于当前目标游戏；切换游戏后显示该游戏自己的词条。",
                "The glossary belongs to the current target game; switching games shows that game's entries."),
                12, Theme.Sub),
            promptAdvanced);
    }

    /// <summary>设置页切换目标游戏：只改当前选择，保存时随其余修改一起落盘。</summary>
    private void SwitchGameByDisplay(string display)
    {
        var labels = _s.Games.List.Select(g => g.DisplayName).ToArray();
        int index = Array.IndexOf(labels, display);
        if (index < 0 || index >= _s.Games.List.Count) return;
        var target = _s.Games.List[index];
        if (string.Equals(target.Name, _s.Games.Current, StringComparison.Ordinal)) return;
        _s.Games.Current = target.Name;
        BuildBody(); // 区域标签、术语表数量都随游戏变化，就地重建
    }

    private void EditGames()
    {
        var result = GameListWindow.Edit(_s.Games.List, _s.Games.Current, this);
        if (result == null) return;
        _s.Games.List = result.Games;
        _s.Games.Current = result.Current;
        _s.Games.Normalize();
        BuildBody();
    }

    /// <summary>启动页切换游戏后同步设置页草稿，避免保存时把旧选择写回去。</summary>
    internal void SyncGamesFrom(AppSettings live)
    {
        if (ReferenceEquals(live, _s)) return;
        // 深拷贝，避免设置页里未保存的区域 / 术语表编辑改到运行中的配置
        _s.Games = new GamesOptions
        {
            Current = live.Games.Current,
            List = live.Games.List.Select(g => g.Clone()).ToList(),
        };
        _s.Games.Normalize();
        BuildBody();
    }

    private static string GlossaryButtonText(int count) =>
        Loc.F("编辑术语 / 黑话对照表（{0} 项）", "Edit glossary ({0} entries)", count);

    /// <summary>「模拟输入 + 非管理员」时的醒目警示条：勾选后立即出现，不必等保存。</summary>
    private Border BuildSimulateWarning()
    {
        var warn = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(34, 0xFF, 0x6B, 0x6B)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 6, 0, 6),
            Visibility = Visibility.Collapsed,
            Child = new TextBlock
            {
                Text = "⚠ " + AdminHelper.SimulateInputShortWarning,
                FontFamily = Theme.Font,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0xB4)),
                TextWrapping = TextWrapping.Wrap,
            },
        };
        _simulateWarning = warn;
        UpdateSimulateWarning();
        return warn;
    }

    private void UpdateSimulateWarning()
    {
        if (_simulateWarning == null) return;
        _simulateWarning.Visibility = _s.Behavior.SimulateInput && !AdminHelper.IsElevated
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>语言下拉框：显示名随界面语言变化，存储为语言代码。</summary>
    private DropDown LanguageDrop(string currentCode, bool allowAuto, Action<string> onChange, double width)
    {
        var codes = allowAuto ? Languages.SourceCodes : Languages.TargetCodes;
        var labels = codes.Select(Languages.Display).ToArray();
        var current = Languages.Display(currentCode);
        return new DropDown(labels, current, v =>
        {
            var code = Languages.CodeFromDisplay(v);
            if (Array.IndexOf(codes, code) < 0) code = allowAuto ? Languages.Auto : Languages.Chinese;
            onChange(code);
        }, width);
    }

    /// <summary>值 → 本地化标签 的下拉框（内部值保持英文代码）。</summary>
    private static DropDown MappedDrop(string[] values, string[] labels, string current,
        Action<string> onChange, double width)
    {
        int index = Math.Max(0, Array.IndexOf(values, current));
        return new DropDown(labels, labels[index], v =>
        {
            int i = Array.IndexOf(labels, v);
            if (i >= 0) onChange(values[i]);
        }, width);
    }

    /// <summary>刷新 F9 语言预设的说明；只改说明，不改配置。</summary>
    private void RefreshInputStyleHint()
    {
        if (_inputStyleHint == null) return;
        var preset = InputStylePresets.Resolve(_s.Prompt.InputStyle);
        _inputStyleHint.Text = preset.Description + Loc.T(
            "\n仅用于 F9 输入翻译，不影响 F8 画面翻译；F9 窗口内可用数字键盘的 Num4 和 Num6 两个按键切换。",
            "\nF9 input translation only; F8 screen translation is unchanged. Use the Num4 and Num6 keys on the numeric keypad inside the F9 window to switch.");
    }

    /// <summary>刷新 F9 语言预设下拉框与说明（设置页内的选择或外部 F9 窗口切换后调用）。</summary>
    private void RefreshInputStyleControls()
    {
        if (_inputStyleDrop != null)
        {
            var labels = InputStylePresets.All.Select(p => p.DisplayName).ToArray();
            _inputStyleDrop.SetItems(labels, InputStylePresets.Resolve(_s.Prompt.InputStyle).DisplayName);
        }

        RefreshInputStyleHint();
    }

    /// <summary>启动页或 F9 窗口切换语言预设后，同步设置页草稿与下拉显示，避免保存时覆盖掉。</summary>
    internal void SyncInputStyleFrom(AppSettings live)
    {
        _s.Prompt.InputStyle = InputStylePresets.Normalize(live.Prompt.InputStyle);
        RefreshInputStyleControls();
    }

    /// <summary>热键切换翻译引擎后同步设置页草稿与引擎下拉框，避免保存时覆盖回旧引擎。</summary>
    internal void SyncProviderFrom(AppSettings live)
    {
        _s.Api.Provider = TranslationProviders.Normalize(live.Api.Provider);
        RefreshEnginePills();
    }

    /// <summary>自检钩子：当前草稿中的语言预设代码。</summary>
    internal string InputStyleValueForTest => _s.Prompt.InputStyle;

    /// <summary>自检钩子：语言预设下拉框当前显示的文本。</summary>
    internal string InputStyleDropValueForTest => _inputStyleDrop?.Value ?? "";

    /// <summary>自检钩子：语言预设说明文本。</summary>
    internal string InputStyleHintForTest => _inputStyleHint?.Text ?? "";

    /// <summary>自检钩子：通过真实下拉选项点击切换语言预设。</summary>
    internal void SelectInputStyleForTest(string code)
    {
        var drop = _inputStyleDrop ?? throw new InvalidOperationException("语言预设下拉框尚未创建");
        int index = InputStylePresets.IndexOf(code);
        var buttons = drop.ItemButtonsForTest;
        if (index < 0 || index >= buttons.Count)
            throw new InvalidOperationException("找不到语言预设选项: " + code);
        buttons[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    // ---------------- 叠加层 ----------------

    private UIElement BuildOverlayCard()
    {
        _preview = new OverlayContent
        {
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Width = 604,
            Height = 154,
        };

        var previewHost = new Border
        {
            Width = 620,
            Height = 170,
            Background = Theme.PanelBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            Child = _preview,
        };

        var bg = ColorField(_s.Overlay.BgColor, v => _s.Overlay.BgColor = v);
        var bgOpacity = Theme.Sld(0, 1, _s.Overlay.BgOpacity, v =>
        {
            _s.Overlay.BgOpacity = v;
            RefreshPreview();
        });
        var textColor = ColorField(_s.Overlay.TextColor, v => _s.Overlay.TextColor = v);
        var font = FontField();
        var fontSize = Theme.Sld(10, 48, _s.Overlay.FontSize, v =>
        {
            _s.Overlay.FontSize = v;
            RefreshPreview();
        });
        var padding = Theme.Sld(0, 40, _s.Overlay.Padding, v =>
        {
            _s.Overlay.Padding = v;
            RefreshPreview();
        });
        var radius = Theme.Sld(0, 32, _s.Overlay.CornerRadius, v =>
        {
            _s.Overlay.CornerRadius = v;
            RefreshPreview();
        });
        var borderW = Theme.Sld(0, 6, _s.Overlay.BorderThickness, v =>
        {
            _s.Overlay.BorderThickness = v;
            RefreshPreview();
        });
        var borderColor = ColorField(_s.Overlay.BorderColor, v => _s.Overlay.BorderColor = v);

        var alignValues = new[] { "left", "center", "right" };
        var alignLabels = new[]
        {
            Loc.T("左对齐", "Left"), Loc.T("居中", "Center"), Loc.T("右对齐", "Right"),
        };
        var align = MappedDrop(alignValues, alignLabels, _s.Overlay.TextAlign, v =>
        {
            _s.Overlay.TextAlign = v;
            RefreshPreview();
        }, 130);

        var valignValues = new[] { "center", "top", "bottom" };
        var valignLabels = new[]
        {
            Loc.T("居中", "Center"), Loc.T("顶部", "Top"), Loc.T("底部", "Bottom"),
        };
        var valign = MappedDrop(valignValues, valignLabels, _s.Overlay.VerticalAlign, v =>
        {
            _s.Overlay.VerticalAlign = v;
            RefreshPreview();
        }, 130);

        var showStatus = Theme.Chk(Loc.T("显示状态（耗时）", "Show status (latency)"), _s.Overlay.ShowStatus, v =>
        {
            _s.Overlay.ShowStatus = v;
            RefreshPreview();
        });
        var shadow = Theme.Chk(Loc.T("文字投影", "Text shadow"), _s.Overlay.TextShadow, v =>
        {
            _s.Overlay.TextShadow = v;
            RefreshPreview();
        });
        var autoFont = Theme.Chk(Loc.T("字号随区域自适应", "Auto-scale font to region"), _s.Overlay.AutoScaleFont, v =>
        {
            _s.Overlay.AutoScaleFont = v;
            RefreshPreview();
        });

        var overflowValues = new[] { "expand", "shrink" };
        var overflowLabels = new[]
        {
            Loc.T("向下扩展（默认，字号不变）", "Expand downward (default, same font size)"),
            Loc.T("缩字以适配选区", "Shrink text to fit the region"),
        };
        var overflow = MappedDrop(overflowValues, overflowLabels, _s.Overlay.OverflowMode, v =>
        {
            _s.Overlay.OverflowMode = v;
        }, 290);

        var placementValues = new[] { "overlay", "below", "above", "left", "right" };
        var placementLabels = new[]
        {
            Loc.T("覆盖选区（默认）", "Overlay the region (default)"),
            Loc.T("选区下方", "Below the region"),
            Loc.T("选区上方", "Above the region"),
            Loc.T("选区左侧", "Left of the region"),
            Loc.T("选区右侧", "Right of the region"),
        };
        var placement = MappedDrop(placementValues, placementLabels, _s.Overlay.Placement, v =>
        {
            _s.Overlay.Placement = v;
        }, 290);
        var placementHint = Theme.L(Loc.T(
            "覆盖：译文直接盖在识别区域上，译文变长时向下扩展（默认）。\n" +
            "上方 / 下方 / 左 / 右：贴在选区外侧显示，不遮挡原文；指定一侧放不下时自动翻到另一侧，两侧都放不下则回退为覆盖。",
            "Overlay: the translation covers the capture region and extends downward when longer (default).\n" +
            "Above / below / left / right: shown flush against that side so the captured text stays visible; if that side has no room the box flips to the opposite side, and falls back to overlay when neither fits."),
            12, Theme.Sub);

        var minFont = new DropDown(new[] { "10", "12", "13", "14", "16", "18" },
            ((int)_s.Overlay.MinFontSize).ToString(),
            v =>
            {
                if (double.TryParse(v, out var d)) _s.Overlay.MinFontSize = d;
            }, 90);
        var clickThrough = Theme.Chk(Loc.T("点击穿透（不拦截游戏输入）", "Click-through (game keeps input)"),
            _s.Overlay.ClickThrough, v => _s.Overlay.ClickThrough = v);

        var excludeFromCapture = Theme.Chk(
            Loc.T("从截图 / 录制中排除叠加层",
                "Exclude overlay from screenshots / recording"),
            _s.Overlay.ExcludeFromCapture, v => _s.Overlay.ExcludeFromCapture = v);
        var excludeHint = Theme.L(Loc.T(
            "开启：叠加层不会出现在截图 / 录制中，避免把译文再次识别；NVIDIA 即时重放会被强制关闭。\n" +
            "关闭：不开启该保护，截图前会先隐藏叠加层；可以同时启用 NVIDIA 即时重放。",
            "On: the overlay never appears in screenshots / recordings, so its own translation is not recognized again; NVIDIA Instant Replay is force-stopped.\n" +
            "Off: the protection is disabled and the overlay is hidden before each capture; NVIDIA Instant Replay can stay enabled."),
            12, Theme.Sub);

        return Theme.Card(Loc.T("文本叠加层", "Text overlay"),
            previewHost,
            new Border { Height = 10 },
            Theme.Field(Loc.T("显示位置", "Position"), placement, LabelW),
            placementHint,
            Theme.Field(Loc.T("背景色", "Background"), Theme.Row(10, bg,
                Theme.L(Loc.T("不透明度", "Opacity"), 12, Theme.Sub), bgOpacity), LabelW),
            Theme.Field(Loc.T("文字色", "Text color"), Theme.Row(10, textColor,
                Theme.L(Loc.T("字号", "Font size"), 12, Theme.Sub), fontSize), LabelW),
            Theme.Field(Loc.T("边框", "Border"), Theme.Row(10, borderColor,
                Theme.L(Loc.T("粗细", "Width"), 12, Theme.Sub), borderW), LabelW),
            Theme.Field(Loc.T("字体", "Font"), font, LabelW),
            Theme.Field(Loc.T("内边距/圆角", "Padding / radius"), Theme.Row(10, padding,
                Theme.L(Loc.T("圆角", "Radius"), 12, Theme.Sub), radius), LabelW),
            Theme.Field(Loc.T("对齐", "Alignment"), Theme.Row(10, align,
                Theme.L(Loc.T("垂直", "Vertical"), 12, Theme.Sub), valign), LabelW),
            Theme.Field(Loc.T("超出选区", "Overflow"), Theme.Row(10, overflow,
                Theme.L(Loc.T("缩字下限", "Min font"), 12, Theme.Sub), minFont), LabelW),
            Theme.Row(18, showStatus, shadow),
            Theme.Row(18, autoFont, clickThrough),
            new Border { Height = 8 },
            excludeFromCapture,
            excludeHint);
    }

    private StackPanel ColorField(string initial, Action<string> onChange)
    {
        var box = Theme.T(initial, 100);
        box.FontFamily = Theme.Mono;
        box.Margin = new Thickness(8, 0, 0, 0);

        var swatch = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(3),
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Background = Theme.BrushFromHex(initial),
            VerticalAlignment = VerticalAlignment.Center,
        };

        box.TextChanged += (_, _) =>
        {
            var norm = ColorUtil.NormalizeHex(box.Text, initial);
            swatch.Background = Theme.BrushFromHex(norm);
            onChange(norm);
            RefreshPreview();
        };

        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(swatch);
        sp.Children.Add(box);
        return sp;
    }

    private DropDown FontField()
    {
        var fonts = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI", "Consolas" };
        return new DropDown(fonts, _s.Overlay.FontFamily, v =>
        {
            _s.Overlay.FontFamily = v;
            RefreshPreview();
        }, 200);
    }

    private void RefreshPreview()
    {
        if (_preview == null) return;
        _s.Normalize();
        _preview.Width = 604;
        _preview.Height = 154;
        _preview.ApplyStyle(_s.Overlay, 604, 1.0);
        _preview.SetText(Loc.T("示例：收到，前往 B 点支援，注意埋伏。", "Example: Copy that, moving to point B, watch for ambush."),
            "86 ms · " + TranslationProviders.EngineLabel(_s));
    }

    // ---------------- 热键 / 区域 ----------------

    private UIElement BuildHotkeyCard()
    {
        _hotkeyTranslateBtn = Theme.Btn(_s.Hotkeys.TranslateText, StartCaptureTranslate, false, 150);
        _hotkeyInputBtn = Theme.Btn(_s.Hotkeys.InputText, StartCaptureInput, false, 150);
        _hotkeyRegionBtn = Theme.Btn(_s.Hotkeys.RegionText, StartCaptureRegion, false, 150);
        _hotkeyEngineBtn = Theme.Btn(_s.Hotkeys.EngineText, StartCaptureEngine, false, 150);

        var hint = Theme.L(Loc.T(
            "点击后按下目标按键组合（可含 Ctrl / Alt / Shift 修饰键）；也支持鼠标滚轮按下、鼠标侧键1、鼠标侧键2；按 Esc 取消录制。",
            "Click, then press the desired key combination (Ctrl / Alt / Shift allowed); mouse middle, side 1 and side 2 are supported; Esc cancels."),
            12, Theme.Sub);

        var clearRegion = Theme.Btn(Loc.T("清除", "Clear"), ClearRegionHotkey, false, 64);
        var clearEngine = Theme.Btn(Loc.T("清除", "Clear"), ClearEngineHotkey, false, 64);
        var engineHotkeyHint = Theme.L(Loc.T(
            "默认 F10；按下后在 DeepSeek AI → Google 免费翻译 → 微软免费翻译之间循环切换，气泡提示当前引擎并立即保存。",
            "F10 by default; cycles DeepSeek AI → Google Translate (free) → Microsoft Translator (free), shows a toast with the current engine and saves immediately."),
            12, Theme.Sub);
        var regionHotkeyHint = Theme.L(Loc.T(
            "默认不绑定；绑定后可在游戏内直接按该键重新框选识别区域，适合不方便切到托盘菜单的时候。",
            "Not bound by default; once bound, press it in-game to re-select the capture region without using the tray menu."),
            12, Theme.Sub);

        _regionLabel = new TextBlock
        {
            FontSize = 12,
            Foreground = Theme.Sub,
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var regionRow = new StackPanel { Orientation = Orientation.Horizontal };
        regionRow.Children.Add(Theme.Btn(Loc.T("重新选区", "Select region"), () => _ = PickRegion(), false, 110));
        var clear = Theme.Btn(Loc.T("清除", "Clear"), () =>
        {
            _s.Region.HasRegion = false;
            _s.Region.Left = _s.Region.Top = _s.Region.Right = _s.Region.Bottom = 0;
            RefreshRegionLabel();
        }, false, 80);
        clear.Margin = new Thickness(8, 0, 0, 0);
        regionRow.Children.Add(clear);
        regionRow.Children.Add(_regionLabel);

        var regionHint = Theme.L(Loc.T(
            "识别区域按目标游戏分别保存（在「翻译行为」中切换游戏），不同游戏互不影响。",
            "The capture region is stored per target game (switch it under Translation); different games never share one."),
            12, Theme.Sub);

        // 快捷键卡（预览图三行）：左名称、右实际绑定键帽按钮，点击改键；
        // 选区热键 / 识别区域等收进「更多」。
        UIElement KeyRow(string label, Button btn, Button? clear = null)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lb = Theme.L(label, 13, Theme.Text);
            Grid.SetColumn(lb, 0);
            btn.MinWidth = 72;
            var right = clear == null ? (UIElement)btn : Theme.Row(8, btn, clear);
            Grid.SetColumn(right, 1);
            g.Children.Add(lb);
            g.Children.Add(right);
            return g;
        }

        var more = new StackPanel { Orientation = Orientation.Vertical };
        more.Children.Add(KeyRow(Loc.T("重新选区", "Select region"), _hotkeyRegionBtn, clearRegion));
        more.Children.Add(regionHotkeyHint);
        more.Children.Add(new Border { Height = 6 });
        more.Children.Add(engineHotkeyHint);
        more.Children.Add(hint);
        more.Children.Add(new Border { Height = 10 });
        more.Children.Add(Theme.Field(Loc.T("识别区域", "Capture region"), regionRow, LabelW));
        more.Children.Add(regionHint);

        return Theme.Card(Loc.T("快捷键", "Hotkeys"),
            KeyRow(Loc.T("截屏翻译", "Screen translate"), _hotkeyTranslateBtn),
            KeyRow(Loc.T("输入翻译", "Input translate"), _hotkeyInputBtn),
            KeyRow(Loc.T("切换引擎", "Switch engine"), _hotkeyEngineBtn, clearEngine),
            new FoldPanel(Loc.T("更多热键与识别区域", "More hotkeys & capture region"), more));
    }

    private async Task PickRegion()
    {
        var picked = RegionSelectorWindow.Pick(_s.Region.HasRegion
            ? new RegionPx(_s.Region.Left, _s.Region.Top, _s.Region.Right, _s.Region.Bottom)
            : null);
        await Task.Yield();
        if (picked is { IsUsable: true })
        {
            _s.Region.HasRegion = true;
            _s.Region.Left = picked.Value.Left;
            _s.Region.Top = picked.Value.Top;
            _s.Region.Right = picked.Value.Right;
            _s.Region.Bottom = picked.Value.Bottom;
            RefreshRegionLabel();
        }
    }

    private void RefreshRegionLabel()
    {
        if (_regionLabel == null) return;
        var game = _s.Games.CurrentProfile.DisplayName;
        _regionLabel.Text = _s.Region.IsUsable
            ? Loc.F("「{0}」当前：{1} × {2} @ ({3},{4})", "\"{0}\" current: {1} × {2} @ ({3},{4})",
                game, _s.Region.Width, _s.Region.Height, _s.Region.Left, _s.Region.Top)
            : Loc.F("「{0}」未设置（按下翻译热键时先打开选区）",
                "\"{0}\" not set (the picker opens on the translate hotkey)", game);
    }

    private void StartCaptureTranslate()
    {
        _capturingHotkey = 1;
        if (_hotkeyTranslateBtn != null) _hotkeyTranslateBtn.Content = Loc.T("按下按键…", "Press a key…");
        Focus();
    }

    private void StartCaptureInput()
    {
        _capturingHotkey = 2;
        if (_hotkeyInputBtn != null) _hotkeyInputBtn.Content = Loc.T("按下按键…", "Press a key…");
        Focus();
    }

    private void StartCaptureRegion()
    {
        _capturingHotkey = 3;
        if (_hotkeyRegionBtn != null) _hotkeyRegionBtn.Content = Loc.T("按下按键…", "Press a key…");
        Focus();
    }

    private void StartCaptureEngine()
    {
        _capturingHotkey = 4;
        if (_hotkeyEngineBtn != null) _hotkeyEngineBtn.Content = Loc.T("按下按键…", "Press a key…");
        Focus();
    }

    /// <summary>把「切换引擎」热键清除为未绑定。</summary>
    private void ClearEngineHotkey()
    {
        _s.Hotkeys.EngineVk = 0;
        _s.Hotkeys.EngineMods = 0;
        if (_hotkeyEngineBtn != null) _hotkeyEngineBtn.Content = _s.Hotkeys.EngineText;
        if (_capturingHotkey == 4) _capturingHotkey = 0;
    }

    /// <summary>把「重新选区」热键清除为未绑定。</summary>
    private void ClearRegionHotkey()
    {
        _s.Hotkeys.RegionVk = 0;
        _s.Hotkeys.RegionMods = 0;
        if (_hotkeyRegionBtn != null) _hotkeyRegionBtn.Content = _s.Hotkeys.RegionText;
        if (_capturingHotkey == 3) _capturingHotkey = 0;
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        if (_capturingHotkey == 0) return;

        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            CancelCapture();
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return; // 只按修饰键，等待主键

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;

        CommitCapture(vk, CurrentMods());
    }

    /// <summary>录制期间接受鼠标中键、侧键1、侧键2（键盘热键无法覆盖的按键）。</summary>
    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_capturingHotkey == 0) return;

        uint vk = e.ChangedButton switch
        {
            MouseButton.Middle => Win32.VK_MBUTTON,
            MouseButton.XButton1 => Win32.VK_XBUTTON1,
            MouseButton.XButton2 => Win32.VK_XBUTTON2,
            _ => 0u,
        };
        if (vk == 0) return;

        e.Handled = true;
        CommitCapture(vk, CurrentMods());
    }

    private static uint CurrentMods()
    {
        uint mods = 0;
        var m = Keyboard.Modifiers;
        if ((m & ModifierKeys.Control) != 0) mods |= Win32.MOD_CONTROL;
        if ((m & ModifierKeys.Alt) != 0) mods |= Win32.MOD_ALT;
        if ((m & ModifierKeys.Shift) != 0) mods |= Win32.MOD_SHIFT;
        if ((m & ModifierKeys.Windows) != 0) mods |= Win32.MOD_WIN;
        return mods;
    }

    private void CommitCapture(uint vk, uint mods)
    {
        if (_capturingHotkey == 1)
        {
            _s.Hotkeys.TranslateVk = vk;
            _s.Hotkeys.TranslateMods = mods;
            if (_hotkeyTranslateBtn != null) _hotkeyTranslateBtn.Content = KeyName.Format(mods, vk);
        }
        else if (_capturingHotkey == 2)
        {
            _s.Hotkeys.InputVk = vk;
            _s.Hotkeys.InputMods = mods;
            if (_hotkeyInputBtn != null) _hotkeyInputBtn.Content = KeyName.Format(mods, vk);
        }
        else if (_capturingHotkey == 3)
        {
            _s.Hotkeys.RegionVk = vk;
            _s.Hotkeys.RegionMods = mods;
            if (_hotkeyRegionBtn != null) _hotkeyRegionBtn.Content = KeyName.Format(mods, vk);
        }
        else if (_capturingHotkey == 4)
        {
            _s.Hotkeys.EngineVk = vk;
            _s.Hotkeys.EngineMods = mods;
            if (_hotkeyEngineBtn != null) _hotkeyEngineBtn.Content = KeyName.Format(mods, vk);
        }

        _capturingHotkey = 0;
    }

    private void CancelCapture()
    {
        _capturingHotkey = 0;
        if (_hotkeyTranslateBtn != null) _hotkeyTranslateBtn.Content = _s.Hotkeys.TranslateText;
        if (_hotkeyInputBtn != null) _hotkeyInputBtn.Content = _s.Hotkeys.InputText;
        if (_hotkeyRegionBtn != null) _hotkeyRegionBtn.Content = _s.Hotkeys.RegionText;
        if (_hotkeyEngineBtn != null) _hotkeyEngineBtn.Content = _s.Hotkeys.EngineText;
    }

    private UIElement BuildAboutCard()
    {
        var openBtn = Theme.Btn(Loc.T("打开配置目录", "Open config folder"), () =>
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DataDir);
                Process.Start(new ProcessStartInfo("explorer.exe", SettingsStore.DataDir) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.T("打开失败", "Failed to open"));
            }
        }, false, 140);

        var links = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Theme.Link(Loc.T("项目主页 ↗", "Repository ↗"), AppLinks.Repository),
                new Border { Width = 14 },
                Theme.Link(Loc.T("下载新版本 ↗", "Releases ↗"), AppLinks.Releases),
                new Border { Width = 14 },
                Theme.Link(Loc.T("问题反馈 ↗", "Issues ↗"), AppLinks.Issues),
            },
        };

        var community = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
            Children =
            {
                Theme.LinkAction(
                    Loc.T("QQ 群 " + AppLinks.QQGroup + "（点击复制群号）",
                        "QQ group " + AppLinks.QQGroup + " (click to copy)"),
                    CopyQQGroup, tooltip: AppLinks.QQGroup),
                new Border { Width = 14 },
                Theme.Link(Loc.T("Bilibili 空间 ↗", "Bilibili ↗"), AppLinks.Bilibili),
            },
        };

        var checkUpdates = Theme.Chk(
            Loc.T("打开启动页时自动检查更新（默认关闭）",
                "Check for updates automatically when the startup page opens (off by default)"),
            _s.Behavior.CheckUpdates, v => _s.Behavior.CheckUpdates = v, wrap: true);
        var checkUpdatesHint = Theme.L(Loc.T(
            "开启后启动页会在后台检查新版本，结果只显示在启动页、不弹窗；也可以用启动页「检查更新」或托盘菜单手动检查。",
            "When enabled, the startup page checks for a new version in the background; the result is shown on the startup page only (never a popup). You can also check manually from the startup page or the tray menu."),
            12, Theme.Sub);

        return Theme.Card(Loc.T("关于", "About"),
            Theme.L(Loc.F("GameTrans 游译 v{0} · 面向 PC 游戏的实时聊天翻译",
                "GameTrans v{0} · Real-time chat translator for PC games", AppInfo.Version), 12, Theme.Sub),
            Theme.L(Loc.T(
                "按快捷键识别游戏内的聊天或字幕区域，由 DeepSeek 翻译并以可配置样式的文本层显示在原位；F9 可翻译输入的文本，复制到剪贴板或直接键入游戏聊天框。识别区域与术语表按目标游戏分别保存。",
                "Recognizes the in-game chat or subtitle area with a hotkey, translates it with DeepSeek and shows the result in place as a configurable text overlay; F9 translates text you type and copies it to the clipboard or types it into the game chat. Capture regions and glossaries are stored per target game."),
                12, Theme.Sub),
            Theme.L(Loc.T("界面支持简体中文 / English 切换。",
                "The UI can switch between 简体中文 / English."),
                12, Theme.Sub),
            new Border { Height = 8 },
            checkUpdates,
            checkUpdatesHint,
            new Border { Height = 10 },
            links,
            community,
            new Border { Height = 10 },
            openBtn);
    }

    private static void CopyQQGroup()
    {
        bool ok = AppLinks.CopyQQGroup();
        ToastWindow.ShowToast(ok
                ? Loc.T("QQ 群号已复制：" + AppLinks.QQGroup, "QQ group number copied: " + AppLinks.QQGroup)
                : Loc.T("剪贴板被占用，未能复制群号", "Clipboard busy; group number was not copied"),
            !ok);
    }

    // ---------------- 保存 ----------------

    private void Save()
    {
        _s.Normalize();
        if (string.IsNullOrWhiteSpace(_s.Prompt.TargetLanguage)) _s.Prompt.TargetLanguage = Languages.Chinese;
        SettingsStore.SaveApiKey(_s, _keyPassword);
        foreach (var profile in _s.Api.CustomApis)
            SettingsStore.SaveCustomApiKey(profile,
                _customKeys.TryGetValue(profile.Id, out var plain) ? plain : "");
        SettingsStore.Save(_s);
        _saved = true;
        Loc.SetLanguage(_s.Ui.Language);
        _onSave(_s);
        Close();

        // 模拟输入依赖 SendInput：游戏 / 加速器以管理员运行时，普通权限进程会被 UIPI 拦截。
        // 设置已经保存，这里提示用户可选择「以管理员身份重启」。
        if (!_s.Behavior.SimulateInput || AdminHelper.IsElevated) return;

        if (AdminPromptWindow.ConfirmRestart())
        {
            if (_onRestartElevated != null) _onRestartElevated();
            else
                ToastWindow.ShowToast(Loc.T("请手动以管理员身份运行 GameTrans 以启用模拟输入",
                    "Start GameTrans as administrator to enable simulated input"), true);
        }
        else
        {
            ToastWindow.ShowToast(Loc.T("模拟输入在普通权限下可能被游戏拦截；可稍后以管理员身份重启",
                "Simulated input may be blocked while running unelevated; restart as administrator later"), true);
        }
    }
}
