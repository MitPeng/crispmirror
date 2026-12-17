using CrispMirror.Core.Models;
using CrispMirror.Core.Services;

namespace CrispMirror.Tests;

public sealed class ScrcpyCommandBuilderTests
{
    private static DeviceInfo Device(int sdk = 34) =>
        new("R58M123", AdbDeviceState.Device, "device", "Xiaomi 14", "14", sdk, 1080, 2400, 86);

    [Fact]
    public void Build_Default_UsesFullHd60At16MbpsWithAutoH265()
    {
        var plan = ScrcpyCommandBuilder.Build(Device(), new AppSettings());

        Assert.Equal(CodecPreference.H265, plan.Codec);
        Assert.Equal("1080P · 16 Mbps · 60 FPS · H.265", plan.Summary);
        Assert.True(plan.AudioForwarded);
        Assert.Equal("CrispMirror · Xiaomi 14", plan.WindowTitle);
        Assert.Contains("-s", plan.Arguments);
        Assert.Contains("R58M123", plan.Arguments);
        Assert.Contains("--video-codec=h265", plan.Arguments);
        Assert.Contains("--max-size=1920", plan.Arguments);
        Assert.Contains("--video-bit-rate=16M", plan.Arguments);
        Assert.Contains("--max-fps=60", plan.Arguments);
        Assert.Contains("--no-downsize-on-error", plan.Arguments);
        Assert.Contains("--no-clipboard-autosync", plan.Arguments);
        Assert.Contains("--disable-screensaver", plan.Arguments);
        Assert.Contains("--audio-codec=opus", plan.Arguments);
        Assert.Contains("--audio-bit-rate=192K", plan.Arguments);
        Assert.Contains("--turn-screen-off", plan.Arguments);
        Assert.Contains("--stay-awake", plan.Arguments);
        Assert.DoesNotContain("--no-audio", plan.Arguments);
        Assert.DoesNotContain("--always-on-top", plan.Arguments);
    }

    [Fact]
    public void Build_NativePreset_OmitsMaxSizeAndUses24Mbps()
    {
        var preset = QualityPreset.Find("native")!;
        var settings = new AppSettings
        {
            MaxSize = preset.MaxSize,
            MaxFps = preset.MaxFps,
            BitrateMbps = preset.BitrateMbps,
            VideoCodec = preset.VideoCodec,
        };

        var plan = ScrcpyCommandBuilder.Build(Device(), settings);

        Assert.Equal("原画 · 24 Mbps · 60 FPS · H.265", plan.Summary);
        Assert.DoesNotContain(plan.Arguments, argument => argument.StartsWith("--max-size=", StringComparison.Ordinal));
        Assert.Contains("--video-bit-rate=24M", plan.Arguments);
    }

    [Fact]
    public void Build_AutoFallbackOverride_ChangesCodecOnlyAndKeepsResolutionAndBitrate()
    {
        var settings = new AppSettings();
        var h265 = ScrcpyCommandBuilder.Build(Device(), settings);
        var h264 = ScrcpyCommandBuilder.Build(Device(), settings, CodecPreference.H264);

        Assert.Equal(CodecPreference.H265, h265.Codec);
        Assert.Equal(CodecPreference.H264, h264.Codec);
        Assert.Contains("--video-codec=h264", h264.Arguments);
        Assert.Contains("--max-size=1920", h264.Arguments);
        Assert.Contains("--video-bit-rate=16M", h264.Arguments);
        Assert.Contains("--max-fps=60", h264.Arguments);
        Assert.Contains("--no-downsize-on-error", h264.Arguments);
        Assert.Equal("1080P · 16 Mbps · 60 FPS · H.264", h264.Summary);
    }

    [Fact]
    public void Build_OldAndroid_DisablesAudioForwarding()
    {
        var plan = ScrcpyCommandBuilder.Build(Device(sdk: 29), new AppSettings { AudioEnabled = true });

        Assert.False(plan.AudioForwarded);
        Assert.Contains("--no-audio", plan.Arguments);
        Assert.DoesNotContain(plan.Arguments, argument => argument.StartsWith("--audio-", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_DisabledAudio_AndOptionalFlags_AreReflectedInArguments()
    {
        var settings = new AppSettings
        {
            AudioEnabled = false,
            TurnScreenOff = false,
            StayAwake = false,
            AlwaysOnTop = true,
            MaxFps = 120,
            BitrateMbps = 40,
            VideoCodec = CodecPreference.H264,
            MaxSize = 1280,
        };

        var plan = ScrcpyCommandBuilder.Build(Device(), settings);

        Assert.False(plan.AudioForwarded);
        Assert.Contains("--no-audio", plan.Arguments);
        Assert.Contains("--always-on-top", plan.Arguments);
        Assert.DoesNotContain("--turn-screen-off", plan.Arguments);
        Assert.DoesNotContain("--stay-awake", plan.Arguments);
        Assert.Contains("--max-size=1280", plan.Arguments);
        Assert.Contains("--max-fps=120", plan.Arguments);
        Assert.Contains("--video-bit-rate=40M", plan.Arguments);
        Assert.Equal("720P · 40 Mbps · 120 FPS · H.264", plan.Summary);
    }

    [Fact]
    public void Build_SanitizesWindowTitleAndTruncatesExtremelyLongNames()
    {
        var device = Device() with { Model = "My\nPhone\t" + new string('X', 80) };

        var plan = ScrcpyCommandBuilder.Build(device, new AppSettings());

        Assert.DoesNotContain('\n', plan.WindowTitle);
        Assert.DoesNotContain('\t', plan.WindowTitle);
        Assert.StartsWith("CrispMirror · My Phone", plan.WindowTitle);
        Assert.EndsWith("…", plan.WindowTitle);
        Assert.True(plan.WindowTitle.Length < 60);
    }

    [Fact]
    public void ResolveInitialCodec_MapsAutoToH265AndPreservesExplicitChoice()
    {
        Assert.Equal(CodecPreference.H265, ScrcpyCommandBuilder.ResolveInitialCodec(new AppSettings { VideoCodec = CodecPreference.Auto }));
        Assert.Equal(CodecPreference.H265, ScrcpyCommandBuilder.ResolveInitialCodec(new AppSettings { VideoCodec = CodecPreference.H265 }));
        Assert.Equal(CodecPreference.H264, ScrcpyCommandBuilder.ResolveInitialCodec(new AppSettings { VideoCodec = CodecPreference.H264 }));
    }
}
