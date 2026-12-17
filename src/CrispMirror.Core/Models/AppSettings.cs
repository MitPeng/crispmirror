using System.Text.Json.Serialization;

namespace CrispMirror.Core.Models;

/// <summary>跨会话保存的用户设置。所有值在保存和读取时都会规范化。</summary>
public sealed class AppSettings
{
    public const int MinBitrateMbps = 4;
    public const int MaxBitrateMbps = 40;

    public static IReadOnlyList<int> SupportedFps { get; } = new[] { 30, 60, 90, 120 };

    public int MaxSize { get; set; } = 1920;

    public int MaxFps { get; set; } = 60;

    public int BitrateMbps { get; set; } = 16;

    public CodecPreference VideoCodec { get; set; } = CodecPreference.Auto;

    public bool AudioEnabled { get; set; } = true;

    public bool TurnScreenOff { get; set; } = true;

    public bool StayAwake { get; set; } = true;

    public bool AlwaysOnTop { get; set; }

    public bool AutoMirror { get; set; } = true;

    public bool MinimizeOnMirror { get; set; } = true;

    public string? LastDeviceSerial { get; set; }

    [JsonIgnore]
    public string ResolutionName => MaxSize switch
    {
        0 => "原画",
        1920 => "1080P",
        1280 => "720P",
        _ => $"{MaxSize}P",
    };

    [JsonIgnore]
    public string CodecPreferenceName => VideoCodec switch
    {
        CodecPreference.H264 => "H.264 高兼容",
        CodecPreference.H265 => "H.265 高效率",
        _ => "H.265 优先",
    };

    [JsonIgnore]
    public string QualitySummary => $"{ResolutionName} · {BitrateMbps} Mbps · {MaxFps} FPS";

    /// <summary>将来自磁盘或界面的值限制到受支持的范围内。</summary>
    public void Normalize()
    {
        if (MaxSize is not (0 or 1280 or 1920))
        {
            MaxSize = 1920;
        }

        BitrateMbps = Math.Clamp(BitrateMbps, MinBitrateMbps, MaxBitrateMbps);
        if (!SupportedFps.Contains(MaxFps))
        {
            MaxFps = 60;
        }

        if (!Enum.IsDefined(VideoCodec))
        {
            VideoCodec = CodecPreference.Auto;
        }

        LastDeviceSerial = string.IsNullOrWhiteSpace(LastDeviceSerial) ? null : LastDeviceSerial.Trim();
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
