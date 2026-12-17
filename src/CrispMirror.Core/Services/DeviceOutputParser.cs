using System.Globalization;
using System.Text.RegularExpressions;
using CrispMirror.Core.Models;

namespace CrispMirror.Core.Services;

/// <summary>解析 adb devices 与单次设备详情脚本的输出。</summary>
public static class DeviceOutputParser
{
    private const string MarketMarker = "@@MARKET@@";
    private const string ModelMarker = "@@MODEL@@";
    private const string AndroidMarker = "@@ANDROID@@";
    private const string SdkMarker = "@@SDK@@";
    private const string SizeMarker = "@@SIZE@@";
    private const string BatteryMarker = "@@BATTERY@@";

    private static readonly Regex DeviceLineRegex = new(
        @"^(?<serial>\S+)\s+(?<state>no\s+permissions|device|offline|unauthorized|recovery|sideload|bootloader|authorizing|connecting|unknown)(?:\s+(?<rest>.*))?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ModelFieldRegex = new(
        @"(?:^|\s)model:(?<model>\S+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PhysicalSizeRegex = new(
        @"Physical size:\s*(?<width>\d+)x(?<height>\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex BatteryLevelRegex = new(
        @"(?:^|\s)level:\s*(?<level>\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>详情脚本一次读取型号、系统版本、物理分辨率与电量。</summary>
    public const string DetailScript =
        "echo @@MARKET@@; getprop ro.product.marketname; " +
        "echo @@MODEL@@; getprop ro.product.model; " +
        "echo @@ANDROID@@; getprop ro.build.version.release; " +
        "echo @@SDK@@; getprop ro.build.version.sdk; " +
        "echo @@SIZE@@; wm size; " +
        "echo @@BATTERY@@; dumpsys battery";

    public static IReadOnlyList<DeviceInfo> ParseDevices(string output)
    {
        var devices = new List<DeviceInfo>();
        var seenSerials = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in output.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) || line.StartsWith('*'))
            {
                continue;
            }

            var match = DeviceLineRegex.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var serial = match.Groups["serial"].Value;
            if (!seenSerials.Add(serial))
            {
                continue;
            }

            var rawState = Regex.Replace(match.Groups["state"].Value, @"\s+", " ").ToLowerInvariant();
            var rest = match.Groups["rest"].Success ? match.Groups["rest"].Value : string.Empty;
            var modelMatch = ModelFieldRegex.Match(rest);
            var model = modelMatch.Success ? modelMatch.Groups["model"].Value : null;
            devices.Add(new DeviceInfo(serial, ParseState(rawState), rawState, model));
        }

        return devices;
    }

    public static DeviceInfo ApplyDetails(DeviceInfo device, string detailOutput)
    {
        var sections = ParseSections(detailOutput);
        var market = CleanProperty(GetSection(sections, MarketMarker));
        var model = CleanProperty(GetSection(sections, ModelMarker));
        var preferredModel = !string.IsNullOrWhiteSpace(market) ? market : model;
        var androidVersion = CleanProperty(GetSection(sections, AndroidMarker));
        var sdk = int.TryParse(CleanProperty(GetSection(sections, SdkMarker)), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sdkValue)
            ? sdkValue
            : (int?)null;

        int? width = null;
        int? height = null;
        var sizeMatch = PhysicalSizeRegex.Match(GetSection(sections, SizeMarker));
        if (sizeMatch.Success
            && int.TryParse(sizeMatch.Groups["width"].Value, CultureInfo.InvariantCulture, out var parsedWidth)
            && int.TryParse(sizeMatch.Groups["height"].Value, CultureInfo.InvariantCulture, out var parsedHeight)
            && parsedWidth > 0
            && parsedHeight > 0)
        {
            width = parsedWidth;
            height = parsedHeight;
        }

        int? battery = null;
        var batteryMatch = BatteryLevelRegex.Match(GetSection(sections, BatteryMarker));
        if (batteryMatch.Success
            && int.TryParse(batteryMatch.Groups["level"].Value, CultureInfo.InvariantCulture, out var parsedBattery)
            && parsedBattery is >= 0 and <= 100)
        {
            battery = parsedBattery;
        }

        return device with
        {
            Model = string.IsNullOrWhiteSpace(preferredModel) ? device.Model : preferredModel,
            AndroidVersion = string.IsNullOrWhiteSpace(androidVersion) ? device.AndroidVersion : androidVersion,
            Sdk = sdk ?? device.Sdk,
            ScreenWidth = width ?? device.ScreenWidth,
            ScreenHeight = height ?? device.ScreenHeight,
            BatteryPercent = battery ?? device.BatteryPercent,
        };
    }

    private static AdbDeviceState ParseState(string rawState) => rawState switch
    {
        "device" => AdbDeviceState.Device,
        "unauthorized" => AdbDeviceState.Unauthorized,
        "offline" => AdbDeviceState.Offline,
        "no permissions" => AdbDeviceState.NoPermissions,
        "recovery" => AdbDeviceState.Recovery,
        "sideload" => AdbDeviceState.Sideload,
        "bootloader" => AdbDeviceState.Bootloader,
        _ => AdbDeviceState.Unknown,
    };

    private static Dictionary<string, string> ParseSections(string output)
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string>? current = null;
        foreach (var rawLine in output.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line is MarketMarker or ModelMarker or AndroidMarker or SdkMarker or SizeMarker or BatteryMarker)
            {
                current = new List<string>();
                sections[line] = current;
            }
            else if (current is not null)
            {
                current.Add(line);
            }
        }

        return sections.ToDictionary(pair => pair.Key, pair => string.Join("\n", pair.Value), StringComparer.Ordinal);
    }

    private static string GetSection(IReadOnlyDictionary<string, string> sections, string marker) =>
        sections.TryGetValue(marker, out var value) ? value : string.Empty;

    private static string? CleanProperty(string value)
    {
        var firstLine = value.Replace("\r", string.Empty).Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0);
        if (string.IsNullOrWhiteSpace(firstLine))
        {
            return null;
        }

        return firstLine.Equals("unknown", StringComparison.OrdinalIgnoreCase) ? null : firstLine;
    }
}
