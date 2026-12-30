using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using GameTrans.Core;
using GameTrans.UI;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace GameTrans;

/// <summary>托盘应用：把热键、截图、模型调用、叠加层、输入窗串起来。</summary>
public sealed class TrayApp : IDisposable
{
    private readonly DeepSeekClient _client = new();
    private readonly DeepSeekAsrClient _asr = new();
    private readonly VoiceRecorder _recorder = new();
    private readonly HotkeyManager _hotkeys = new();
    private bool _voiceBusy;
    private NotifyIcon? _tray;
    private OverlayWindow? _overlay;
    private InputWindow? _inputWindow;
    private SettingsWindow? _settingsWindow;
    private StartupWindow? _startup;
    private AppSettings _settings;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    /// <summary>最近一次网络探测结果，用于启动页与托盘菜单展示。</summary>
    private NetworkProbe? _networkProbe;

    /// <summary>最近一次更新检查结果，用于启动页展示。</summary>
    private UpdateProbe? _updateProbe;

    /// <summary>进行中的更新检查任务：手动重试时复用，避免同时发起多次请求。</summary>
    private Task<UpdateProbe?>? _updateTask;

    /// <summary>进行中的探测任务：重复调用时复用，避免同时发起多次网络探测。</summary>
    private Task<NetworkProbe?>? _networkTask;
    private CancellationTokenSource? _networkCts;
    private int _networkGeneration;

    /// <summary>选区窗口是模态的：正在选区时忽略热键，避免连按叠出多个选区窗口。</summary>
    private bool _regionPicking;

    /// <summary>启动计时，用于日志中记录托盘菜单就绪时间。</summary>
    private readonly System.Diagnostics.Stopwatch _startupClock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>
    /// 托盘菜单预热：进程内第一次创建 <see cref="System.Drawing.Font"/> 会枚举系统字体（实测 1–3 秒），
    /// WinForms 第一次构造菜单控件（ToolStrip 栈、图标与主题初始化）同样耗时数百毫秒。
    /// 两者若在 UI 线程首次触发，会把启动页卡死数秒（1.6.x 及更早版本的启动卡顿）。
    /// 这里在后台 STA 线程创建一套一次性的菜单控件后立即释放，只做预热、不显示，
    /// 真正的托盘菜单等预热完成后在 UI 线程构建，通常只需毫秒级。
    /// </summary>
    private readonly Task _trayMenuWarmup = WarmUpTrayMenuAsync();

    /// <summary>托盘菜单是否已构建完成；预热完成前右键先记下，菜单就绪后立即弹出。</summary>
    private bool _trayMenuReady;
    private bool _trayMenuRequested;

    /// <summary>同一次按键可能同时被 RegisterHotKey 与轮询兜底看到（极少数线程繁忙时会跨通道重复），
    /// 这里再做一次 180 ms 去抖，确保连按只响应一次、不会叠窗口。</summary>
    private const long DuplicatePressWindowMs = 180;

    private long _lastTranslateFireTick;
    private long _lastInputFireTick;
    private long _lastRegionFireTick;

    public TrayApp(AppSettings settings)
    {
        _settings = settings;
        Loc.SetLanguage(_settings.Ui.Language);

        _hotkeys.TranslatePressed += () => TranslateHotkey();
        _hotkeys.InputPressed += () => InputHotkey();
        _hotkeys.RegionPressed += () => RegionHotkey();
        _hotkeys.VoicePressed += VoicePressed;
        _hotkeys.VoiceReleased += VoiceReleased;

        // 先把启动页显示出来（用户双击后立刻有反馈）；托盘图标与热键注册放到 UI 空闲时再做，
        // 避免启动页出现前就把 UI 线程占住。托盘菜单另等 GDI+ 字体预热完成后再构建。
        bool firstRun = !File.Exists(SettingsStore.SettingsPath);
        bool showStartup = firstRun || _settings.Behavior.ShowStartupWindow;
        if (showStartup)
            ShowStartup();

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null)
            dispatcher.BeginInvoke(new Action(() => InitTray(showStartup)), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        else
            InitTray(showStartup);
    }

    /// <summary>后台 STA 线程：预热 GDI+ 字体与 WinForms 菜单控件栈（创建后立即释放，不显示任何窗口）。</summary>
    private static Task WarmUpTrayMenuAsync()
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                _ = Drawing.SystemFonts.MenuFont;
                using var menu = new ContextMenuStrip();
                menu.Items.Add(new ToolStripMenuItem("warmup"));
                menu.Items.Add(new ToolStripSeparator());
                var sub = new ToolStripMenuItem("warmup");
                sub.DropDownItems.Add(new ToolStripMenuItem("warmup"));
                menu.Items.Add(sub);
            }
            catch (Exception ex)
            {
                Log.Warn("托盘菜单预初始化失败，菜单将在就绪时构建（可能较慢）: " + ex.Message);
            }
            finally
            {
                done.TrySetResult(true);
            }
        })
        {
            IsBackground = true,
            Name = "GameTrans.TrayMenuWarmup",
        };

        try
        {
            thread.SetApartmentState(ApartmentState.STA);
        }
        catch (Exception ex)
        {
            Log.Warn("托盘菜单预热线程无法设为 STA: " + ex.Message);
        }

        try
        {
            thread.Start();
        }
        catch (Exception ex)
        {
            // 线程起不来时直接放行：菜单改在就绪时同步构建（只是回到较慢的旧行为）。
            Log.Warn("托盘菜单预热线程启动失败: " + ex.Message);
            done.TrySetResult(true);
        }

        return done.Task;
    }

    private void InitTray(bool startupShown)
    {
        try
        {
            _tray = new NotifyIcon
            {
                Icon = LoadTrayIcon(),
                Text = Loc.T("GameTrans 游戏聊天翻译", "GameTrans Game Chat Translator"),
                Visible = true,
            };
            _tray.DoubleClick += (_, _) => ShowStartup();
            // 菜单预热完成前右键：给出提示并记下意图，菜单就绪后直接弹出，不吞掉这次操作。
            _tray.MouseUp += (_, e) =>
            {
                if (e.Button != WinForms.MouseButtons.Right || _trayMenuReady) return;
                _trayMenuRequested = true;
                Toast(Loc.T("托盘菜单正在初始化，请稍候…", "Preparing the tray menu…"), false);
            };
            _ = BuildTrayMenuAsync();
        }
        catch (Exception ex)
        {
            Log.Error("托盘初始化失败: " + ex);
        }

        ApplyHotkeys(notify: true);

        if (!startupShown && !_settings.Region.IsUsable)
        {
            var hint = _settings.Hotkeys.RegionVk != 0
                ? Loc.F("尚未设置识别区域，请按 {0} 打开选区", "No capture region yet; press {0} to select one",
                    _settings.Hotkeys.RegionText)
                : Loc.F("尚未设置识别区域，请按 {0} 打开选区", "No capture region yet; press {0} to select one",
                    _settings.Hotkeys.TranslateText);
            Toast(hint, false);
        }

        // 启动后在后台做一次网络探测：启动页显示状态；未显示启动页时，网络异常才弹出提示。
        // 用加速器 / 代理后 DNS 可能整体失效，提前发现比等用户按 F8 才报错更友好。
        // 启动页已在构造时探测过一次，这里不重复发起。
        if (_networkProbe == null) _ = RefreshNetworkAsync(notify: !startupShown);

        // 已开启模拟输入但当前不是管理员：启动页会显示醒目警示；没开启动页时用气泡提醒一次。
        if (!startupShown && _settings.Behavior.SimulateInput && !AdminHelper.IsElevated)
            Toast(AdminHelper.SimulateInputShortWarning, true);
    }

    /// <summary>预热完成后在 UI 线程构建托盘菜单；此时 GDI+ 字体已初始化，构建只需毫秒级。</summary>
    private async Task BuildTrayMenuAsync()
    {
        await _trayMenuWarmup;
        if (_tray == null) return;

        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _tray.ContextMenuStrip = BuildMenu();
            _trayMenuReady = true;
            Log.Info($"托盘菜单已就绪 +{_startupClock.ElapsedMilliseconds} ms（构建 {clock.ElapsedMilliseconds} ms）");
        }
        catch (Exception ex)
        {
            // 构建失败不影响托盘图标与热键；下次切换到设置保存时会再尝试重建。
            Log.Error("构建托盘菜单失败: " + ex);
            return;
        }

        if (!_trayMenuRequested) return;
        _trayMenuRequested = false;
        try
        {
            ToastWindow.CloseCurrent(); // 关闭「正在初始化」气泡，避免与菜单重叠
            _tray.ContextMenuStrip.Show(WinForms.Cursor.Position);
        }
        catch (Exception ex)
        {
            Log.Warn("补弹托盘菜单失败: " + ex.Message);
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(Loc.F("翻译当前区域 ({0})", "Translate current region ({0})", _settings.Hotkeys.TranslateText),
            null, (_, _) => TranslateHotkey()));
        menu.Items.Add(new ToolStripMenuItem(Loc.F("输入翻译 ({0})", "Input translation ({0})", _settings.Hotkeys.InputText),
            null, (_, _) => InputHotkey()));
        menu.Items.Add(new ToolStripMenuItem(
            Loc.F("语音翻译：按住 {0} 说话，松手翻译并复制", "Voice translation: hold {0} to speak, release to translate and copy",
                _settings.Hotkeys.VoiceText),
            null, (_, _) => Toast(Loc.F("按住 {0} 说话，松手后自动翻译并复制到剪贴板",
                "Hold {0} and speak; release to translate and copy to the clipboard",
                _settings.Hotkeys.VoiceText), false)));
        menu.Items.Add(new ToolStripMenuItem(
            Loc.F("切换翻译引擎：{0}", "Switch engine: {0}",
                TranslationProviders.Display(_settings)),
            null, (_, _) => SwitchNextProvider()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Loc.T("启动页…", "Startup page…"), null, (_, _) => ShowStartup()));
        menu.Items.Add(new ToolStripMenuItem(RegionMenuText(), null, (_, _) => PickRegion(showToast: true)));
        bool promptFeatures = TranslationProviders.SupportsPromptFeatures(_settings.Api.Provider);
        menu.Items.Add(new ToolStripMenuItem(
            promptFeatures
                ? Loc.T("术语 / 黑话对照表…", "Glossary / Slang…")
                : Loc.T("术语 / 黑话对照表（免费翻译不可用）…", "Glossary / Slang (unavailable for free)…"),
            null, (_, _) => OpenGlossary()) { Enabled = promptFeatures });
        menu.Items.Add(new ToolStripMenuItem(Loc.T("网络诊断…", "Network diagnostics…"), null, (_, _) => _ = DiagnoseNetworkAsync()));
        menu.Items.Add(new ToolStripMenuItem(Loc.T("检查更新…", "Check for updates…"), null, (_, _) => CheckUpdatesFromTray()));
        menu.Items.Add(new ToolStripMenuItem(Loc.T("设置…", "Settings…"), null, (_, _) => OpenSettings()));
        menu.Items.Add(new ToolStripSeparator());

        var links = new ToolStripMenuItem(Loc.T("社区 / 链接", "Community / links"));
        links.DropDownItems.Add(new ToolStripMenuItem("GitHub  " + AppLinks.Repository,
            null, (_, _) => Theme.OpenUrl(AppLinks.Repository)));
        links.DropDownItems.Add(new ToolStripMenuItem(
            Loc.T("QQ 群 " + AppLinks.QQGroup + "（复制群号）", "QQ group " + AppLinks.QQGroup + " (copy)"),
            null, (_, _) => CopyQQGroup()));
        links.DropDownItems.Add(new ToolStripMenuItem(Loc.T("Bilibili 空间", "Bilibili space"),
            null, (_, _) => Theme.OpenUrl(AppLinks.Bilibili)));
        menu.Items.Add(links);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Loc.T("退出", "Exit"), null, (_, _) => Shutdown()));
        return menu;
    }

    private static void CopyQQGroup()
    {
        bool ok = AppLinks.CopyQQGroup();
        Toast(ok
                ? Loc.T("QQ 群号已复制：" + AppLinks.QQGroup, "QQ group number copied: " + AppLinks.QQGroup)
                : Loc.T("剪贴板被占用，未能复制群号", "Clipboard busy; group number was not copied"),
            !ok);
    }

    private static Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                using var extracted = Drawing.Icon.ExtractAssociatedIcon(path);
                if (extracted != null)
                    return new Drawing.Icon(extracted, new Drawing.Size(32, 32));
            }
        }
        catch (Exception ex)
        {
            Log.Error("读取应用图标失败，改用运行时绘制: " + ex.Message);
        }

        return CreateTrayIcon();
    }
    private static Drawing.Icon CreateTrayIcon()
    {
        try
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Drawing.Color.Transparent);
                using var bg = new SolidBrush(Drawing.Color.FromArgb(255, 124, 107, 255));
                g.FillEllipse(bg, 1, 1, 30, 30);
                using var fg = new SolidBrush(Drawing.Color.White);
                using var font = new Font("Microsoft YaHei UI", 15, System.Drawing.FontStyle.Bold,
                    GraphicsUnit.Pixel);
                var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                };
                g.DrawString("译", font, fg, new RectangleF(0, 0, 32, 32), sf);
            }

            return Drawing.Icon.FromHandle(bmp.GetHicon());
        }
        catch
        {
            return SystemIcons.Application;
        }
    }

    private string RegionMenuText() => _settings.Hotkeys.RegionVk != 0
        ? Loc.F("重新设置识别区域 ({0})…", "Set capture region ({0})…", _settings.Hotkeys.RegionText)
        : Loc.T("重新设置识别区域…", "Set capture region…");

    private void ApplyHotkeys(bool notify)
    {
        var result = _hotkeys.Register(_settings.Hotkeys.TranslateMods, _settings.Hotkeys.TranslateVk,
            _settings.Hotkeys.InputMods, _settings.Hotkeys.InputVk,
            _settings.Hotkeys.RegionMods, _settings.Hotkeys.RegionVk,
            _settings.Hotkeys.VoiceMods, _settings.Hotkeys.VoiceVk);

        if (result.HasError)
        {
            if (notify && !string.IsNullOrEmpty(result.Message)) Toast(result.Message, true);
            Log.Warn("热键配置错误: " + result.Message);
        }
        else if (!result.AllNativeRegistered)
        {
            // 轮询兜底不算错误：功能仍可用，只是提示用户按键可能被其他程序占用
            if (notify && !string.IsNullOrEmpty(result.Message)) Toast(result.Message, false);
            Log.Warn("热键兼容模式: " + result.Message);
        }

        Log.Info($"热键注册: {_settings.Hotkeys.TranslateText} / {_settings.Hotkeys.InputText} / " +
                 $"{_settings.Hotkeys.RegionText} " +
                 $"-> activate={result.AllNativeRegistered} " +
                 $"(translate native={_hotkeys.TranslateRegisteredNatively}, " +
                 $"input native={_hotkeys.InputRegisteredNatively}, " +
                 $"region native={_hotkeys.RegionRegisteredNatively})");
    }

    private static void Toast(string text, bool error) => ToastWindow.ShowToast(text, error);

    private string ApiKey => SettingsStore.ReadApiKey(_settings);

    /// <summary>在后台做一次网络探测，并把结果同步到启动页；网络异常时可弹出提示。</summary>
    private Task<NetworkProbe?> RefreshNetworkAsync(bool notify, bool force = false)
    {
        // 探测进行中时复用同一个任务：托盘「网络诊断…」在启动探测未完成时也不会拿到空结果。
        // force 时（手动诊断 / 刚切换引擎）不复用旧引擎的在途探测，重新按当前引擎探测。
        if (!force && _networkTask is { IsCompleted: false }) return _networkTask;
        _networkCts?.Cancel();
        _networkCts?.Dispose();
        _networkCts = new CancellationTokenSource();
        int generation = ++_networkGeneration;
        _networkTask = ProbeNetworkCoreAsync(notify, generation, _networkCts.Token);
        return _networkTask;
    }

    private async Task<NetworkProbe?> ProbeNetworkCoreAsync(bool notify, int generation,
        CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (generation != _networkGeneration) return null;
        _startup?.SetNetworkChecking();
        try
        {
            // 探测目标跟随当前翻译引擎（DeepSeek / Google / 微软 / 当前自定义接口），
            // 切换模型后不再固定探测 DeepSeek。
            var probe = await NetworkDiagnostics.ProbeAsync(
                TranslationProviders.ProbeBaseUrl(_settings), ct).ConfigureAwait(true);
            if (generation != _networkGeneration || ct.IsCancellationRequested) return null;
            Log.Info($"网络探测完成 {clock.ElapsedMilliseconds} ms：{probe.Status}");
            _networkProbe = probe;
            _startup?.SetNetwork(probe);

            if (!probe.Ok)
            {
                Log.Warn("网络诊断: " + probe.FullText.Replace('\n', ' '));
                if (notify) Toast(probe.FullText, true);
            }

            return probe;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            if (generation == _networkGeneration)
            {
                Log.Warn("网络诊断异常: " + ex.Message);
                return _networkProbe;
            }

            return null;
        }
    }

    /// <summary>托盘菜单「网络诊断…」：立即探测并给出可执行的排查建议。</summary>
    private async Task DiagnoseNetworkAsync()
    {
        var probe = await RefreshNetworkAsync(notify: false, force: true);
        if (probe == null)
        {
            Toast(Loc.T("网络诊断失败，请查看日志", "Network diagnostics failed; see the log"), true);
            return;
        }

        var text = probe.FullText +
                   "\n\n" + Loc.F("当前引擎：{0}", "Current engine: {0}",
                       TranslationProviders.Display(_settings)) +
                   "\n" + Loc.F("目标接口：{0}", "Endpoint: {0}",
                       TranslationProviders.ProbeBaseUrl(_settings)) +
                   "\n" + Loc.F("耗时：{0} ms", "Elapsed: {0} ms", probe.ElapsedMs);
        Window? owner = _startup is { IsVisible: true } startup
            ? startup
            : _settingsWindow is { IsVisible: true } settings
                ? settings
                : null;
        var title = Loc.T("GameTrans 网络诊断", "GameTrans Network Diagnostics");
        if (owner != null)
            System.Windows.MessageBox.Show(owner, text, title, MessageBoxButton.OK,
                probe.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        else
            System.Windows.MessageBox.Show(text, title, MessageBoxButton.OK,
                probe.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    /// <summary>
    /// 检查更新：只在启动页展示结果，不弹窗。自动检查一次后复用缓存；
    /// 手动点击「检查更新」或托盘菜单时强制重新请求。
    /// </summary>
    private Task<UpdateProbe?> CheckUpdatesAsync(bool manual)
    {
        if (_updateTask is { IsCompleted: false }) return _updateTask;
        if (!manual && _updateProbe != null) return Task.FromResult<UpdateProbe?>(_updateProbe);

        _updateTask = CheckUpdatesCoreAsync();
        return _updateTask;
    }

    private async Task<UpdateProbe?> CheckUpdatesCoreAsync()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _startup?.SetUpdateChecking();
        try
        {
            var probe = await UpdateChecker.CheckAsync();
            _updateProbe = probe;
            Log.Info($"更新检查完成 {clock.ElapsedMilliseconds} ms：{probe.Status} " +
                     $"最新={probe.LatestVersion} 来源={probe.Source}");
            _startup?.SetUpdate(probe);
            return probe;
        }
        catch (Exception ex)
        {
            Log.Warn("更新检查异常: " + ex.Message);
            var probe = UpdateProbe.Failed(ex.Message, clock.ElapsedMilliseconds);
            _updateProbe = probe;
            _startup?.SetUpdate(probe);
            return probe;
        }
    }

    /// <summary>托盘菜单「检查更新…」：打开启动页并立即重新检查。</summary>
    private void CheckUpdatesFromTray()
    {
        ShowStartup();
        _ = CheckUpdatesAsync(manual: true);
    }

    private bool EnsureApiKey()
    {
        // 免费翻译模式免 Key，不拦。
        if (TranslationProviders.IsFree(_settings.Api.Provider)) return true;
        if (TranslationProviders.IsCustom(_settings.Api.Provider))
        {
            var profile = _settings.Api.CurrentCustomApi;
            if (TranslationProviders.IsCustomApiReady(profile)) return true;
            Toast(profile == null
                ? Loc.T("还没有自定义 AI 接口，请在设置中添加", "No custom AI API yet; add one in Settings")
                : Loc.F("自定义接口「{0}」未配置完整，请在设置中补全地址（远程需 HTTPS）/ 模型 / API Key",
                    "Custom API \"{0}\" is incomplete; finish its URL (HTTPS required for remote), model and API key in Settings",
                    profile.DisplayName), true);
            OpenSettings();
            return false;
        }

        if (!string.IsNullOrWhiteSpace(ApiKey))
        {
            if (CustomApiProfile.IsSecureUrl(_settings.Api.BaseUrl)) return true;
            Toast(Loc.T("DeepSeek 接口地址不是 HTTPS：为防止 API Key 明文外泄，远程接口必须使用 https:// 地址（本地接口可用 http://localhost）",
                "The DeepSeek API URL does not use HTTPS. To keep the API key from leaking in plain text, remote APIs must use https:// (local APIs may use http://localhost)."), true);
            OpenSettings();
            return false;
        }
        Toast(Loc.T("尚未配置 DeepSeek API Key，请在设置中填写", "No DeepSeek API key yet; add one in Settings"), true);
        OpenSettings();
        return false;
    }

    private bool EnsureRegion(bool interactive = true)
    {
        if (_settings.Region.IsUsable) return true;
        if (!interactive) return false;
        return PickRegion(showToast: false);
    }

    private bool PickRegion(bool showToast)
    {
        // 选区窗口是 ShowDialog 模态：它有自己的消息循环，热键仍会被派发到这里。
        // 不做防重入的话，快速连按 F8/F9 会在选区窗口之上再叠一个选区窗口。
        if (_regionPicking) return false;
        _regionPicking = true;
        try
        {
            var current = _settings.Region.IsUsable
                ? new RegionPx(_settings.Region.Left, _settings.Region.Top, _settings.Region.Right,
                    _settings.Region.Bottom)
                : (RegionPx?)null;

            var picked = RegionSelectorWindow.Pick(current);
            if (picked is not { IsUsable: true })
            {
                if (showToast) Toast(Loc.T("已取消选区操作", "Region selection cancelled"), false);
                return false;
            }

            _settings.Region.HasRegion = true;
            _settings.Region.Left = picked.Value.Left;
            _settings.Region.Top = picked.Value.Top;
            _settings.Region.Right = picked.Value.Right;
            _settings.Region.Bottom = picked.Value.Bottom;
            SettingsStore.Save(_settings);
            Toast(Loc.F("识别区域已更新：{0} × {1}", "Capture region updated: {0} × {1}", _settings.Region.Width, _settings.Region.Height), false);
            return true;
        }
        finally
        {
            _regionPicking = false;
        }
    }

    /// <summary>同一次按键的重复投递去抖：连按（或两条热键通道同时命中）时只响应第一次。</summary>
    private static bool IsDuplicatePress(ref long lastTick)
    {
        long now = Environment.TickCount64;
        if (now - lastTick < DuplicatePressWindowMs) return true;
        lastTick = now;
        return false;
    }

    /// <summary>托盘菜单切换引擎：DeepSeek → Google 免费 → 微软免费 → 自定义 AI 循环，立即保存并气泡提示。</summary>
    private void SwitchNextProvider()
    {
        // 自定义档只在当前选中的接口真正可用（地址/模型齐全且有 Key，本地接口可无 Key）时
        // 才进入循环，避免切到一个空 Key 的接口上按 F8 才报错。
        var currentCustom = _settings.Api.CurrentCustomApi;
        bool customUsable = TranslationProviders.IsCustomApiReady(currentCustom);
        _settings.Api.Provider = TranslationProviders.Next(_settings.Api.Provider,
            hasCustom: customUsable);
        SettingsStore.Save(_settings);
        _settingsWindow?.SyncProviderFrom(_settings);
        _inputWindow?.SyncProviderFrom(_settings);
        _startup?.Refresh(_settings);
        RebuildTray();
        Log.Info("切换翻译引擎: " + TranslationProviders.Display(_settings));
        Toast(Loc.F("已切换：{0}", "Switched to: {0}",
            TranslationProviders.Display(_settings)), false);
        _ = RefreshNetworkAsync(notify: false, force: true);
    }

    /// <summary>重新选区热键（默认未绑定）：打开选区窗口；不依赖 API Key。</summary>
    private void RegionHotkey()
    {
        if (IsDuplicatePress(ref _lastRegionFireTick)) return;
        if (_regionPicking) return;

        if (_overlay is { IsVisible: true })
        {
            _cts?.Cancel();
            _overlay.Dismiss();
        }

        if (PickRegion(showToast: true)) _startup?.Refresh(_settings);
    }

    /// <summary>F8：显示中则隐藏；否则截图→识别→叠加显示。</summary>
    private void TranslateHotkey()
    {
        if (IsDuplicatePress(ref _lastTranslateFireTick)) return;
        if (_regionPicking) return;

        if (_overlay is { IsVisible: true })
        {
            _cts?.Cancel();
            _overlay.Dismiss();
            return;
        }

        if (!EnsureRegion()) return;
        if (!EnsureApiKey()) return;
        _ = TranslateRegionAsync();
    }

    private async Task TranslateRegionAsync()
    {
        var region = new RegionPx(_settings.Region.Left, _settings.Region.Top,
            _settings.Region.Right, _settings.Region.Bottom);
        if (!region.IsUsable)
        {
            Toast(Loc.T("识别区域无效，请重新设置", "Invalid capture region; please set it again"), true);
            return;
        }

        var cts = new CancellationTokenSource();
        var previous = _cts;
        _cts = cts;
        previous?.Cancel(); // 只取消，不 Dispose：旧任务可能仍在使用它的 token
        var ct = cts.Token;

        _overlay ??= new OverlayWindow();
        _overlay.Dismiss();

        // 让叠加层先真正消失，避免把自己截进去。DwmFlush 阻塞到下一帧提交，
        // 比固定长延时可靠：叠加层关闭「排除标记」后，这里是唯一的保险。
        Win32.DwmFlush();
        await Task.Delay(16, ct).ConfigureAwait(true);

        byte[] png;
        try
        {
            png = ScreenCapture.ToPng(ScreenCapture.Capture(region));
            Log.Info($"截图 {region.Width}x{region.Height} -> {png.Length / 1024} KB");
        }
        catch (Exception ex)
        {
            Log.Error("截图失败: " + ex);
            Toast(Loc.T("截图失败：", "Capture failed: ") + ex.Message, true);
            return;
        }

        if (ct.IsCancellationRequested) return;

        _overlay.ShowText(region, _settings, Loc.T("识别中…", "Recognizing…"), Loc.T("模型请求中", "Waiting for model"));
        var r = await _client.TranslateImageAsync(png, _settings, ApiKey, ct);

        if (ct.IsCancellationRequested) return;

        if (r.Ok)
        {
            var status = _settings.Behavior.ShowLatency
                ? $"{r.ElapsedMs} ms · {TranslationProviders.EngineLabel(_settings)}"
                : null;
            _overlay.UpdateText(r.Text, status);
            Log.Info($"翻译成功 {r.ElapsedMs}ms, {r.Text.Length} 字");
        }
        else
        {
            _overlay.UpdateText(Loc.T("翻译失败\n", "Translation failed\n") + r.Error, null);
            Log.Warn("翻译失败: " + r.Error);

            // 网络层面的失败（status=0）顺带刷新网络状态，启动页/托盘能直接看到排查建议。
            if (r.StatusCode == 0) _ = RefreshNetworkAsync(notify: false);
        }
    }

    /// <summary>F9：在选区下方展开输入框；已打开时只把它重新拉到前台，不叠新窗口。</summary>
    private void InputHotkey()
    {
        if (IsDuplicatePress(ref _lastInputFireTick)) return;
        if (_regionPicking) return;

        if (_inputWindow is { IsVisible: true } opened)
        {
            opened.Reactivate();
            return;
        }

        if (!EnsureRegion()) return;
        if (!EnsureApiKey()) return;

        var region = new RegionPx(_settings.Region.Left, _settings.Region.Top,
            _settings.Region.Right, _settings.Region.Bottom);

        var w = new InputWindow(_settings, _client, ApiKey, region, _hotkeys.SuspendFor, SwitchInputStyle);
        _inputWindow = w;
        w.Closed += (_, _) =>
        {
            if (ReferenceEquals(_inputWindow, w)) _inputWindow = null;
        };
        w.RememberForeground();
        w.Show();
        w.Reactivate();
    }

    private void ShowStartup()
    {
        // 启动页右上角关闭走 Hide，对象仍缓存着：再次打开必须复用（ShowAgain），
        // 否则每次双击托盘都会再建一个隐藏窗口，旧窗口永远留在 Application.Windows 里。
        if (_startup != null)
        {
            _startup.ShowAgain();
            if (_networkProbe != null) _startup.SetNetwork(_networkProbe);
            _ = RefreshNetworkAsync(notify: false);
            SyncUpdateToStartup();
            return;
        }

        _startup = new StartupWindow(_settings,
            onSwitchGame: SwitchGame,
            onCheckUpdates: () => _ = CheckUpdatesAsync(manual: true),
            onPickRegion: () =>
            {
                if (PickRegion(showToast: true)) _startup?.Refresh(_settings);
            },
            onOpenGlossary: OpenGlossary,
            onOpenSettings: OpenSettings,
            onShowOnStartupChanged: v =>
            {
                _settings.Behavior.ShowStartupWindow = v;
                SettingsStore.Save(_settings);
            },
            onSwitchInputStyle: SwitchInputStyle,
            onSwitchProvider: SwitchProvider);
        _startup.Closed += (_, _) => _startup = null;
        _startup.Show();
        _startup.Activate();
        if (_networkProbe != null) _startup.SetNetwork(_networkProbe);
        _ = RefreshNetworkAsync(notify: false);
        SyncUpdateToStartup();
    }

    /// <summary>把缓存的更新结果推给启动页；还没有结果时按设置自动检查一次。</summary>
    private void SyncUpdateToStartup()
    {
        if (_startup == null) return;
        if (_updateProbe != null)
        {
            _startup.SetUpdate(_updateProbe);
            return;
        }

        if (_settings.Behavior.CheckUpdates) _ = CheckUpdatesAsync(manual: false);
    }

    /// <summary>启动页切换目标游戏：立即保存当前选择，并同步设置页草稿与启动页状态。</summary>
    private void SwitchGame(string name)
    {
        if (!_settings.Games.SetCurrent(name))
        {
            _startup?.Refresh(_settings);
            return;
        }

        SettingsStore.Save(_settings);
        Log.Info("切换目标游戏: " + _settings.Games.Current +
                 $"（区域 {_settings.Region.Width}x{_settings.Region.Height}，" +
                 $"术语 {_settings.Glossary.Count} 项）");
        _settingsWindow?.SyncGamesFrom(_settings);
        _startup?.Refresh(_settings);
        Toast(Loc.F("已切换目标游戏：{0}", "Target game switched to {0}",
            _settings.Games.CurrentProfile.DisplayName), false);
    }

    /// <summary>
    /// 切换 F9 输入翻译的语言预设并立即保存：来源可以是启动页下拉框或 F9 窗内的数字键盘 Num4 / Num6。
    /// 同步设置页草稿、已打开的 F9 窗口与启动页显示；不影响 F8 画面翻译。
    /// </summary>
    private void SwitchInputStyle(string code)
    {
        var normalized = InputStylePresets.Normalize(code);
        _settings.Prompt.InputStyle = normalized;
        SettingsStore.Save(_settings);
        _settingsWindow?.SyncInputStyleFrom(_settings);
        _inputWindow?.SyncInputStyleFrom(_settings);
        _startup?.Refresh(_settings);
        Log.Info("切换 F9 语言预设: " + InputStylePresets.Resolve(normalized).DisplayName);
    }


    private void SwitchProvider(string code)
    {
        _settings.Api.Provider = TranslationProviders.Normalize(code);
        SettingsStore.Save(_settings);
        _settingsWindow?.SyncProviderFrom(_settings);
        _inputWindow?.SyncProviderFrom(_settings);
        _startup?.Refresh(_settings);
        RebuildTray();
        Toast(Loc.F("已切换：{0}", "Switched to: {0}", TranslationProviders.Display(_settings)), false);
        _ = RefreshNetworkAsync(notify: false, force: true);
    }

    private void OpenGlossary()
    {
        Window? owner = _startup is { IsVisible: true } startup
            ? startup
            : _settingsWindow is { IsVisible: true } settings
                ? settings
                : null;
        var edited = GlossaryWindow.Edit(_settings.Glossary, _settings.Games.CurrentProfile.DisplayName, owner);
        if (edited == null) return;
        _settings.Glossary = edited;
        SettingsStore.Save(_settings);
        _startup?.Refresh(_settings);
        Toast(Loc.F("术语表已保存（{0} 项）", "Glossary saved ({0} entries)", edited.Count), false);
    }
    private void OpenSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, updated =>
        {
            var languageChanged = !string.Equals(updated.Ui.Language, _settings.Ui.Language,
                StringComparison.Ordinal);
            _settings = updated;
            _inputWindow?.SyncInputStyleFrom(_settings);
            _inputWindow?.SyncProviderFrom(_settings);
            ApplyHotkeys(notify: true);
            if (languageChanged) ApplyLanguage();
            else
            {
                RebuildTray();
                _startup?.Refresh(_settings);
            }

            _ = RefreshNetworkAsync(notify: false, force: true);

            // 刚在设置里开启「检查更新」且还没有结果时，补一次检查；
            // 关闭自动检查时清掉本次运行的缓存结果，启动页改为显示「自动检查已关闭」。
            if (_settings.Behavior.CheckUpdates)
            {
                if (_updateProbe == null) _ = CheckUpdatesAsync(manual: false);
            }
            else
            {
                _updateProbe = null;
                _startup?.SetUpdate(new UpdateProbe { Status = UpdateStatus.Unknown });
            }
        }, RestartAsAdmin, api =>
        {
            // API 区单独保存（保存按钮 / 新增 / 切换 / 删除接口 / 关窗口时触发）：
            // 只合并 DeepSeek 配置与自定义接口列表，保留当前正在用的翻译引擎，
            // 立即落盘，避免之后切换引擎等保存动作把新接口覆盖掉。
            var provider = _settings.Api.Provider;
            _settings.Api = api;
            _settings.Api.Provider = provider;
            _settings.Normalize();
            SettingsStore.Save(_settings);
            _inputWindow?.SyncProviderFrom(_settings);
            RebuildTray();
            _startup?.Refresh(_settings);
            _ = RefreshNetworkAsync(notify: false, force: true);
        }, ApplyLanguage);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>界面语言变化后：刷新托盘菜单/提示，并在启动页可见时用新语言重建。</summary>
    private void ApplyLanguage()
    {
        Loc.SetLanguage(_settings.Ui.Language);
        RebuildTray();

        if (_startup != null)
        {
            // 启动页的文案在构造时按 Loc 生成；语言变化后必须重建。
            // 隐藏状态只需丢弃旧窗口（下次 ShowStartup 会用新语言新建），不要把它弹出来。
            bool wasVisible = _startup.IsVisible;
            _startup.Close();
            if (wasVisible) ShowStartup();
        }
    }

    private void RebuildTray()
    {
        if (_tray == null) return;
        _tray.Text = Loc.T("GameTrans 游戏聊天翻译", "GameTrans Game Chat Translator");
        // 菜单尚未构建完成时不必重建：延迟构建会按当前语言生成。
        if (_trayMenuReady) _tray.ContextMenuStrip = BuildMenu();
    }


    /// <summary>语音翻译按下：开始录音。识别走 DeepSeek ASR 或自定义语音接口。</summary>
    private void VoicePressed()
    {
        if (_voiceBusy || _recorder.IsRecording) return;
        bool customAsr = string.Equals(_settings.Voice.Provider, "custom",
            StringComparison.OrdinalIgnoreCase);
        if (!customAsr && string.IsNullOrWhiteSpace(ApiKey))
        {
            Toast(Loc.T("语音翻译需要 DeepSeek API Key，请在设置中填写",
                "Voice translation needs a DeepSeek API key; add one in Settings"), true);
            OpenSettings();
            return;
        }

        if (!_recorder.Start())
        {
            Toast(Loc.T("无法打开麦克风，请检查麦克风权限与设备",
                "Could not open the microphone; check microphone permission and device"), true);
            return;
        }
        Toast(Loc.F("正在录音…松开 {0} 结束", "Recording… release {0} to finish",
            _settings.Hotkeys.VoiceText), false);
    }

    /// <summary>语音翻译松开：停止录音 → 语音识别 → 当前引擎翻译 → 复制到剪贴板。</summary>
    private void VoiceReleased()
    {
        if (!_recorder.IsRecording || _voiceBusy) return;
        var wav = _recorder.Stop();
        // 太短（误触）直接忽略：WAV 头 44 字节，0.3 秒约 9600 字节 PCM。
        if (wav.Length < 44 + 9600)
        {
            Toast(Loc.T("说话时间太短，已取消", "Too short; cancelled"), false);
            return;
        }
        _ = VoiceTranslateAsync(wav);
    }

    private async Task VoiceTranslateAsync(byte[] wav)
    {
        _voiceBusy = true;
        try
        {
            Toast(Loc.T("正在识别语音…", "Recognizing speech…"), false);
            using var cts = new CancellationTokenSource(
                TimeSpan.FromSeconds(Math.Clamp(_settings.Api.TimeoutSeconds, 15, 180)));
            var heard = string.Equals(_settings.Voice.Provider, "custom", StringComparison.OrdinalIgnoreCase)
                ? await _asr.TranscribeCustomAsync(wav, _settings,
                    SettingsStore.ReadVoiceApiKey(_settings), cts.Token)
                : await _asr.TranscribeAsync(wav, _settings, ApiKey, cts.Token);
            if (!heard.Ok)
            {
                Toast(heard.Error ?? Loc.T("语音识别失败", "Voice recognition failed"), true);
                return;
            }

            Log.Info($"语音识别完成 {heard.ElapsedMs} ms，{heard.Text.Length} 字");
            Toast(Loc.F("已识别：{0}，正在翻译…", "Heard: {0}; translating…", heard.Text), false);

            // 语音目标语言独立于 F9：克隆一份设置只改输入翻译方向，不动用户原配置。
            var voiceSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
                System.Text.Json.JsonSerializer.Serialize(_settings, AppSettings.JsonOpts),
                AppSettings.JsonOpts) ?? _settings;
            voiceSettings.Prompt.InputSourceLanguage = Languages.Auto;
            voiceSettings.Prompt.InputTargetLanguage = _settings.Voice.TargetLanguage;
            var translated = await _client.TranslateTextAsync(heard.Text, voiceSettings, ApiKey, cts.Token);
            if (!translated.Ok || string.IsNullOrWhiteSpace(translated.Text))
            {
                Toast(translated.Error ?? Loc.T("翻译失败", "Translation failed"), true);
                return;
            }

            var text = translated.Text.Trim();
            if (ClipboardService.TrySetText(text, budgetMs: 800))
                Toast(Loc.F("已复制译文：{0}", "Translation copied: {0}", text), false);
            else
                Toast(Loc.F("译文：{0}（剪贴板被占用，复制失败）",
                    "Translation: {0} (clipboard busy; copy failed)", text), true);
        }
        catch (OperationCanceledException)
        {
            Toast(Loc.T("语音翻译超时，请检查网络后重试",
                "Voice translation timed out; check the network and retry"), true);
        }
        catch (Exception ex)
        {
            Log.Error("语音翻译异常: " + ex);
            Toast(Loc.F("语音翻译出错：{0}", "Voice translation error: {0}", ex.Message), true);
        }
        finally
        {
            _voiceBusy = false;
        }
    }

    /// <summary>设置页请求以管理员身份重启：成功拉起新进程后退出当前实例。</summary>
    private void RestartAsAdmin()
    {
        var error = AdminHelper.RestartElevated();
        if (error != null)
        {
            Toast(error, true);
            return;
        }

        Shutdown();
    }

    public void Shutdown()
    {
        Dispose();
        System.Windows.Application.Current?.Shutdown();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _networkCts?.Cancel();
            _networkCts?.Dispose();
            _hotkeys.Dispose();
            _recorder.Dispose();
            _inputWindow?.Close();
            _overlay?.Close();
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Warn("退出清理异常: " + ex.Message);
        }
    }
}
