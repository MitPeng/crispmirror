using CrispMirror.Core.Models;
using CrispMirror.Core.Services;

namespace CrispMirror.Tests;

public sealed class DeviceOutputParserTests
{
    [Fact]
    public void ParseDevices_HandlesDaemonNoiseAndAllCommonStates()
    {
        const string output = """
            * daemon not running; starting now at tcp:5037
            * daemon started successfully
            List of devices attached
            R58M123ABC             device usb:1-4 product:beyond1q model:SM_G973N device:beyond1q transport_id:2
            R5CT999XYZ             unauthorized usb:1-3 transport_id:3
            emulator-5554          offline transport_id:4
            192.168.1.25:5555      device product:panther model:Pixel_7 transport_id:5
            """;

        var devices = DeviceOutputParser.ParseDevices(output);

        Assert.Equal(4, devices.Count);
        Assert.Equal(AdbDeviceState.Device, devices[0].State);
        Assert.Equal("SM G973N", devices[0].DisplayName);
        Assert.Equal(AdbDeviceState.Unauthorized, devices[1].State);
        Assert.Null(devices[1].Model);
        Assert.Equal(AdbDeviceState.Offline, devices[2].State);
        Assert.Equal("192.168.1.25:5555", devices[3].Serial);
        Assert.Equal("Pixel 7", devices[3].DisplayName);
    }

    [Fact]
    public void ParseDevices_HandlesNoPermissionsWithSpacesInState()
    {
        const string output = """
            List of devices attached
            ????????????           no permissions (user in plugdev group; are your udev rules wrong?); see [http://developer.android.com/tools/device.html]
            """;

        var devices = DeviceOutputParser.ParseDevices(output);

        var device = Assert.Single(devices);
        Assert.Equal(AdbDeviceState.NoPermissions, device.State);
        Assert.Equal("????????????", device.Serial);
        Assert.Equal("USB 权限不足", device.StateText);
    }

    [Fact]
    public void ParseDevices_IgnoresMalformedLinesAndDuplicates()
    {
        const string output = """
            List of devices attached

            this is not a device line
            SERIAL1 device model:Phone_One transport_id:1
            SERIAL1 device model:Phone_One transport_id:2
            SERIAL2 weirdstate
            """;

        var devices = DeviceOutputParser.ParseDevices(output);

        var device = Assert.Single(devices);
        Assert.Equal("SERIAL1", device.Serial);
        Assert.Equal("Phone One", device.DisplayName);
    }

    [Fact]
    public void ApplyDetails_ReadsMarketNameModelAndroidSizeAndBattery()
    {
        const string detail = """
            @@MARKET@@
            Xiaomi 14
            @@MODEL@@
            23127PN0CC
            @@ANDROID@@
            14
            @@SDK@@
            34
            @@SIZE@@
            Physical size: 1080x2400
            Override size: 720x1600
            @@BATTERY@@
            Current Battery Service state:
              AC powered: false
              USB powered: true
              level: 86
              scale: 100
            """;
        var listed = new DeviceInfo("SERIAL", AdbDeviceState.Device, "device", "23127PN0CC");

        var enriched = DeviceOutputParser.ApplyDetails(listed, detail);

        Assert.Equal("Xiaomi 14", enriched.DisplayName);
        Assert.Equal("14", enriched.AndroidVersion);
        Assert.Equal(34, enriched.Sdk);
        Assert.Equal(1080, enriched.ScreenWidth);
        Assert.Equal(2400, enriched.ScreenHeight);
        Assert.Equal(86, enriched.BatteryPercent);
        Assert.Equal("Android 14 · 1080 × 2400 · 电量 86%", enriched.MetaSummary);
        Assert.True(enriched.SupportsAudio);
    }

    [Fact]
    public void ApplyDetails_FallsBackToModelAndKeepsExistingValuesWhenSectionsAreMissing()
    {
        const string detail = """
            @@MARKET@@
            unknown
            @@MODEL@@
            Pixel_7
            @@ANDROID@@
            11
            @@SDK@@
            30
            @@SIZE@@
            Physical size: 1080x2340
            @@BATTERY@@
            level: 42
            """;
        var listed = new DeviceInfo("SERIAL", AdbDeviceState.Device, "device", "old_model", "10", 29, 720, 1600, 10);

        var enriched = DeviceOutputParser.ApplyDetails(listed, detail);

        Assert.Equal("Pixel 7", enriched.DisplayName);
        Assert.Equal("11", enriched.AndroidVersion);
        Assert.Equal(30, enriched.Sdk);
        Assert.Equal(1080, enriched.ScreenWidth);
        Assert.Equal(42, enriched.BatteryPercent);

        var unchanged = DeviceOutputParser.ApplyDetails(enriched, "garbage without markers");
        Assert.Equal(enriched, unchanged);
    }
}
