using System.Text;
using System.Text.RegularExpressions;
using CrispMirror.Core.Models;

namespace CrispMirror.Core.Services;

/// <summary>提供给 scrcpy 的完整启动参数与实际生效的画质信息。</summary>
public sealed record ScrcpyLaunchPlan(
    IReadOnlyList<string> Arguments,
    CodecPreference Codec,
    string WindowTitle,
    string ResolutionName,
    bool AudioForwarded)
{
    public string CodecLabel => Codec == CodecPreference.H265 ? "H.265" : "H.264";

    public string Summary =>
        $"{ResolutionName} · {BitrateLabel} · {MaxFps} FPS · {CodecLabel}";

    public string BitrateLabel { get; init; } = string.Empty;

    public int MaxFps { get; init; }
}

/// <summary>把界面画质选项转换为 scrcpy 5.1 的命令行参数。</summary>
public static class ScrcpyCommandBuilder
{
    /// <summary>自动模式优先尝试 H.265；显式选择时尊重用户选项。</summary>
    public static CodecPreference ResolveInitialCodec(AppSettings settings)
    {
        var normalized = settings.Clone();
        normalized.Normalize();
        return normalized.VideoCodec == CodecPreference.H264 ? CodecPreference.H264 : CodecPreference.H265;
    }

    public static ScrcpyLaunchPlan Build(
        DeviceInfo device,
        AppSettings settings,
        CodecPreference? codecOverride = null)
    {
        var normalized = settings.Clone();
        normalized.Normalize();
        var codec = codecOverride
            ?? (normalized.VideoCodec == CodecPreference.H264 ? CodecPreference.H264 : CodecPreference.H265);
        var title = BuildWindowTitle(device.DisplayName);
        var audioForwarded = normalized.AudioEnabled && device.SupportsAudio;
        var arguments = new List<string>
        {
            "-s",
            device.Serial,
            $"--window-title={title}",
            $"--video-codec={(codec == CodecPreference.H265 ? "h265" : "h264")}",
            $"--video-bit-rate={normalized.BitrateMbps}M",
            $"--max-fps={normalized.MaxFps}",
            "--no-downsize-on-error",
            "--no-clipboard-autosync",
            "--disable-screensaver",
        };

        if (normalized.MaxSize > 0)
        {
            arguments.Add($"--max-size={normalized.MaxSize}");
        }

        if (audioForwarded)
        {
            arguments.Add("--audio-codec=opus");
            arguments.Add("--audio-bit-rate=192K");
        }
        else
        {
            arguments.Add("--no-audio");
        }

        if (normalized.TurnScreenOff)
        {
            arguments.Add("--turn-screen-off");
        }

        if (normalized.StayAwake)
        {
            arguments.Add("--stay-awake");
        }

        if (normalized.AlwaysOnTop)
        {
            arguments.Add("--always-on-top");
        }

        return new ScrcpyLaunchPlan(
            arguments,
            codec,
            title,
            normalized.ResolutionName,
            audioForwarded)
        {
            BitrateLabel = $"{normalized.BitrateMbps} Mbps",
            MaxFps = normalized.MaxFps,
        };
    }

    private static string BuildWindowTitle(string displayName)
    {
        var cleaned = new StringBuilder();
        foreach (var character in displayName)
        {
            if (char.IsControl(character))
            {
                continue;
            }

            cleaned.Append(char.IsWhiteSpace(character) ? ' ' : character);
        }

        var compact = Regex.Replace(cleaned.ToString(), @"\s+", " ").Trim();
        if (compact.Length == 0)
        {
            compact = "Android";
        }
        else if (compact.Length > 36)
        {
            compact = compact[..36] + "…";
        }

        return $"CrispMirror · {compact}";
    }
}
