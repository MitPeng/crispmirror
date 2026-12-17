using System.Text;
using CrispMirror.Core.Models;

namespace CrispMirror.Core.Services;

/// <summary>把 scrcpy 的退出状态和日志转换为可操作的中文提示。</summary>
public static class MirrorErrorInterpreter
{
    public static bool ShouldFallbackToH264(int exitCode, CodecPreference attemptedCodec, IReadOnlyCollection<string> logs)
    {
        if (exitCode != 1 || attemptedCodec != CodecPreference.H265)
        {
            return false;
        }

        if (logs.Count == 0)
        {
            return true;
        }

        return logs.Any(line =>
            line.Contains("h265", StringComparison.OrdinalIgnoreCase)
            || line.Contains("hevc", StringComparison.OrdinalIgnoreCase)
            || line.Contains("encoder", StringComparison.OrdinalIgnoreCase)
            || line.Contains("codec", StringComparison.OrdinalIgnoreCase));
    }

    public static string Explain(int exitCode, IReadOnlyCollection<string> logs)
    {
        var text = string.Join("\n", logs);
        if (exitCode == 2
            || text.Contains("Device disconnected", StringComparison.OrdinalIgnoreCase)
            || text.Contains("device disconnected", StringComparison.OrdinalIgnoreCase))
        {
            return "手机连接已断开。请重新插好数据线，等待手机重新出现在设备列表中后再开始投屏。";
        }

        if (text.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
            || text.Contains("not authorized", StringComparison.OrdinalIgnoreCase))
        {
            return "手机尚未允许 USB 调试。请解锁手机，在“允许 USB 调试吗？”弹窗中点击“允许”，然后重新检测。";
        }

        if (text.Contains("Could not find any ADB device", StringComparison.OrdinalIgnoreCase)
            || text.Contains("device not found", StringComparison.OrdinalIgnoreCase)
            || text.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return "没有找到这台手机。请确认数据线支持数据传输，并重新插拔后再试。";
        }

        if (text.Contains("encoder", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Could not open video codec", StringComparison.OrdinalIgnoreCase))
        {
            return "视频编码器无法按当前设置启动。请降低分辨率、帧率或码率后重试；如果当前不是 H.264，也可以切换为 H.264。";
        }

        if (text.Contains("Failed to push", StringComparison.OrdinalIgnoreCase)
            || text.Contains("scrcpy-server", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Could not push", StringComparison.OrdinalIgnoreCase))
        {
            return "无法向手机写入投屏组件。请解锁手机、重新插拔数据线后重试。";
        }

        if (text.Contains("Could not open video device", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Could not create renderer", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Could not create window", StringComparison.OrdinalIgnoreCase))
        {
            return "电脑端的投屏窗口无法创建。请关闭可能占用显卡的软件，或更新显卡驱动后重试。";
        }

        if (text.Contains("adb", StringComparison.OrdinalIgnoreCase)
            && (text.Contains("fail", StringComparison.OrdinalIgnoreCase) || text.Contains("error", StringComparison.OrdinalIgnoreCase)))
        {
            return "ADB 通信未能正常启动。请确认安全软件没有拦截内置 ADB，然后重新检测设备。";
        }

        return exitCode == 1
            ? "投屏内核未能启动。请重新插拔数据线后再试；如果仍然失败，请展开下方诊断信息。"
            : $"投屏进程已结束（退出代码 {exitCode}）。";
    }

    public static string BuildDiagnostic(IReadOnlyCollection<string> logs, int exitCode)
    {
        var lines = logs
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .TakeLast(16)
            .Select(line => line.Length > 280 ? line[..280] + "…" : line)
            .ToArray();
        var builder = new StringBuilder();
        builder.AppendLine($"exit_code={exitCode}");
        if (lines.Length == 0)
        {
            builder.AppendLine("scrcpy 没有输出日志。");
        }
        else
        {
            foreach (var line in lines)
            {
                builder.AppendLine(line);
            }
        }

        return builder.ToString().TrimEnd();
    }
}
