using CrispMirror.Core.Models;

namespace CrispMirror.Tests;

public sealed class QualityAndSettingsTests
{
    [Fact]
    public void DefaultPreset_IsFullHd60At16Mbps()
    {
        var preset = QualityPreset.Default;

        Assert.Equal("hd", preset.Id);
        Assert.Equal("高清 1080P", preset.Name);
        Assert.Equal(1920, preset.MaxSize);
        Assert.Equal(60, preset.MaxFps);
        Assert.Equal(16, preset.BitrateMbps);
        Assert.Equal(CodecPreference.Auto, preset.VideoCodec);
    }

    [Fact]
    public void QualityPresets_MatchAndFindById()
    {
        var settings = new AppSettings();
        Assert.Equal("hd", QualityPreset.Match(settings)?.Id);
        Assert.Equal("native", QualityPreset.Find("NATIVE")?.Id);
        Assert.Null(QualityPreset.Find("does-not-exist"));

        settings.MaxFps = 30;
        Assert.Null(QualityPreset.Match(settings));
    }

    [Fact]
    public void SettingsStore_RoundTripsAllUserChoices()
    {
        var directory = Path.Combine(Path.GetTempPath(), "CrispMirror.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "settings.json");
        try
        {
            var settings = new AppSettings
            {
                MaxSize = 0,
                MaxFps = 120,
                BitrateMbps = 32,
                VideoCodec = CodecPreference.H264,
                AudioEnabled = false,
                TurnScreenOff = false,
                StayAwake = false,
                AlwaysOnTop = true,
                AutoMirror = false,
                MinimizeOnMirror = false,
                LastDeviceSerial = "  R58M123  ",
            };

            SettingsStore.Save(path, settings);
            var json = File.ReadAllText(path);
            Assert.DoesNotContain("ResolutionName", json);
            Assert.DoesNotContain("CodecPreferenceName", json);
            Assert.DoesNotContain("QualitySummary", json);
            var loaded = SettingsStore.Load(path);

            Assert.Equal(0, loaded.MaxSize);
            Assert.Equal(120, loaded.MaxFps);
            Assert.Equal(32, loaded.BitrateMbps);
            Assert.Equal(CodecPreference.H264, loaded.VideoCodec);
            Assert.False(loaded.AudioEnabled);
            Assert.False(loaded.TurnScreenOff);
            Assert.False(loaded.StayAwake);
            Assert.True(loaded.AlwaysOnTop);
            Assert.False(loaded.AutoMirror);
            Assert.False(loaded.MinimizeOnMirror);
            Assert.Equal("R58M123", loaded.LastDeviceSerial);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void SettingsStore_InvalidJsonFallsBackToDefaults()
    {
        var directory = Path.Combine(Path.GetTempPath(), "CrispMirror.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        try
        {
            File.WriteAllText(path, "{ not json");
            var loaded = SettingsStore.Load(path);
            Assert.Equal(1920, loaded.MaxSize);
            Assert.Equal(60, loaded.MaxFps);
            Assert.Equal(16, loaded.BitrateMbps);
            Assert.Equal(CodecPreference.Auto, loaded.VideoCodec);
            Assert.True(loaded.AudioEnabled);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Normalize_ClampsCorruptValuesAndPreservesValidValues()
    {
        var settings = new AppSettings
        {
            MaxSize = 9999,
            MaxFps = 17,
            BitrateMbps = 999,
            VideoCodec = (CodecPreference)999,
            LastDeviceSerial = "   ",
        };

        settings.Normalize();

        Assert.Equal(1920, settings.MaxSize);
        Assert.Equal(60, settings.MaxFps);
        Assert.Equal(AppSettings.MaxBitrateMbps, settings.BitrateMbps);
        Assert.Equal(CodecPreference.Auto, settings.VideoCodec);
        Assert.Null(settings.LastDeviceSerial);

        settings.MaxSize = 1280;
        settings.MaxFps = 120;
        settings.BitrateMbps = 4;
        settings.Normalize();
        Assert.Equal(1280, settings.MaxSize);
        Assert.Equal(120, settings.MaxFps);
        Assert.Equal(4, settings.BitrateMbps);
    }
}
