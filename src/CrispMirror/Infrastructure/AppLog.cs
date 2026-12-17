using System.IO;
using System.Text;

namespace CrispMirror.Infrastructure;

internal static class AppLog
{
    private static readonly object Gate = new();

    public static string CurrentLogFile =>
        Path.Combine(AppPaths.LogDirectory, $"crispmirror-{DateTime.Now:yyyyMMdd}.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", exception is null ? message : $"{message}{Environment.NewLine}{exception}");

    public static void DeleteOldLogs(int keepDays = 14)
    {
        try
        {
            if (!Directory.Exists(AppPaths.LogDirectory))
            {
                return;
            }

            var threshold = DateTime.Now.AddDays(-keepDays);
            foreach (var file in Directory.EnumerateFiles(AppPaths.LogDirectory, "crispmirror-*.log"))
            {
                if (File.GetLastWriteTime(file) < threshold)
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Log cleanup is best-effort and never blocks application startup.
        }
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.LogDirectory);
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(CurrentLogFile, line, new UTF8Encoding(false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Diagnostics must not bring down the UI when the log file is unavailable.
        }
    }
}
