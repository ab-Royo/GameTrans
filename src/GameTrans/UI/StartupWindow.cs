using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameTrans.Core;

namespace GameTrans.UI;

/// <summary>启动页：告诉用户当前状态（游戏/API/选区/热键/黑话表），并给出下一步入口。</summary>
public sealed class StartupWindow : Window
{
    private readonly Action _onPickRegion;
    private readonly Action _onOpenGlossary;
    private readonly Action _onOpenSettings;
    private readonly Action<string> _onSwitchGame;
    private readonly Action<string>? _onSwitchInputStyle;
    private readonly Action<string>? _onSwitchProvider;
    private readonly Action _onCheckUpdates;
    private readonly Action<bool> _onShowOnStartupChanged;

    private readonly TextBlock _apiValue;
    private readonly TextBlock _apiHint;
    private readonly TextBlock _networkValue;
    private readonly TextBlock _networkHint;
    private readonly TextBlock _regionValue;
    private readonly TextBlock _hotkeyValue;
    private readonly TextBlock _glossaryValue;
    private readonly TextBlock _gameHint;
    private readonly TextBlock _updateValue;
    private readonly TextBlock _updateHint;
    private readonly TextBlock _updateCheckLink;
    private readonly StackPanel _updateLinks;
    private readonly DropDown _gameDrop;
    private readonly DropDown _inputStyleDrop;
    private readonly DropDown _providerDrop;
    private readonly TextBlock _inputStyleHint;
    private readonly Button _glossaryButton;
    private readonly CheckBox _showOnStartup;
    private readonly Border _adminWarning;
    private NetworkProbe? _network;
    private AppSettings _s;
    private string[] _gameLabels = Array.Empty<string>();

    public StartupWindow(AppSettings s, Action<string> onSwitchGame, Action onCheckUpdates,
        Action onPickRegion, Action onOpenGlossary, Action onOpenSettings,
        Action<bool> onShowOnStartupChanged, Action<string>? onSwitchInputStyle = null,
        Action<string>? onSwitchProvider = null)
    {
        _s = s;
        _onSwitchGame = onSwitchGame;
        _onSwitchInputStyle = onSwitchInputStyle;
        _onSwitchProvider = onSwitchProvider;
        _onCheckUpdates = onCheckUpdates;
        _onPickRegion = onPickRegion;
        _onOpenGlossary = onOpenGlossary;
        _onOpenSettings = onOpenSettings;
        _onShowOnStartupChanged = onShowOnStartupChanged;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Width = 660;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Title = "GameTrans";
        FontFamily = Theme.Font;
        Foreground = Theme.Text;

        _gameLabels = s.Games.List.Select(g => g.DisplayName).ToArray();
        _gameDrop = new DropDown(_gameLabels, s.Games.CurrentProfile.DisplayName, v =>
        {
            int index = Array.IndexOf(_gameLabels, v);
            if (index < 0 || index >= _s.Games.List.Count) return;
            _onSwitchGame(_s.Games.List[index].Name);
        }, 220);
        _gameHint = Theme.L(Loc.T("识别区域与术语表随游戏切换", "Capture region and glossary follow the game"), 12, Theme.Sub);
        _gameHint.Margin = new Thickness(0, 2, 0, 0);

        var styleLabels = InputStylePresets.All.Select(p => p.DisplayName).ToArray();
        _inputStyleDrop = new DropDown(styleLabels, InputStylePresets.Resolve(s.Prompt.InputStyle).DisplayName, v =>
        {
            int index = Array.IndexOf(styleLabels, v);
            if (index < 0 || index >= InputStylePresets.All.Length) return;
            _onSwitchInputStyle?.Invoke(InputStylePresets.All[index].Code);
        }, 190);
        _inputStyleHint = Theme.L("", 12, Theme.Sub);
        _inputStyleHint.Margin = new Thickness(0, 2, 0, 0);
        RefreshInputStyleHint();

        var providerLabels = TranslationProviders.All
            .Select(code => TranslationProviders.Display(code)).ToArray();
        _providerDrop = new DropDown(providerLabels,
            TranslationProviders.Display(s.Api.Provider), v =>
            {
                int index = Array.IndexOf(providerLabels, v);
                if (index < 0 || index >= TranslationProviders.All.Length) return;
                _onSwitchProvider?.Invoke(TranslationProviders.All[index]);
            }, 220);

        _updateValue = Theme.L("", 13, Theme.Text, true);
        _updateHint = Theme.L("", 12, Theme.Sub);
        _updateHint.Margin = new Thickness(0, 2, 0, 0);
        _updateHint.Visibility = Visibility.Collapsed;
        _updateCheckLink = Theme.LinkAction(Loc.T("检查更新", "Check"), _onCheckUpdates);
        _updateLinks = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 3, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        SetUpdate(new UpdateProbe { Status = UpdateStatus.Unknown });

        _apiValue = Theme.L("", 13, Theme.Text, true);
        _apiHint = Theme.L("", 12, Theme.Sub);
        _networkValue = Theme.L("", 13, Theme.Text, true);
        _networkHint = Theme.L("", 12, Theme.Sub);
        _networkHint.Margin = new Thickness(0, 2, 0, 0);
        _networkHint.Visibility = Visibility.Collapsed;
        _regionValue = Theme.L("", 13, Theme.Text, true);
        _hotkeyValue = Theme.L("", 13, Theme.Text);
        _glossaryValue = Theme.L("", 13, Theme.Text, true);

        _adminWarning = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(34, 0xFF, 0x6B, 0x6B)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 12),
            Visibility = Visibility.Collapsed,
            Child = Theme.L("⚠ " + AdminHelper.SimulateInputShortWarning, 12.5,
                new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0xB4)), true),
        };

        var header = new Grid { Height = 64 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(22, 16, 0, 0) };
        titleStack.Children.Add(Theme.L($"GameTrans 游译 v{AppInfo.Version}", 22, Theme.Text, true));
        titleStack.Children.Add(Theme.L(AppInfo.Tagline, 12, Theme.Sub));
        Grid.SetColumn(titleStack, 0);
        header.Children.Add(titleStack);

        var close = new Button
        {
            Content = "✕",
            Style = Theme.GhostButtonStyle,
            Width = 34,
            Height = 28,
            Margin = new Thickness(0, 12, 12, 0),
            FontSize = 14,
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
        };
        close.Click += (_, _) => Hide();
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        var statusCard = Theme.Card(Loc.T("运行状态", "Status"),
            StatusRow(Loc.T("目标游戏", "Target game"), _gameDrop),
            _gameHint,
            new Border { Height = 8 },
            StatusRow(Loc.T("语言预设", "Input style"), _inputStyleDrop),
            _inputStyleHint,
            new Border { Height = 8 },
            StatusRow(Loc.T("翻译引擎", "Engine"), _providerDrop),
            new Border { Height = 8 },
            StatusRow(Loc.T("模型接口", "Model API"), _apiValue),
            _apiHint,
            new Border { Height = 8 },
            StatusRow(Loc.T("网络", "Network"), _networkValue),
            _networkHint,
            new Border { Height = 8 },
            StatusRow(Loc.T("识别区域", "Capture region"), _regionValue),
            new Border { Height = 8 },
            StatusRow(Loc.T("快捷键", "Hotkeys"), _hotkeyValue),
            new Border { Height = 8 },
            StatusRow(Loc.T("术语表", "Glossary"), _glossaryValue),
            new Border { Height = 8 },
            StatusRow(Loc.T("更新", "Updates"), Theme.Row(12, _updateValue, _updateCheckLink)),
            _updateHint,
            _updateLinks);

        var steps = Theme.Card(Loc.T("开始使用", "Getting started"),
            Theme.L(Loc.T("1. 在设置中选择翻译引擎并配置接口（Google / 微软免费翻译免 Key；DeepSeek / 自定义 AI 需填 API Key）",
                "1. Pick an engine and configure it in Settings (Google / Microsoft free modes need no key; DeepSeek / Custom AI need an API key)"), 12, Theme.Sub),
            Theme.L(Loc.T("2. 框选游戏内聊天或字幕区域，作为识别范围",
                "2. Select the in-game chat or subtitle area as the capture region"), 12, Theme.Sub),
            Theme.L(Loc.T("3. 游戏中按 F8 翻译画面；按 F9 翻译输入文本",
                "3. In game, press F8 to translate the screen; F9 to translate typed text"), 12, Theme.Sub));

        _glossaryButton = Theme.Btn(Loc.T("术语表", "Glossary"), _onOpenGlossary, false, 96);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 4, 0, 0),
            Children =
            {
                Theme.Btn(Loc.T("设置", "Settings"), _onOpenSettings, false, 88),
                _glossaryButton,
                Theme.Btn(Loc.T("设置识别区域", "Select region"), _onPickRegion, false, 132),
                Theme.Btn(Loc.T("开始使用", "Start"), Hide, true, 120),
            },
        };

        _showOnStartup = new CheckBox
        {
            Content = Loc.T("启动时显示本页", "Show this page on startup"),
            IsChecked = s.Behavior.ShowStartupWindow,
            FontFamily = Theme.Font,
            FontSize = 12,
            Foreground = Theme.Sub,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        _showOnStartup.Checked += (_, _) => _onShowOnStartupChanged(true);
        _showOnStartup.Unchecked += (_, _) => _onShowOnStartupChanged(false);

        var footer = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(_showOnStartup);
        var tip = Theme.L(Loc.T("关闭本页后程序驻留系统托盘；双击托盘图标可再次打开本页",
            "The app keeps running in the tray after closing; double-click the tray icon to reopen this page"), 12, Theme.Sub);
        tip.Margin = new Thickness(0, 4, 0, 0);
        footer.Children.Add(tip);

        var body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 0, 0) };
        body.Children.Add(_adminWarning);
        body.Children.Add(statusCard);
        body.Children.Add(new Border { Height = 12 });
        body.Children.Add(steps);
        body.Children.Add(buttons);
        body.Children.Add(BuildCommunityRow());
        body.Children.Add(footer);

        var root = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(252, 21, 22, 26)),
            BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3A3D47")!),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Children =
                {
                    header,
                    new Border
                    {
                        Height = 1,
                        Background = Theme.Line,
                        Margin = new Thickness(18, 0, 18, 0),
                    },
                    new Border { Padding = new Thickness(18, 14, 18, 16), Child = body },
                },
            },
        };

        Content = root;
        Refresh(s);
        Loaded += (_, _) => Log.Info(
            $"启动页已显示 {ActualWidth:F0}x{ActualHeight:F0} at ({Left:F0},{Top:F0}) visible={IsVisible}");
    }

    /// <summary>首页底部的项目 / 社区入口：GitHub、QQ 群（点击复制群号）、Bilibili。</summary>
    private StackPanel BuildCommunityRow()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 12, 0, 0),
        };
        var caption = Theme.L(Loc.T("社区：", "Community:"), 12, Theme.Sub);
        caption.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(caption);
        row.Children.Add(Theme.Link("GitHub ↗", AppLinks.Repository));
        row.Children.Add(new Border { Width = 16 });
        row.Children.Add(Theme.LinkAction(
            Loc.T("QQ 群 " + AppLinks.QQGroup + "（点击复制）", "QQ group " + AppLinks.QQGroup + " (click to copy)"),
            CopyQQGroup, tooltip: AppLinks.QQGroup));
        row.Children.Add(new Border { Width = 16 });
        row.Children.Add(Theme.Link(Loc.T("Bilibili 空间 ↗", "Bilibili ↗"), AppLinks.Bilibili));
        return row;
    }

    private static void CopyQQGroup()
    {
        bool ok = AppLinks.CopyQQGroup();
        ToastWindow.ShowToast(ok
                ? Loc.T("QQ 群号已复制：" + AppLinks.QQGroup, "QQ group number copied: " + AppLinks.QQGroup)
                : Loc.T("剪贴板被占用，未能复制群号", "Clipboard busy; group number was not copied"),
            !ok);
    }

    private static StackPanel StatusRow(string label, FrameworkElement value)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var lb = Theme.L(label, 12, Theme.Sub);
        lb.Width = Loc.IsEnglish ? 92 : 72;
        value.VerticalAlignment = VerticalAlignment.Center;
        sp.Children.Add(lb);
        sp.Children.Add(value);
        return sp;
    }

    public void Refresh(AppSettings s)
    {
        _s = s;

        _gameLabels = s.Games.List.Select(g => g.DisplayName).ToArray();
        _gameDrop.SetItems(_gameLabels, s.Games.CurrentProfile.DisplayName);
        _inputStyleDrop.SetItems(InputStylePresets.All.Select(p => p.DisplayName).ToArray(),
            InputStylePresets.Resolve(s.Prompt.InputStyle).DisplayName);
        _inputStyleDrop.IsEnabled = TranslationProviders.SupportsPromptFeatures(s.Api.Provider);
        RefreshInputStyleHint();
        _providerDrop.SetItems(
            TranslationProviders.All.Select(code => TranslationProviders.Display(code)).ToArray(),
            TranslationProviders.Display(s.Api.Provider));

        // 模型接口行跟随当前引擎：免费模式免 Key，自定义显示当前接口，DeepSeek 显示模型与站点。
        bool apiReady;
        string apiText;
        string apiHint;
        if (TranslationProviders.IsFree(s.Api.Provider))
        {
            apiReady = true;
            apiText = Loc.F("已就绪（{0}，免 Key）", "Ready ({0}, no key needed)",
                TranslationProviders.ShortDisplay(s.Api.Provider));
            apiHint = Loc.T("画面翻译先用 Windows OCR 认字再翻译；可在上方切换引擎",
                "Screen translation recognizes text with Windows OCR first; switch engines above");
        }
        else if (TranslationProviders.IsCustom(s.Api.Provider))
        {
            var profile = s.Api.CurrentCustomApi;
            apiReady = TranslationProviders.IsCustomApiReady(profile);
            apiText = profile == null
                ? Loc.T("未配置（还没有自定义接口）", "Not configured (no custom API yet)")
                : apiReady
                    ? Loc.F("已配置（{0} · {1}）", "Configured ({0} · {1})",
                        profile.DisplayName, profile.Model)
                    : Loc.F("未配置完整（{0}）", "Incomplete ({0})", profile.DisplayName);
            apiHint = apiReady
                ? Loc.F("目标语言 {0}；F9 输入翻译 {1} → {2}",
                    "Target language {0}; F9 input translation {1} → {2}",
                    Languages.Display(s.Prompt.TargetLanguage),
                    Languages.Display(s.Prompt.InputSourceLanguage),
                    Languages.Display(s.Prompt.InputTargetLanguage))
                : Loc.T("请在「设置 → 模型接口 → 自定义 AI 接口」中补全地址 / 模型 / API Key",
                    "Finish the URL (HTTPS required for remote) / model / API key under Settings → Model API → Custom AI APIs");
        }
        else
        {
            bool hasKey = !string.IsNullOrWhiteSpace(SettingsStore.ReadApiKey(s));
            bool secureUrl = CustomApiProfile.IsSecureUrl(s.Api.BaseUrl);
            var site = ApiSites.Resolve(s.Api.Site);
            apiReady = hasKey && secureUrl;
            apiText = hasKey
                ? secureUrl
                    ? Loc.F("已配置（{0} · {1}）", "Configured ({0} · {1})", s.Api.Model, site.Display)
                    : Loc.T("地址需 HTTPS", "URL needs HTTPS")
                : Loc.T("未配置", "Not configured");
            apiHint = apiReady
                ? Loc.F("目标语言 {0}；F9 输入翻译 {1} → {2}",
                    "Target language {0}; F9 input translation {1} → {2}",
                    Languages.Display(s.Prompt.TargetLanguage),
                    Languages.Display(s.Prompt.InputSourceLanguage),
                    Languages.Display(s.Prompt.InputTargetLanguage))
                : hasKey
                    ? Loc.T("DeepSeek 远程接口必须使用 https://（本地接口可用 http://localhost），请在设置中修改接口地址。",
                        "Remote DeepSeek APIs must use https:// (local APIs may use http://localhost). Fix the URL in Settings.")
                : Loc.T("尚未配置，请在「设置」中填写 DeepSeek API Key",
                    "Not configured yet. Add your DeepSeek API key in Settings.");
        }

        _apiValue.Text = apiText;
        _apiValue.Foreground = apiReady ? new SolidColorBrush(Color.FromRgb(0x8B, 0xE0, 0x9E))
            : new SolidColorBrush(Color.FromRgb(0xFF, 0xC1, 0x66));
        _apiHint.Text = apiHint;

        bool hasRegion = s.Region.IsUsable;
        _regionValue.Text = hasRegion
            ? Loc.F("已设置：{0} × {1} @ ({2},{3})", "Set: {0} × {1} @ ({2},{3})",
                s.Region.Width, s.Region.Height, s.Region.Left, s.Region.Top)
            : Loc.T("未设置", "Not set");
        _regionValue.Foreground = hasRegion ? new SolidColorBrush(Color.FromRgb(0x8B, 0xE0, 0x9E))
            : new SolidColorBrush(Color.FromRgb(0xFF, 0xC1, 0x66));

        _hotkeyValue.Text = Loc.F("{0} 画面翻译 / {1} 输入翻译",
            "{0} screen translation / {1} input translation",
            s.Hotkeys.TranslateText, s.Hotkeys.InputText) +
            (s.Hotkeys.RegionVk != 0
                ? Loc.F(" / {0} 重新选区", " / {0} select region", s.Hotkeys.RegionText)
                : "");

        int n = s.Glossary?.Count(g => !string.IsNullOrWhiteSpace(g.Term)) ?? 0;
        bool promptAvailable = TranslationProviders.SupportsPromptFeatures(s.Api.Provider);
        _glossaryButton.IsEnabled = promptAvailable;
        _glossaryButton.Content = promptAvailable
            ? Loc.T("术语表", "Glossary")
            : Loc.T("术语表（不可用）", "Glossary (unavailable)");
        if (!promptAvailable)
        {
            _glossaryValue.Text = Loc.T(
                "不可用（免费翻译不支持此功能，仅DeepSeek AI / 自定义AI 支持）",
                "Unavailable (free translation does not support this feature; DeepSeek AI / Custom AI only)");
            _glossaryValue.Foreground = Theme.Danger;
        }
        else
        {
            _glossaryValue.Text = n == 0
                ? Loc.T("未配置（可在「术语表」中添加）", "Not configured (add entries in Glossary)")
                : Loc.F("{0} 条", "{0} entries", n);
            _glossaryValue.Foreground = Theme.Text;
        }

        _adminWarning.Visibility = s.Behavior.SimulateInput && !AdminHelper.IsElevated
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateNetworkText();
    }

    /// <summary>启动页语言预设提示：说明切换按键；攻击性预设额外显示使用提醒。</summary>
    private void RefreshInputStyleHint()
    {
        if (TranslationProviders.IsFree(_s.Api.Provider))
        {
            _inputStyleHint.Text = Loc.T(
                "当前为免费翻译：语言风格不可用（仅 DeepSeek AI / 自定义 AI 支持）。",
                "Free translators do not support language styles (DeepSeek AI / Custom AI only).");
            _inputStyleHint.Foreground = Theme.Danger;
            return;
        }

        _inputStyleHint.Foreground = Theme.Sub;
        var preset = InputStylePresets.Resolve(_s.Prompt.InputStyle);
        var shortcut = Loc.T(
            "仅用于 F9 输入翻译；在 F9 窗口内按数字键盘的 Num4 和 Num6 两个按键切换。",
            "F9 input translation only; press Num4 or Num6 on the numeric keypad inside the F9 window to switch.");
        if (preset.Code == InputStylePresets.Aggressive)
        {
            _inputStyleHint.Text = Loc.T(
                "（会导致所有内容阴阳怪气，正常交流时勿使用）\n",
                "(Makes everything sound sarcastic — do not use for normal conversation.)\n") + shortcut;
        }
        else
        {
            _inputStyleHint.Text = shortcut;
        }
    }

    /// <summary>网络探测进行中（只在还没有成功结果时显示，避免每次打开启动页都闪一下）。</summary>
    public void SetNetworkChecking()
    {
        if (_network is { Ok: true }) return;
        _networkValue.Text = Loc.T("检测中…", "Checking…");
        _networkValue.Foreground = Theme.Sub;
        _networkHint.Visibility = Visibility.Collapsed;
    }

    /// <summary>更新网络状态；由 TrayApp 在后台探测完成后调用。</summary>
    public void SetNetwork(NetworkProbe probe)
    {
        _network = probe;
        UpdateNetworkText();
    }

    private void UpdateNetworkText()
    {
        if (_network == null)
        {
            _networkValue.Text = Loc.T("尚未检测", "Not checked");
            _networkValue.Foreground = Theme.Sub;
            _networkHint.Visibility = Visibility.Collapsed;
            return;
        }

        if (_network.Ok)
        {
            _networkValue.Text = Loc.F("正常（{0} ms）", "OK ({0} ms)", _network.ElapsedMs);
            _networkValue.Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0xE0, 0x9E));
            _networkHint.Text = Loc.F("已连通 {0}:{1}", "Connected to {0}:{1}", _network.Host, _network.Port);
            _networkHint.Foreground = Theme.Sub;
            _networkHint.Visibility = Visibility.Visible;
            return;
        }

        _networkValue.Text = _network.Status switch
        {
            NetworkStatus.DnsFailed => Loc.T("DNS 解析失败", "DNS lookup failed"),
            NetworkStatus.Unreachable => Loc.T("目标不可达", "Endpoint unreachable"),
            NetworkStatus.Timeout => Loc.T("连接超时", "Connection timed out"),
            NetworkStatus.TlsFailed => Loc.T("TLS 连接失败", "TLS connection failed"),
            _ => Loc.T("未知错误", "Unknown error"),
        };
        _networkValue.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
        var hint = _network.FullText;
        _networkHint.Text = string.IsNullOrWhiteSpace(hint) ? _network.Summary : hint;
        _networkHint.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xC1, 0x66));
        _networkHint.Visibility = Visibility.Visible;
    }

    /// <summary>更新检查开始：只在启动页显示状态，不弹窗。</summary>
    public void SetUpdateChecking()
    {
        _updateValue.Text = Loc.T("检查中…", "Checking…");
        _updateValue.Foreground = Theme.Sub;
        _updateHint.Visibility = Visibility.Collapsed;
        _updateLinks.Children.Clear();
        _updateLinks.Visibility = Visibility.Collapsed;
    }

    /// <summary>更新检查完成：发现新版本时在启动页给出 GitHub 与 QQ 群两个更新入口。</summary>
    public void SetUpdate(UpdateProbe probe)
    {
        _updateLinks.Children.Clear();
        _updateHint.Visibility = Visibility.Collapsed;
        _updateLinks.Visibility = Visibility.Collapsed;

        switch (probe.Status)
        {
            case UpdateStatus.NewVersion:
                _updateValue.Text = Loc.F("发现新版本 {0}（当前 {1}）",
                    "Update available: {0} (current {1})", probe.LatestVersion, AppInfo.Version);
                _updateValue.Foreground = Theme.Accent;
                _updateHint.Text = string.IsNullOrWhiteSpace(probe.ReleaseTitle)
                    ? Loc.T("可前往 GitHub 查看更新说明，或加入 QQ 群获取",
                        "Open GitHub for release notes, or join the QQ group")
                    : probe.ReleaseTitle;
                _updateHint.Visibility = Visibility.Visible;
                _updateLinks.Children.Add(Theme.Link(Loc.T("GitHub 下载 ↗", "GitHub release ↗"),
                    string.IsNullOrWhiteSpace(probe.ReleaseUrl) ? AppLinks.Releases : probe.ReleaseUrl));
                _updateLinks.Children.Add(new Border { Width = 14 });
                _updateLinks.Children.Add(Theme.LinkAction(
                    Loc.T("QQ 群 " + AppLinks.QQGroup + "（点击复制群号）",
                        "QQ group " + AppLinks.QQGroup + " (click to copy)"),
                    CopyQQGroup, tooltip: AppLinks.QQGroup));
                _updateLinks.Visibility = Visibility.Visible;
                break;

            case UpdateStatus.UpToDate:
                _updateValue.Text = Loc.F("已是最新（{0}）", "Up to date ({0})", AppInfo.Version);
                _updateValue.Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0xE0, 0x9E));
                break;

            case UpdateStatus.Failed:
                _updateValue.Text = Loc.T("检查失败（可稍后重试）", "Check failed (try again later)");
                _updateValue.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xC1, 0x66));
                _updateHint.Text = Loc.T("网络受限时不影响翻译；可前往 GitHub 或 QQ 群确认最新版本",
                    "Network restrictions do not affect translation; open GitHub or the QQ group to check the latest version");
                _updateHint.Visibility = Visibility.Visible;
                _updateLinks.Children.Add(Theme.Link(Loc.T("GitHub Releases ↗", "GitHub Releases ↗"),
                    AppLinks.Releases));
                _updateLinks.Children.Add(new Border { Width = 14 });
                _updateLinks.Children.Add(Theme.LinkAction(
                    Loc.T("QQ 群 " + AppLinks.QQGroup + "（点击复制群号）",
                        "QQ group " + AppLinks.QQGroup + " (click to copy)"),
                    CopyQQGroup, tooltip: AppLinks.QQGroup));
                _updateLinks.Visibility = Visibility.Visible;
                break;

            case UpdateStatus.Checking:
                SetUpdateChecking();
                break;

            default:
                _updateValue.Text = _s.Behavior.CheckUpdates
                    ? Loc.T("尚未检查", "Not checked")
                    : Loc.T("自动检查已关闭", "Automatic check off");
                _updateValue.Foreground = Theme.Sub;
                break;
        }
    }

    /// <summary>自检用：当前更新状态文本。</summary>
    internal string UpdateTextForTest => _updateValue.Text;

    /// <summary>自检用：更新入口链接数量（GitHub + QQ 群）。</summary>
    internal int UpdateLinkCountForTest => _updateLinks.Children.Count;

    /// <summary>自检用：更新入口链接是否可见。</summary>
    internal Visibility UpdateLinksVisibilityForTest => _updateLinks.Visibility;

    /// <summary>自检用：当前语言预设代码。</summary>
    internal string InputStyleForTest => _s.Prompt.InputStyle;

    /// <summary>自检用：语言预设下拉框当前显示文本。</summary>
    internal string InputStyleDropValueForTest => _inputStyleDrop.Value;

    /// <summary>自检用：语言预设提示文本。</summary>
    internal string InputStyleHintForTest => _inputStyleHint.Text;

    internal Brush? InputStyleHintBrushForTest => _inputStyleHint.Foreground;

    internal bool InputStyleEnabledForTest => _inputStyleDrop.IsEnabled;

    internal string GlossaryValueForTest => _glossaryValue.Text;

    internal Brush? GlossaryValueBrushForTest => _glossaryValue.Foreground;

    internal bool GlossaryButtonEnabledForTest => _glossaryButton.IsEnabled;

    /// <summary>自检用：通过真实下拉选项点击切换语言预设。</summary>
    internal void SelectInputStyleForTest(string code)
    {
        int index = InputStylePresets.IndexOf(code);
        var buttons = _inputStyleDrop.ItemButtonsForTest;
        if (index < 0 || index >= buttons.Count)
            throw new InvalidOperationException("找不到语言预设选项: " + code);
        buttons[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    /// <summary>自检用：当前翻译引擎代码。</summary>
    internal string ProviderForTest => _s.Api.Provider;

    /// <summary>自检用：翻译引擎下拉框当前显示文本。</summary>
    internal string ProviderDropValueForTest => _providerDrop.Value;

    public void ShowAgain()
    {
        Show();
        Activate();
    }
}
