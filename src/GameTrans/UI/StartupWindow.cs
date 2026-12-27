using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameTrans.Core;

namespace GameTrans.UI;

/// <summary>
/// 主页面（简洁版）：引擎胶囊 + 截屏/输入两个大方块。
/// GAMETRANS_MERGED 编译时为合并版（接口配置与常用设置同页）；
/// 否则为分开版（简洁主页 + 独立设置页）。
/// </summary>
public sealed class StartupWindow : Window
{
    private readonly Action _onPickRegion;
    private readonly Action _onOpenGlossary;
    private readonly Action _onOpenSettings;
    private readonly Action<string> _onSwitchGame;
    private readonly Action<string>? _onSwitchInputStyle;
    private readonly Action _onCheckUpdates;
    private readonly Action<bool> _onShowOnStartupChanged;
    private readonly Action<string>? _onSwitchProvider;
    private readonly Action? _onTranslate;
    private readonly Action? _onInput;
    private readonly Action? _onToggleTheme;
    private readonly Action<string, string>? _onSaveMergedApi;
    private readonly Action? _onToggleLanguage;

    private readonly TextBlock _statusLine;
    private readonly TextBlock _networkValue;
    private readonly TextBlock _updateValue;
    private readonly TextBlock _updateHint;
    private readonly StackPanel _updateLinks;
    private readonly DropDown _gameDrop;
    private readonly DropDown _inputStyleDrop;
    private readonly TextBlock _inputStyleHint;
    private readonly CheckBox _showOnStartup;
    private readonly Border _adminWarning;
    private readonly Dictionary<string, Button> _pills = new();
    private readonly Button _themeBtn;
#if GAMETRANS_MERGED
    private readonly PasswordBox _mergedKeyBox;
    private readonly DropDown _mergedCustomDrop;
    private readonly TextBlock _mergedKeyHint;
    private string[] _customLabels = Array.Empty<string>();
#endif
    private NetworkProbe? _network;
    private AppSettings _s;
    private string[] _gameLabels = Array.Empty<string>();

    public StartupWindow(AppSettings s, Action<string> onSwitchGame, Action onCheckUpdates,
        Action onPickRegion, Action onOpenGlossary, Action onOpenSettings,
        Action<bool> onShowOnStartupChanged, Action<string>? onSwitchInputStyle = null,
        Action<string>? onSwitchProvider = null, Action? onTranslate = null, Action? onInput = null,
        Action? onToggleTheme = null, Action<string, string>? onSaveMergedApi = null,
        Action? onToggleLanguage = null)
    {
        _s = s;
        _onSwitchGame = onSwitchGame;
        _onSwitchInputStyle = onSwitchInputStyle;
        _onCheckUpdates = onCheckUpdates;
        _onPickRegion = onPickRegion;
        _onOpenGlossary = onOpenGlossary;
        _onOpenSettings = onOpenSettings;
        _onShowOnStartupChanged = onShowOnStartupChanged;
        _onSwitchProvider = onSwitchProvider;
        _onTranslate = onTranslate;
        _onInput = onInput;
        _onToggleTheme = onToggleTheme;
        _onSaveMergedApi = onSaveMergedApi;
        _onToggleLanguage = onToggleLanguage;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Width = 620;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Title = "GameTrans";
        FontFamily = Theme.Font;
        Foreground = Theme.Text;

        _gameLabels = s.Games.List.Select(g => g.DisplayName).ToArray();
        _gameDrop = new DropDown(_gameLabels, s.Games.CurrentProfile.DisplayName, v =>
        {
            int i = Array.IndexOf(_gameLabels, v);
            if (i >= 0 && i < _s.Games.List.Count) _onSwitchGame(_s.Games.List[i].Name);
        }, 180);
        var styleLabels = InputStylePresets.All.Select(p => p.DisplayName).ToArray();
        _inputStyleDrop = new DropDown(styleLabels, InputStylePresets.Resolve(s.Prompt.InputStyle).DisplayName, v =>
        {
            int i = Array.IndexOf(styleLabels, v);
            if (i >= 0 && i < InputStylePresets.All.Length) _onSwitchInputStyle?.Invoke(InputStylePresets.All[i].Code);
        }, 170);
        _inputStyleHint = Theme.L("", 11, Theme.Sub);
        RefreshInputStyleHint();

        _statusLine = Theme.L("", 12.5, Theme.Sub);
        _statusLine.HorizontalAlignment = HorizontalAlignment.Center;
        _networkValue = Theme.L("", 11, Theme.Sub);
        _updateValue = Theme.L("", 11, Theme.Sub);
        _updateHint = Theme.L("", 11, Theme.Sub) ;
        _updateHint.Visibility = Visibility.Collapsed;
        _updateLinks = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        _adminWarning = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(34, 0xFF, 0x6B, 0x6B)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed,
            Child = Theme.L("⚠ " + AdminHelper.SimulateInputShortWarning, 12,
                new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x8A)), true),
        };

        // 顶部：标题 + 运行中 + 白天/黑夜 + 关闭
        var header = new Grid { Margin = new Thickness(20, 16, 14, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(Theme.L("GameTrans", 22, Theme.Text, true));
        var running = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(36, 0x2E, 0xCC, 0x71)),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = Theme.L("● " + Loc.T("运行中", "Running"), 12,
                new SolidColorBrush(Color.FromRgb(0x2E, 0xB8, 0x62)), true),
        };
        titleRow.Children.Add(running);
        Grid.SetColumn(titleRow, 0); header.Children.Add(titleRow);
        var headerBtns = new StackPanel { Orientation = Orientation.Horizontal };
        _themeBtn = new Button
        {
            Content = Theme.IsLight ? "☀" : "☾", Style = Theme.GhostButtonStyle,
            Width = 38, Height = 32, FontSize = 17, Padding = new Thickness(0), Cursor = Cursors.Hand,
            ToolTip = Loc.T("切换白天 / 黑夜模式", "Toggle day / night mode"),
        };
        _themeBtn.Click += (_, _) => _onToggleTheme?.Invoke();
        var close = new Button
        {
            Content = "✕", Style = Theme.GhostButtonStyle, Width = 34, Height = 32,
            FontSize = 14, Padding = new Thickness(0), Cursor = Cursors.Hand,
        };
        close.Click += (_, _) => Hide();
        headerBtns.Children.Add(_themeBtn);
        headerBtns.Children.Add(close);
        Grid.SetColumn(headerBtns, 1); header.Children.Add(headerBtns);
        header.MouseLeftButtonDown += (_, e) =>
        { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

        var body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(20, 14, 20, 18) };
        body.Children.Add(_adminWarning);
        body.Children.Add(BuildPills());
        body.Children.Add(new Border { Height = 14 });
        body.Children.Add(BuildBigButtons());
#if GAMETRANS_MERGED
        body.Children.Add(new Border { Height = 14 });
        _mergedKeyBox = new PasswordBox
        {
            FontFamily = Theme.Font, FontSize = 13, Background = Theme.InputBg,
            Foreground = Theme.Text, CaretBrush = Theme.Text, BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1), Padding = new Thickness(8, 6, 8, 6),
        };
        _mergedKeyHint = Theme.L("", 11, Theme.Sub);
        _customLabels = CustomLabels(s);
        _mergedCustomDrop = new DropDown(_customLabels, CurrentCustomLabel(s), _ => { }, 230);
        body.Children.Add(BuildMergedApiCard());
        body.Children.Add(new Border { Height = 12 });
        body.Children.Add(BuildTiles());
        body.Children.Add(new Border { Height = 12 });
        var save = Theme.Btn(Loc.T("保存设置", "Save settings"), SaveMerged, true);
        save.HorizontalAlignment = HorizontalAlignment.Stretch;
        save.Height = 42; save.FontSize = 15;
        body.Children.Add(save);
        body.Children.Add(new Border { Height = 10 });
        body.Children.Add(SmallLinksRow());
#else
        body.Children.Add(new Border { Height = 14 });
        body.Children.Add(_statusLine);
        body.Children.Add(new Border { Height = 14 });
        var settingsBtn = Theme.Btn("⚙ " + Loc.T("设置", "Settings"), _onOpenSettings, false);
        settingsBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        settingsBtn.Height = 42; settingsBtn.FontSize = 15;
        body.Children.Add(settingsBtn);
        body.Children.Add(new Border { Height = 10 });
        body.Children.Add(SmallLinksRow());
#endif
        _showOnStartup = new CheckBox
        {
            Content = Loc.T("启动时显示本页", "Show on startup"),
            IsChecked = s.Behavior.ShowStartupWindow, FontFamily = Theme.Font,
            FontSize = 11.5, Foreground = Theme.Sub, Margin = new Thickness(0, 10, 0, 0),
        };
        _showOnStartup.Checked += (_, _) => _onShowOnStartupChanged(true);
        _showOnStartup.Unchecked += (_, _) => _onShowOnStartupChanged(false);
        body.Children.Add(_showOnStartup);
        var foot = Theme.Row(14, _networkValue, _updateValue,
            Theme.LinkAction(Loc.T("检查更新", "Check updates"), _onCheckUpdates, 11));
        foot.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(foot);
        body.Children.Add(_updateHint);
        body.Children.Add(_updateLinks);
        body.Children.Add(BuildCommunityRow());

        Content = new Border
        {
            Background = Theme.WindowBg, BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
            Child = new StackPanel { Children = { header, body } },
        };
        SetUpdate(new UpdateProbe { Status = UpdateStatus.Unknown });
        Refresh(s);
        Loaded += (_, _) => Log.Info($"启动页已显示 {ActualWidth:F0}x{ActualHeight:F0} visible={IsVisible}");
    }

    private StackPanel BuildPills()
    {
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
            var b = new Button
            {
                Content = label, Cursor = Cursors.Hand, FontFamily = Theme.Font,
                FontSize = 13, Padding = new Thickness(16, 7, 16, 7),
                Margin = new Thickness(row.Children.Count == 0 ? 0 : 8, 0, 0, 0),
            };
            var captured = code;
            b.Click += (_, _) => _onSwitchProvider?.Invoke(captured);
            _pills[code] = b;
            row.Children.Add(b);
        }
        return row;
    }

    private void RefreshPills()
    {
        foreach (var (code, b) in _pills)
            b.Style = code == TranslationProviders.Normalize(_s.Api.Provider)
                ? Theme.PrimaryButtonStyle : Theme.SecondaryButtonStyle;
    }

    private Grid BuildBigButtons()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = BigButton("▦", Loc.T("截屏翻译", "Screen translate"), _s.Hotkeys.TranslateText,
            () => { Hide(); _onTranslate?.Invoke(); });
        var right = BigButton("⌨", Loc.T("输入翻译", "Input translate"), _s.Hotkeys.InputText,
            () => { Hide(); _onInput?.Invoke(); });
        Grid.SetColumn(left, 0); Grid.SetColumn(right, 2);
        g.Children.Add(left); g.Children.Add(right);
        return g;
    }

    private Button BigButton(string icon, string text, string hotkey, Action click)
    {
        var inner = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
        var iconTb = Theme.L(icon, 26, Theme.Accent, true);
        iconTb.HorizontalAlignment = HorizontalAlignment.Center;
        var textTb = Theme.L(text, 17, Theme.Text, true);
        textTb.HorizontalAlignment = HorizontalAlignment.Center;
        textTb.Margin = new Thickness(0, 6, 0, 0);
        var keyTb = Theme.L(hotkey, 12, Theme.Accent, true);
        keyTb.HorizontalAlignment = HorizontalAlignment.Center;
        keyTb.Margin = new Thickness(0, 6, 0, 0);
        inner.Children.Add(iconTb); inner.Children.Add(textTb); inner.Children.Add(keyTb);
        var b = new Button
        {
            Content = inner, Style = Theme.SecondaryButtonStyle, Height = 108,
            Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        b.Click += (_, _) => click();
        return b;
    }

    private StackPanel SmallLinksRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Theme.L(Loc.T("目标游戏", "Game"), 12, Theme.Sub));
        _gameDrop.Margin = new Thickness(6, 0, 0, 0);
        row.Children.Add(_gameDrop);
        row.Children.Add(new Border { Width = 12 });
        row.Children.Add(Theme.L(Loc.T("语言预设", "Style"), 12, Theme.Sub));
        _inputStyleDrop.Margin = new Thickness(6, 0, 0, 0);
        row.Children.Add(_inputStyleDrop);
        row.Children.Add(new Border { Width = 12 });
        row.Children.Add(Theme.LinkAction(Loc.T("术语表", "Glossary"), _onOpenGlossary, 12));
        row.Children.Add(new Border { Width = 12 });
        row.Children.Add(Theme.LinkAction(Loc.T("识别区域", "Region"), _onPickRegion, 12));
#if GAMETRANS_MERGED
        row.Children.Add(new Border { Width = 12 });
        row.Children.Add(Theme.LinkAction(Loc.T("更多设置", "More settings"), _onOpenSettings, 12));
#endif
        var wrap = new StackPanel { Orientation = Orientation.Vertical };
        wrap.Children.Add(row);
        _inputStyleHint.Margin = new Thickness(0, 4, 0, 0);
        wrap.Children.Add(_inputStyleHint);
        return wrap;
    }

#if GAMETRANS_MERGED
    private static string[] CustomLabels(AppSettings s) =>
        s.Api.CustomApis.Count == 0
            ? new[] { Loc.T("（还没有自定义接口，去更多设置添加）", "(No custom API yet)") }
            : s.Api.CustomApis.Select((p, i) =>
                $"{i + 1}. {p.DisplayName}" + (p.IsLocal
                    ? Loc.T("（本地免 Key）", " (local)")
                    : string.IsNullOrEmpty(p.ApiKeyProtected)
                        ? Loc.T("（未填 Key）", " (no key)")
                        : Loc.T("（已保存 Key）", " (key saved)"))).ToArray();

    private static string CurrentCustomLabel(AppSettings s)
    {
        var labels = CustomLabels(s);
        int i = s.Api.CustomApis.FindIndex(p => p.Id == s.Api.CustomApiId);
        return labels[Math.Clamp(i, 0, labels.Length - 1)];
    }

    private Border BuildMergedApiCard()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { Orientation = Orientation.Vertical };
        left.Children.Add(Theme.L("DeepSeek AI", 13, Theme.Text, true));
        left.Children.Add(new Border { Height = 8 });
        left.Children.Add(_mergedKeyBox);
        _mergedKeyHint.Margin = new Thickness(0, 5, 0, 0);
        left.Children.Add(_mergedKeyHint);
        var right = new StackPanel { Orientation = Orientation.Vertical };
        right.Children.Add(Theme.L(Loc.T("自定义 AI", "Custom AI"), 13, Theme.Text, true));
        right.Children.Add(new Border { Height = 8 });
        right.Children.Add(_mergedCustomDrop);
        right.Children.Add(new Border { Height = 8 });
        right.Children.Add(Theme.Btn(Loc.T("保存接口列表", "Save API list"), SaveMerged, true, 150));
        Grid.SetColumn(left, 0); Grid.SetColumn(right, 2);
        g.Children.Add(left); g.Children.Add(right);
        return Theme.Card(Loc.T("接口配置", "API settings"), g);
    }

    private Grid BuildTiles()
    {
        var g = new Grid();
        for (int i = 0; i < 4; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (i < 3) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        }
        var tiles = new[]
        {
            Tile(Loc.T("语言", "Language"), Loc.NativeName(_s.Ui.Language), () => _onToggleLanguage?.Invoke()),
            Tile(Loc.T("外观", "Appearance"), Theme.IsLight ? Loc.T("白天", "Light") : Loc.T("黑夜", "Dark"),
                () => _onToggleTheme?.Invoke()),
            Tile(Loc.T("快捷键", "Hotkeys"),
                $"{_s.Hotkeys.TranslateText} {_s.Hotkeys.InputText} {_s.Hotkeys.EngineText}", _onOpenSettings),
            Tile(Loc.T("识别区域", "Region"),
                _s.Region.IsUsable ? Loc.T("已设置 ✓", "Set ✓") : Loc.T("未设置", "Not set"), _onPickRegion),
        };
        for (int i = 0; i < tiles.Length; i++)
        {
            Grid.SetColumn(tiles[i], i * 2);
            g.Children.Add(tiles[i]);
        }
        return g;
    }

    private Button Tile(string label, string value, Action click)
    {
        var inner = new StackPanel { Orientation = Orientation.Vertical };
        inner.Children.Add(Theme.L(label, 11.5, Theme.Sub));
        var v = Theme.L(value, 13, Theme.Text, true);
        v.Margin = new Thickness(0, 4, 0, 0);
        inner.Children.Add(v);
        var b = new Button
        {
            Content = inner, Style = Theme.SecondaryButtonStyle, Cursor = Cursors.Hand,
            Padding = new Thickness(12, 10, 12, 10), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        b.Click += (_, _) => click();
        return b;
    }

    private void SaveMerged()
    {
        int i = Array.IndexOf(_customLabels, _mergedCustomDrop.Value);
        string customId = i >= 0 && i < _s.Api.CustomApis.Count ? _s.Api.CustomApis[i].Id : _s.Api.CustomApiId;
        _onSaveMergedApi?.Invoke(_mergedKeyBox.Password, customId);
        _mergedKeyBox.Clear();
    }
#endif

    private StackPanel BuildCommunityRow()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
        };
        row.Children.Add(Theme.L(Loc.T("社区：", "Community:"), 11.5, Theme.Sub));
        row.Children.Add(new Border { Width = 8 });
        row.Children.Add(Theme.Link("GitHub ↗", AppLinks.Repository, 11.5));
        row.Children.Add(new Border { Width = 14 });
        row.Children.Add(Theme.LinkAction(
            Loc.T("QQ 群 " + AppLinks.QQGroup + "（点击复制）", "QQ group " + AppLinks.QQGroup + " (click to copy)"),
            CopyQQGroup, 11.5, tooltip: AppLinks.QQGroup));
        row.Children.Add(new Border { Width = 14 });
        row.Children.Add(Theme.Link(Loc.T("Bilibili 空间 ↗", "Bilibili ↗"), AppLinks.Bilibili, 11.5));
        return row;
    }

    private static void CopyQQGroup()
    {
        bool ok = AppLinks.CopyQQGroup();
        ToastWindow.ShowToast(ok
                ? Loc.T("QQ 群号已复制：" + AppLinks.QQGroup, "QQ group number copied: " + AppLinks.QQGroup)
                : Loc.T("剪贴板被占用，未能复制群号", "Clipboard busy; group number was not copied"), !ok);
    }

    public void Refresh(AppSettings s)
    {
        _s = s;
        _themeBtn.Content = Theme.IsLight ? "☀" : "☾";
        RefreshPills();
        _gameLabels = s.Games.List.Select(g => g.DisplayName).ToArray();
        _gameDrop.SetItems(_gameLabels, s.Games.CurrentProfile.DisplayName);
        _inputStyleDrop.SetItems(InputStylePresets.All.Select(p => p.DisplayName).ToArray(),
            InputStylePresets.Resolve(s.Prompt.InputStyle).DisplayName);
        RefreshInputStyleHint();
#if GAMETRANS_MERGED
        _customLabels = CustomLabels(s);
        _mergedCustomDrop.SetItems(_customLabels, CurrentCustomLabel(s));
        _mergedKeyHint.Text = string.IsNullOrEmpty(s.Api.ApiKeyProtected)
            ? Loc.T("还没填 Key，粘贴后点保存设置", "No key yet; paste and save")
            : Loc.T("Key 已保存；留空不改，填新 Key 则替换", "Key saved; leave blank to keep");
#endif
        bool freeMode = TranslationProviders.IsFree(s.Api.Provider);
        bool customMode = TranslationProviders.IsCustom(s.Api.Provider);
        var custom = s.Api.CurrentCustomApi;
        bool hasKey = freeMode || (customMode
            ? custom is { IsConfigured: true } && (custom.IsLocal || !string.IsNullOrEmpty(custom.ApiKeyProtected))
            : !string.IsNullOrEmpty(s.Api.ApiKeyProtected));
        string apiPart = freeMode
            ? TranslationProviders.Display(s.Api.Provider) + Loc.T("免 Key", " · no key needed")
            : customMode
                ? (custom?.DisplayName ?? Loc.T("自定义接口", "Custom API")) +
                  (hasKey ? Loc.T("接口已保存", " saved") : Loc.T("接口未配置完整", " incomplete"))
                : hasKey ? Loc.T("DeepSeek Key 已保存", "DeepSeek key saved") : Loc.T("DeepSeek Key 未填", "DeepSeek key missing");
        string regionPart = s.Region.IsUsable ? Loc.T("识别区域已设置", "region set") : Loc.T("识别区域未设置", "region not set");
        _statusLine.Text = (hasKey && s.Region.IsUsable ? "✓ " : "⚠ ") + apiPart + " · " + regionPart;
        _adminWarning.Visibility = s.Behavior.SimulateInput && !AdminHelper.IsElevated
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateNetworkText();
    }

    private void RefreshInputStyleHint()
    {
        var preset = InputStylePresets.Resolve(_s.Prompt.InputStyle);
        var shortcut = Loc.T("语言预设仅用于输入翻译；F9 窗口内按 Num4 / Num6 切换。",
            "Input style applies to F9 only; press Num4 / Num6 in the F9 window to switch.");
        _inputStyleHint.Text = preset.Code == InputStylePresets.Aggressive
            ? Loc.T("（阴阳怪气预设，正常交流勿用）", "(Sarcastic preset — not for normal chat.) ") + shortcut
            : shortcut;
    }

    public void SetNetworkChecking()
    {
        if (_network is { Ok: true }) return;
        _networkValue.Text = Loc.T("网络检测中…", "Checking network…");
    }

    public void SetNetwork(NetworkProbe probe) { _network = probe; UpdateNetworkText(); }

    private void UpdateNetworkText()
    {
        if (_network == null) { _networkValue.Text = Loc.T("网络尚未检测", "Network not checked"); return; }
        _networkValue.Text = _network.Ok
            ? Loc.F("网络正常（{0} ms）", "Network OK ({0} ms)", _network.ElapsedMs)
            : Loc.T("网络异常：", "Network issue: ") + _network.Summary;
    }

    public void SetUpdateChecking()
    {
        _updateValue.Text = Loc.T("检查更新中…", "Checking updates…");
        _updateHint.Visibility = Visibility.Collapsed;
        _updateLinks.Children.Clear();
        _updateLinks.Visibility = Visibility.Collapsed;
    }

    public void SetUpdate(UpdateProbe probe)
    {
        _updateLinks.Children.Clear();
        _updateHint.Visibility = Visibility.Collapsed;
        _updateLinks.Visibility = Visibility.Collapsed;
        switch (probe.Status)
        {
            case UpdateStatus.NewVersion:
                _updateValue.Text = Loc.F("发现新版本 {0}", "Update available: {0}", probe.LatestVersion);
                _updateValue.Foreground = Theme.Accent;
                _updateHint.Text = string.IsNullOrWhiteSpace(probe.ReleaseTitle)
                    ? Loc.T("可前往 GitHub 查看更新说明，或加入 QQ 群获取", "Open GitHub for release notes, or join the QQ group")
                    : probe.ReleaseTitle;
                _updateHint.Visibility = Visibility.Visible;
                _updateLinks.Children.Add(Theme.Link(Loc.T("GitHub 下载 ↗", "GitHub release ↗"),
                    string.IsNullOrWhiteSpace(probe.ReleaseUrl) ? AppLinks.Releases : probe.ReleaseUrl, 11.5));
                _updateLinks.Children.Add(new Border { Width = 14 });
                _updateLinks.Children.Add(Theme.LinkAction(
                    Loc.T("QQ 群 " + AppLinks.QQGroup + "（点击复制群号）", "QQ group " + AppLinks.QQGroup + " (click to copy)"),
                    CopyQQGroup, 11.5, tooltip: AppLinks.QQGroup));
                _updateLinks.Visibility = Visibility.Visible;
                break;
            case UpdateStatus.UpToDate:
                _updateValue.Text = Loc.F("已是最新（{0}）", "Up to date ({0})", AppInfo.Version);
                _updateValue.Foreground = Theme.Sub;
                break;
            case UpdateStatus.Failed:
                _updateValue.Text = Loc.T("更新检查失败", "Update check failed");
                _updateValue.Foreground = Theme.Sub;
                _updateLinks.Children.Add(Theme.Link(Loc.T("GitHub Releases ↗", "GitHub Releases ↗"), AppLinks.Releases, 11.5));
                _updateLinks.Children.Add(new Border { Width = 14 });
                _updateLinks.Children.Add(Theme.LinkAction(
                    Loc.T("QQ 群 " + AppLinks.QQGroup + "（点击复制群号）", "QQ group " + AppLinks.QQGroup + " (click to copy)"),
                    CopyQQGroup, 11.5, tooltip: AppLinks.QQGroup));
                _updateLinks.Visibility = Visibility.Visible;
                break;
            case UpdateStatus.Checking:
                SetUpdateChecking();
                break;
            default:
                _updateValue.Text = _s.Behavior.CheckUpdates
                    ? Loc.T("尚未检查更新", "Updates not checked")
                    : Loc.T("自动检查更新已关闭", "Auto update check off");
                _updateValue.Foreground = Theme.Sub;
                break;
        }
    }

    internal string UpdateTextForTest => _updateValue.Text;
    internal int UpdateLinkCountForTest => _updateLinks.Children.Count;
    internal Visibility UpdateLinksVisibilityForTest => _updateLinks.Visibility;
    internal string InputStyleForTest => _s.Prompt.InputStyle;
    internal string InputStyleDropValueForTest => _inputStyleDrop.Value;
    internal string InputStyleHintForTest => _inputStyleHint.Text;

    internal void SelectInputStyleForTest(string code)
    {
        int index = InputStylePresets.IndexOf(code);
        var buttons = _inputStyleDrop.ItemButtonsForTest;
        if (index < 0 || index >= buttons.Count)
            throw new InvalidOperationException("找不到语言预设选项: " + code);
        buttons[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    public void ShowAgain() { Show(); Activate(); }
}
