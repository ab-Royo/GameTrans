using System.Windows;

namespace GameTrans.UI;

/// <summary>叠加层相对识别区域的位置。</summary>
internal enum OverlayPlacement
{
    /// <summary>覆盖选区（默认）：窗口与选区左上对齐、宽度一致。</summary>
    Overlay,

    Above,
    Below,
    Left,
    Right,
}

/// <summary>叠加层求解结果（DIP）：窗口矩形、实际使用的位置、是否翻转到另一侧、是否回退为覆盖。</summary>
internal readonly record struct OverlayGeometry(
    Rect Bounds,
    OverlayPlacement Used,
    bool Flipped,
    bool FellBack);

/// <summary>
/// 叠加层尺寸与位置求解（纯几何，不依赖窗口）。
///
/// 覆盖模式沿用 1.1 起的方案：宽度与选区一致，高度取 max(选区高, 文本实测高)，放不下时整体上移；
/// 上方 / 下方 / 左 / 右把窗口贴在选区外侧，避免遮住原文：请求侧放不下时翻到另一侧，
/// 两侧都放不下则回退为覆盖。
///
/// 抽成纯函数便于自检覆盖各种显示器与选区组合（与 <see cref="WindowPlacement.Fit"/> 同一思路）。
/// </summary>
internal static class OverlayLayout
{
    internal const double MinWidth = 32;
    internal const double MinHeight = 24;

    /// <summary>浮点容差：逐像素舍入后仍视为「放得下」。</summary>
    private const double Epsilon = 0.5;

    internal static OverlayPlacement Parse(string? value) => value switch
    {
        "above" => OverlayPlacement.Above,
        "below" => OverlayPlacement.Below,
        "left" => OverlayPlacement.Left,
        "right" => OverlayPlacement.Right,
        _ => OverlayPlacement.Overlay,
    };

    /// <summary>覆盖模式下的高度：选区高与文本高取较大者，且不超过工作区。</summary>
    internal static double CoverHeight(Rect region, Rect work, double contentHeight) =>
        Math.Min(Math.Max(MinHeight, Math.Max(region.Height, contentHeight)),
            Math.Max(MinHeight, work.Height));

    /// <summary>覆盖模式：贴住选区左上角、宽度一致；超出工作区时整体上移 / 左移。</summary>
    internal static OverlayGeometry Cover(Rect region, Rect work, double contentHeight)
    {
        double width = Math.Max(MinWidth, region.Width);
        double height = CoverHeight(region, work, contentHeight);

        double left = region.Left;
        double top = region.Top;
        if (left + width > work.Right) left = Math.Max(work.Left, work.Right - width);
        if (top + height > work.Bottom) top = Math.Max(work.Top, work.Bottom - height);

        return new OverlayGeometry(new Rect(left, top, width, height), OverlayPlacement.Overlay, false, false);
    }

    /// <summary>
    /// 贴在选区外侧时可用的高度预算：上方 / 下方取两侧中较大者（允许翻转），
    /// 左 / 右只有竖直方向受工作区高度限制。调用方据此决定是否需要缩小字号。
    /// </summary>
    internal static double SideHeightBudget(OverlayPlacement placement, Rect region, Rect work)
    {
        double above = Math.Max(0, region.Top - work.Top);
        double below = Math.Max(0, work.Bottom - region.Bottom);
        return placement is OverlayPlacement.Above or OverlayPlacement.Below
            ? Math.Max(above, below)
            : Math.Max(MinHeight, work.Height);
    }

    /// <summary>
    /// 贴边显示：与选区同宽、贴在指定一侧；请求侧放不下时自动翻到另一侧，
    /// 两侧都放不下则回退为覆盖（<see cref="OverlayGeometry.FellBack"/> = true）。
    /// </summary>
    internal static OverlayGeometry Beside(OverlayPlacement placement, Rect region, Rect work,
        double contentHeight)
    {
        double width = Math.Max(MinWidth, Math.Min(region.Width, Math.Max(MinWidth, work.Width)));
        double height = Math.Clamp(contentHeight, MinHeight, Math.Max(MinHeight, work.Height));

        if (placement is OverlayPlacement.Above or OverlayPlacement.Below)
        {
            double above = Math.Max(0, region.Top - work.Top);
            double below = Math.Max(0, work.Bottom - region.Bottom);
            bool wantBelow = placement == OverlayPlacement.Below;
            bool fitsBelow = height <= below + Epsilon;
            bool fitsAbove = height <= above + Epsilon;

            var used = wantBelow ? OverlayPlacement.Below : OverlayPlacement.Above;
            bool flipped = false;
            if (wantBelow && !fitsBelow && fitsAbove)
            {
                used = OverlayPlacement.Above;
                flipped = true;
            }
            else if (!wantBelow && !fitsAbove && fitsBelow)
            {
                used = OverlayPlacement.Below;
                flipped = true;
            }

            bool fits = used == OverlayPlacement.Below ? fitsBelow : fitsAbove;
            if (!fits) return Cover(region, work, contentHeight) with { FellBack = true };

            double top = used == OverlayPlacement.Below ? region.Bottom : region.Top - height;
            double left = Math.Clamp(region.Left, work.Left, Math.Max(work.Left, work.Right - width));
            top = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height));
            return new OverlayGeometry(new Rect(left, top, width, height), used, flipped, false);
        }

        // 左 / 右：与选区同宽，高度按内容，竖直方向贴住选区顶部并夹在工作区内。
        double leftSpace = Math.Max(0, region.Left - work.Left);
        double rightSpace = Math.Max(0, work.Right - region.Right);
        bool wantRight = placement == OverlayPlacement.Right;
        bool fitsRight = width <= rightSpace + Epsilon;
        bool fitsLeft = width <= leftSpace + Epsilon;

        var side = wantRight ? OverlayPlacement.Right : OverlayPlacement.Left;
        bool flip = false;
        if (wantRight && !fitsRight && fitsLeft)
        {
            side = OverlayPlacement.Left;
            flip = true;
        }
        else if (!wantRight && !fitsLeft && fitsRight)
        {
            side = OverlayPlacement.Right;
            flip = true;
        }

        bool sideFits = side == OverlayPlacement.Right ? fitsRight : fitsLeft;
        if (!sideFits) return Cover(region, work, contentHeight) with { FellBack = true };

        double x = side == OverlayPlacement.Right ? region.Right : region.Left - width;
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - width));
        double y = Math.Clamp(region.Top, work.Top, Math.Max(work.Top, work.Bottom - height));
        return new OverlayGeometry(new Rect(x, y, width, height), side, flip, false);
    }
}
