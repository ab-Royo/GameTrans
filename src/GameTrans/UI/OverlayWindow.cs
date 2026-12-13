using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using GameTrans.Core;

namespace GameTrans.UI;

/// <summary>
/// 文本叠加层：置顶、点击穿透、不抢焦点，并可按设置从截图 / 录制中排除（避免把自己的译文再识别一遍）。
///
/// 尺寸与位置（v1.9）：由 <see cref="OverlayLayout"/> 求解，位置可选覆盖选区（默认）/ 上方 / 下方 / 左 / 右。
///   覆盖：宽度=选区宽度；高度取 max(选区高度, 实测文本高度)，译文更长时**优先向下扩展**，字号保持不变；
///         只有扩到屏幕边缘仍放不下，才按 minFontSize 兜底缩小（旧版无条件等比缩小，导致小选区里字看不清）。
///   贴边：窗口与选区同宽、贴在指定一侧，不遮挡识别区域；请求侧放不下时翻到另一侧，两侧都放不下则回退为覆盖。
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly OverlayContent _content;
    private RegionPx _region;
    private AppSettings? _settings;
    private bool _excludeFromCapture = true;

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "GameTrans Overlay";

        _content = new OverlayContent();
        Content = _content;

        SourceInitialized += (_, _) => ApplyNativeStyles();
        DpiChanged += (_, _) => Relayout();
    }

    private void ApplyNativeStyles()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        long ex = (long)Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
        ex |= Win32.WS_EX_TRANSPARENT | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW;
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, (IntPtr)ex);

        ApplyCaptureExclusion();
    }

    /// <summary>
    /// 按当前设置决定叠加层是否从截图 / 录制中排除（<see cref="Win32.WDA_EXCLUDEFROMCAPTURE"/>）。
    ///
    /// 该标记会让 NVIDIA App / GeForce Experience 的即时重放把窗口当作受保护内容并强制停录，
    /// 因此改为可选项：关闭时依赖 <c>TrayApp</c> 截图前先隐藏叠加层，不再带标记。
    /// </summary>
    private void ApplyCaptureExclusion()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (_excludeFromCapture && Win32.SetWindowDisplayAffinity(hwnd, Win32.WDA_EXCLUDEFROMCAPTURE))
            return;

        Win32.SetWindowDisplayAffinity(hwnd, Win32.WDA_NONE);
    }

    public bool IsShowing => _region.IsUsable && IsVisible;

    public void ShowText(RegionPx region, AppSettings settings, string text, string? status = null)
    {
        _region = region;
        _settings = settings;
        _excludeFromCapture = settings.Overlay.ExcludeFromCapture;
        _content.SetText(text, status);
        Relayout();
        if (!IsVisible) Show();

        // 隐藏期间标记会被释放，每次显示都按当前设置重新应用。
        ApplyCaptureExclusion();
    }

    public void UpdateText(string text, string? status = null)
    {
        _content.SetText(text, status);
        Relayout(); // 结果长度变化 → 重新量高并调整窗口
    }

    public void UpdateStatus(string? status) => _content.SetStatus(status);

    public void Dismiss()
    {
        if (!IsVisible) return;

        // 隐藏期间释放排除标记：带 WDA_EXCLUDEFROMCAPTURE 的窗口即使不可见，
        // 也会让 NVIDIA 即时重放被判定为受阻（必须关掉进程才能重开录制）。
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) Win32.SetWindowDisplayAffinity(hwnd, Win32.WDA_NONE);

        Hide();
    }

    private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

    /// <summary>按文本实测高度与设置的位置重新计算窗口大小 / 位置。</summary>
    private void Relayout()
    {
        if (!_region.IsUsable || _settings == null) return;

        var s = _settings;
        var o = s.Overlay;

        double scale = ScreenCapture.ScaleForRegion(_region);
        if (scale <= 0.1) scale = 1.0;

        var regionDip = new Rect(
            _region.Left / scale,
            _region.Top / scale,
            _region.Width / scale,
            _region.Height / scale);

        var workPx = ScreenCapture.WorkAreaForRegion(_region);
        var workDip = new Rect(
            workPx.Left / scale,
            workPx.Top / scale,
            workPx.Width / scale,
            workPx.Height / scale);

        // 字号自适应：同时看宽度与高度，小选区会缩小、大选区会放大（0.75~2.5 倍）
        double fontScale = o.AutoScaleFont
            ? Clamp(Math.Min(regionDip.Width / 420.0, regionDip.Height / 260.0), 0.75, 2.5)
            : 1.0;
        _content.ApplyStyle(o, regionDip.Width, fontScale);

        double statusH = _content.StatusHeight;
        double chrome = o.Padding * 2 + o.BorderThickness * 2;
        double needH = _content.MeasureTextHeight() + statusH + chrome;

        double minFont = Math.Max(6, Math.Min(o.MinFontSize, o.FontSize));
        var placement = OverlayLayout.Parse(o.Placement);

        OverlayGeometry geometry;
        if (placement == OverlayPlacement.Overlay)
        {
            geometry = RelayoutCover(o, regionDip, workDip, needH, statusH, chrome, minFont);
        }
        else
        {
            geometry = RelayoutBeside(o, placement, regionDip, workDip, needH, statusH, chrome, minFont);

            // 贴边位置放不下时按覆盖模式的完整规则重排（含 shrink 模式的缩字），
            // 而不是直接沿用 Beside 里的简易回退矩形。
            if (geometry.FellBack)
                geometry = RelayoutCover(o, regionDip, workDip, needH, statusH, chrome, minFont);
        }

        Width = Math.Max(OverlayLayout.MinWidth, geometry.Bounds.Width);
        Height = Math.Max(OverlayLayout.MinHeight, geometry.Bounds.Height);
        Left = geometry.Bounds.X;
        Top = geometry.Bounds.Y;
    }

    /// <summary>覆盖模式：宽度与选区一致，高度不足时向下扩展；放不下再按 minFontSize 兜底缩字。</summary>
    private OverlayGeometry RelayoutCover(OverlayOptions o, Rect regionDip, Rect workDip,
        double needH, double statusH, double chrome, double minFont)
    {
        double winH = OverlayLayout.CoverHeight(regionDip, workDip, needH);

        // 仍然放不下（极小区域 + 极长译文）：按 minFontSize 兜底缩小，绝不无限缩
        if (needH > winH + 0.5)
        {
            for (double f = _content.FontSize; f >= minFont; f -= 1.0)
            {
                _content.SetFontSize(f);
                double h = _content.MeasureTextHeight() + statusH + chrome;
                if (h <= winH) break;
            }

            if (o.OverflowMode == "expand")
            {
                // 扩展模式：如果缩到最小仍放不下，就再借一点高度（最多到屏幕底）
                double h = _content.MeasureTextHeight() + statusH + chrome;
                if (h > winH) winH = Math.Min(workDip.Height, h);
            }
        }

        return OverlayLayout.Cover(regionDip, workDip, winH);
    }

    /// <summary>
    /// 贴边模式：贴在选区外侧显示。上方 / 下方空间不足且开启「缩字以适配选区」时，
    /// 先把字号压到放得下的最大值，宁可字小一点也保留「不遮挡选区」的位置；仍放不下则回退为覆盖。
    /// </summary>
    private OverlayGeometry RelayoutBeside(OverlayOptions o, OverlayPlacement placement,
        Rect regionDip, Rect workDip, double needH, double statusH, double chrome, double minFont)
    {
        var geometry = OverlayLayout.Beside(placement, regionDip, workDip, needH);
        if (!geometry.FellBack) return geometry;

        if (o.OverflowMode != "shrink" || placement is not (OverlayPlacement.Above or OverlayPlacement.Below))
            return geometry;

        double originalFont = _content.FontSize;
        for (double f = _content.FontSize; f >= minFont; f -= 1.0)
        {
            _content.SetFontSize(f);
            double h = _content.MeasureTextHeight() + statusH + chrome;
            var trial = OverlayLayout.Beside(placement, regionDip, workDip, h);
            if (!trial.FellBack) return trial;
        }

        // 缩到下限仍放不下：恢复原字号，回退覆盖时由 RelayoutCover 按覆盖规则重排。
        _content.SetFontSize(originalFont);
        return geometry;
    }
}
