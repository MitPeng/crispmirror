namespace CrispMirror.Core.Models;

/// <summary>视频编码偏好。Auto 表示优先 H.265，并在编码器不可用时回退到 H.264。</summary>
public enum CodecPreference
{
    Auto,
    H264,
    H265,
}

/// <summary>界面中的一键画质预设。</summary>
public sealed record QualityPreset(
    string Id,
    string Name,
    string Badge,
    string ResolutionLine,
    string DetailLine,
    int MaxSize,
    int MaxFps,
    int BitrateMbps,
    CodecPreference VideoCodec)
{
    public static IReadOnlyList<QualityPreset> All { get; } = new[]
    {
        new QualityPreset(
            "hd",
            "高清 1080P",
            "推荐",
            "1920 × 1080",
            "最高 60 帧 · 16 Mbps",
            1920,
            60,
            16,
            CodecPreference.Auto),
        new QualityPreset(
            "native",
            "原画 2K+",
            "极致",
            "手机原生分辨率",
            "最高 60 帧 · 24 Mbps",
            0,
            60,
            24,
            CodecPreference.Auto),
        new QualityPreset(
            "balanced",
            "均衡 720P",
            "省流",
            "1280 × 720",
            "最高 30 帧 · 8 Mbps",
            1280,
            30,
            8,
            CodecPreference.H264),
    };

    public static QualityPreset Default => All[0];

    public static QualityPreset? Find(string? id) =>
        All.FirstOrDefault(preset => string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase));

    public static QualityPreset? Match(AppSettings settings) =>
        All.FirstOrDefault(preset =>
            preset.MaxSize == settings.MaxSize
            && preset.MaxFps == settings.MaxFps
            && preset.BitrateMbps == settings.BitrateMbps
            && preset.VideoCodec == settings.VideoCodec);
}
