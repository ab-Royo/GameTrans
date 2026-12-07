using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using GameTrans.Core;

namespace GameTrans.UI;

/// <summary>
/// 把固定尺寸的窗口放进鼠标所在显示器的工作区。
///
/// WPF 的 <see cref="WindowStartupLocation.CenterScreen"/> 在多显示器 / 高缩放下不一定可靠：
/// 第二屏工作区只有 720 DIP 时，830 DIP 高的设置窗口会被居中到屏幕外，顶部标题栏跑到屏幕上方，
/// 用户既看不到也点不到。这里在窗口显示后读取鼠标所在显示器的物理工作区与 DPI，
/// 把窗口宽高夹紧到工作区内（必要时缩小），再以物理像素居中摆放。
/// </summary>
internal static class WindowPlacement
{
    /// <summary>窗口与工作区边缘的最小留白（DIP）。</summary>
    private const double MarginDip = 12;

    public static void FitToCursorMonitor(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            if (!Win32.GetCursorPos(out var cursor)) return;
            var monitor = Win32.MonitorFromPoint(cursor, Win32.MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero) return;

            var info = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
            if (!Win32.GetMonitorInfo(monitor, ref info)) return;
            var work = info.rcWork;
            if (work.Width <= 0 || work.Height <= 0) return;

            double scale = DpiScale(monitor, hwnd);
            int margin = Math.Max(8, (int)Math.Round(MarginDip * scale));

            // 优先用 WPF 侧设定的 DIP 尺寸换算出目标显示器上的物理尺寸；
            // ActualWidth/Height 在跨屏 DPI 下可能还是上一个显示器的换算，不能直接复用。
            double dipWidth = double.IsNaN(window.Width) ? window.ActualWidth : window.Width;
            double dipHeight = double.IsNaN(window.Height) ? window.ActualHeight : window.Height;
            int wantedWidth = (int)Math.Round(dipWidth * scale);
            int wantedHeight = (int)Math.Round(dipHeight * scale);
            var fitted = Fit(work.Left, work.Top, work.Width, work.Height,
                wantedWidth, wantedHeight, margin);
            int widthPx = fitted.Width;
            int heightPx = fitted.Height;
            int x = fitted.Left;
            int y = fitted.Top;

            // 先放宽 WPF 的最小尺寸，否则 SetWindowPos 缩小后布局又会把窗口顶回原尺寸。
            window.MinWidth = Math.Min(window.MinWidth, widthPx / scale);
            window.MinHeight = Math.Min(window.MinHeight, heightPx / scale);
            window.Width = widthPx / scale;
            window.Height = heightPx / scale;

            Win32.SetWindowPos(hwnd, IntPtr.Zero, x, y, widthPx, heightPx,
                Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);

            Log.Info($"窗口定位 {window.GetType().Name}：工作区 {work.Left},{work.Top} {work.Width}x{work.Height} " +
                     $"scale={scale:F2} → {widthPx}x{heightPx} @ ({x},{y})");
        }
        catch (Exception ex)
        {
            Log.Warn("窗口定位失败: " + ex.Message);
        }
    }

    /// <summary>
    /// 计算窗口在工作区内的物理像素位置与尺寸：超出工作区时缩小，居中，并保证四周留出边距。
    /// 抽成纯函数便于自检覆盖「1080p @150% 的高窗口」这类无法在 CI 上复现的显示器组合。
    /// </summary>
    internal static (int Left, int Top, int Width, int Height) Fit(
        int workLeft, int workTop, int workWidth, int workHeight,
        int wantedWidth, int wantedHeight, int marginPx)
    {
        int margin = Math.Max(0, marginPx);
        int maxWidth = Math.Max(200, workWidth - margin * 2);
        int maxHeight = Math.Max(160, workHeight - margin * 2);

        int width = Math.Clamp(wantedWidth, 200, maxWidth);
        int height = Math.Clamp(wantedHeight, 160, maxHeight);
        width = Math.Min(width, workWidth);
        height = Math.Min(height, workHeight);

        int left = workLeft + (workWidth - width) / 2;
        int top = workTop + (workHeight - height) / 2;
        left = Math.Clamp(left, workLeft, Math.Max(workLeft, workLeft + workWidth - width));
        top = Math.Clamp(top, workTop, Math.Max(workTop, workTop + workHeight - height));
        return (left, top, width, height);
    }

    private static double DpiScale(IntPtr monitor, IntPtr hwnd)
    {
        try
        {
            if (Win32.GetDpiForMonitor(monitor, Win32.MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
                return dpiX / 96.0;
        }
        catch (DllNotFoundException)
        {
            // Windows 7 / 老系统没有 shcore：回落到窗口 DPI。
        }

        try
        {
            uint dpi = Win32.GetDpiForWindow(hwnd);
            if (dpi > 0) return dpi / 96.0;
        }
        catch (EntryPointNotFoundException)
        {
            // 极老系统没有 GetDpiForWindow：按 100% 处理。
        }

        return 1.0;
    }
}
