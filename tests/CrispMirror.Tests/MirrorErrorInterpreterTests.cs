using CrispMirror.Core.Models;
using CrispMirror.Core.Services;

namespace CrispMirror.Tests;

public sealed class MirrorErrorInterpreterTests
{
    [Fact]
    public void ShouldFallback_OnlyForAutoSuppliedH265StartFailure()
    {
        var encoderLogs = new[] { "ERROR: Could not create video encoder for h265" };

        Assert.True(MirrorErrorInterpreter.ShouldFallbackToH264(1, CodecPreference.H265, encoderLogs));
        Assert.True(MirrorErrorInterpreter.ShouldFallbackToH264(1, CodecPreference.H265, Array.Empty<string>()));
        Assert.False(MirrorErrorInterpreter.ShouldFallbackToH264(2, CodecPreference.H265, encoderLogs));
        Assert.False(MirrorErrorInterpreter.ShouldFallbackToH264(1, CodecPreference.H264, encoderLogs));
        Assert.False(MirrorErrorInterpreter.ShouldFallbackToH264(
            1,
            CodecPreference.H265,
            new[] { "ERROR: Could not find any ADB device" }));
    }

    [Fact]
    public void Explain_ProvidesActionableMessagesForCommonFailures()
    {
        Assert.Contains("断开", MirrorErrorInterpreter.Explain(2, Array.Empty<string>()));
        Assert.Contains("允许", MirrorErrorInterpreter.Explain(1, new[] { "ERROR: Device unauthorized" }));
        Assert.Contains("数据线", MirrorErrorInterpreter.Explain(1, new[] { "ERROR: Could not find any ADB device" }));
        Assert.Contains("H.264", MirrorErrorInterpreter.Explain(1, new[] { "ERROR: Could not create video encoder" }));
        Assert.Contains("投屏组件", MirrorErrorInterpreter.Explain(1, new[] { "ERROR: Failed to push scrcpy-server" }));
        Assert.Contains("显卡", MirrorErrorInterpreter.Explain(1, new[] { "ERROR: Could not create renderer" }));
        Assert.Contains("投屏内核", MirrorErrorInterpreter.Explain(1, Array.Empty<string>()));
    }

    [Fact]
    public void BuildDiagnostic_KeepsMostRecentLinesAndExitCode()
    {
        var logs = Enumerable.Range(0, 30).Select(index => $"line-{index}").ToArray();

        var diagnostic = MirrorErrorInterpreter.BuildDiagnostic(logs, 1);

        Assert.StartsWith("exit_code=1", diagnostic);
        Assert.Contains("line-29", diagnostic);
        Assert.DoesNotContain("line-0\n", diagnostic);
        Assert.Equal(17, diagnostic.Split('\n').Length);
    }
}
