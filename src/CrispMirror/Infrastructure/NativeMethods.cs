using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CrispMirror.Infrastructure;

internal static class NativeMethods
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    public static void EnableRoundedCorners(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var preference = DwmwcpRound;
        try
        {
            _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // dwmapi is absent on unsupported Windows versions; square corners remain usable.
        }
        catch (EntryPointNotFoundException)
        {
            // Windows 10 does not expose the Windows 11 corner preference.
        }
    }
}
