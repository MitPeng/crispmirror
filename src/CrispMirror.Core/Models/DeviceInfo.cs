using System.Text.RegularExpressions;

namespace CrispMirror.Core.Models;

/// <summary>ADB 报告的设备连接状态。</summary>
public enum AdbDeviceState
{
    Device,
    Unauthorized,
    Offline,
    NoPermissions,
    Recovery,
    Sideload,
    Bootloader,
    Unknown,
}

/// <summary>一台 ADB 设备及其已读取的展示信息。</summary>
public sealed record DeviceInfo(
    string Serial,
    AdbDeviceState State,
    string RawState,
    string? Model = null,
    string? AndroidVersion = null,
    int? Sdk = null,
    int? ScreenWidth = null,
    int? ScreenHeight = null,
    int? BatteryPercent = null)
{
    public bool IsReady => State == AdbDeviceState.Device;

    public string DisplayName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Model))
            {
                return Serial;
            }

            return Regex.Replace(Model.Replace('_', ' ').Trim(), @"\s+", " ");
        }
    }

    public string StateText => State switch
    {
        AdbDeviceState.Device => "已授权",
        AdbDeviceState.Unauthorized => "等待手机授权",
        AdbDeviceState.Offline => "设备离线",
        AdbDeviceState.NoPermissions => "USB 权限不足",
        AdbDeviceState.Recovery => "Recovery 模式",
        AdbDeviceState.Sideload => "Sideload 模式",
        AdbDeviceState.Bootloader => "Bootloader 模式",
        _ => "状态未知",
    };

    public string Label => $"{DisplayName} · {StateText}";

    public string ResolutionText =>
        ScreenWidth is > 0 && ScreenHeight is > 0
            ? $"{ScreenWidth} × {ScreenHeight}"
            : "分辨率待读取";

    public string AndroidText =>
        string.IsNullOrWhiteSpace(AndroidVersion) ? "Android 版本待读取" : $"Android {AndroidVersion}";

    public string MetaSummary =>
        $"{AndroidText} · {ResolutionText} · 电量 {BatteryPercent?.ToString() ?? "--"}%";

    public bool SupportsAudio => Sdk is null || Sdk >= 30;
}
