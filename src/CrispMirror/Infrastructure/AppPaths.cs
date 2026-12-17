using System.IO;

namespace CrispMirror.Infrastructure;

internal static class AppPaths
{
    public const string BackendVersion = "5.1";
    public const string BackendResourceName = "CrispMirror.Assets.scrcpy-win64-v5.1.zip";

    public static string DataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CrispMirror");

    public static string BackendRoot => Path.Combine(DataRoot, "backend");

    public static string SettingsFile => Path.Combine(DataRoot, "settings.json");

    public static string LogDirectory => Path.Combine(DataRoot, "logs");

    public static string ScreenshotDirectory
    {
        get
        {
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrWhiteSpace(pictures))
            {
                pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
            }

            return Path.Combine(pictures, "清屏投屏");
        }
    }
}
