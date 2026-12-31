using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace GameTrans.Core;

/// <summary>启动日志用的系统 / 硬件摘要，所有读取失败都静默降级，不影响主流程。</summary>
internal static class SystemInfo
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);

    public static string Describe()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"操作系统: {RuntimeInformation.OSDescription} · 架构 {RuntimeInformation.OSArchitecture} · 64位系统 {Environment.Is64BitOperatingSystem}");
        sb.AppendLine($"运行时: {RuntimeInformation.FrameworkDescription} · 进程架构 {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($"CPU: {CpuName()} · 逻辑处理器 {Environment.ProcessorCount}");
        sb.AppendLine($"内存: {MemoryText()}");
        var gpus = GpuNames();
        sb.AppendLine("显卡: " + (gpus.Count > 0 ? string.Join(" / ", gpus) : "未识别"));
        try
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            var parts = screens.Select(s =>
                $"{s.DeviceName} {s.Bounds.Width}x{s.Bounds.Height} @ ({s.Bounds.Left},{s.Bounds.Top})" +
                (s.Primary ? " 主屏" : ""));
            sb.Append($"显示器: {screens.Length} 台；{string.Join("; ", parts)} · 主屏缩放 {ScreenCapture.ScaleAt(0, 0):0.##}x");
        }
        catch (Exception ex)
        {
            sb.Append("显示器: 获取失败 " + ex.Message);
        }

        return sb.ToString().TrimEnd();
    }

    private static string CpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = (key?.GetValue("ProcessorNameString") as string)?.Trim();
            return string.IsNullOrWhiteSpace(name) ? "未识别" : name;
        }
        catch
        {
            return "未识别";
        }
    }

    private static string MemoryText()
    {
        try
        {
            if (GetPhysicallyInstalledSystemMemory(out ulong kb) && kb > 0)
                return $"{kb / 1024.0 / 1024.0:0.#} GB";
        }
        catch
        {
            // 继续走兜底
        }

        var total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return total > 0 ? $"{total / 1024.0 / 1024.0 / 1024.0:0.#} GB" : "未识别";
    }

    private static List<string> GpuNames()
    {
        var names = new List<string>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (root == null) return names;
            foreach (var subName in root.GetSubKeyNames())
            {
                if (!subName.All(char.IsDigit)) continue;
                try
                {
                    using var sub = root.OpenSubKey(subName);
                    var desc = (sub?.GetValue("DriverDesc") as string)?.Trim();
                    if (!string.IsNullOrWhiteSpace(desc) && !names.Contains(desc))
                        names.Add(desc);
                }
                catch
                {
                    // 忽略单个显卡子键读取失败
                }
            }
        }
        catch
        {
            // 忽略注册表读取失败
        }

        return names;
    }
}
