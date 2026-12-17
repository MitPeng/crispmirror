using System.Globalization;
using System.IO;

namespace CrispMirror.Infrastructure;

internal sealed record PreviewOptions(
    string OutputPath,
    string State,
    double Width,
    double Height,
    double DpiScale = 1.0)
{
    private static readonly HashSet<string> SupportedStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "scanning",
        "empty",
        "auth",
        "ready",
        "multi",
        "mirroring",
        "help",
        "error",
    };

    public static bool TryParse(string[] args, out PreviewOptions? options)
    {
        options = null;
        string? outputPath = null;
        var state = "ready";
        var width = 1240.0;
        var height = 860.0;
        var dpiScale = 1.0;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (string.Equals(argument, "--preview", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= args.Length)
                {
                    return false;
                }

                outputPath = args[++index];
            }
            else if (string.Equals(argument, "--state", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                state = args[++index];
            }
            else if (string.Equals(argument, "--width", StringComparison.OrdinalIgnoreCase)
                && index + 1 < args.Length
                && double.TryParse(args[index + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedWidth))
            {
                width = Math.Clamp(parsedWidth, 1060, 2200);
                index++;
            }
            else if (string.Equals(argument, "--height", StringComparison.OrdinalIgnoreCase)
                && index + 1 < args.Length
                && double.TryParse(args[index + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedHeight))
            {
                height = Math.Clamp(parsedHeight, 700, 1500);
                index++;
            }
            else if (string.Equals(argument, "--scale", StringComparison.OrdinalIgnoreCase)
                && index + 1 < args.Length
                && double.TryParse(args[index + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedScale))
            {
                dpiScale = Math.Clamp(parsedScale, 0.75, 2.5);
                index++;
            }
        }

        if (string.IsNullOrWhiteSpace(outputPath) || !SupportedStates.Contains(state))
        {
            return false;
        }

        options = new PreviewOptions(Path.GetFullPath(outputPath), state.ToLowerInvariant(), width, height, dpiScale);
        return true;
    }
}
