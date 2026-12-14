using System.Runtime.InteropServices;
using Avalonia;

namespace BudsSwitch;

/// <summary>
/// Where the pointer is on screen. Avalonia tells this only while the pointer is over one of the
/// app's windows; a card must know it at the moment it appears, and the panel opens where the tray
/// icon was clicked. Sources: Xlib's XQueryPointer and Quartz Event Services' CGEventGetLocation.
/// </summary>
internal static unsafe partial class Pointer
{
    private const string X11 = "libX11.so.6";
    private const string CORE_GRAPHICS = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CORE_FOUNDATION = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [StructLayout(LayoutKind.Sequential)]
    private struct CGPoint { public double X, Y; }

    [LibraryImport(X11)] private static partial nint XOpenDisplay(nint name);
    [LibraryImport(X11)] private static partial nint XDefaultRootWindow(nint display);
    [LibraryImport(X11)] private static partial int XQueryPointer(nint display, nint window, nint* root, nint* child, int* rootX, int* rootY, int* windowX, int* windowY, uint* mask);
    [LibraryImport(CORE_GRAPHICS)] private static partial nint CGEventCreate(nint source);
    [LibraryImport(CORE_GRAPHICS)] private static partial CGPoint CGEventGetLocation(nint cgEvent);
    [LibraryImport(CORE_FOUNDATION)] private static partial void CFRelease(nint value);

    private static nint _display;
    private static bool _unavailable;

    /// <returns>The pointer's place in screen pixels, or null where the system does not say.</returns>
    public static PixelPoint? Locate()
    {
        if (_unavailable) return null;
        try
        {
            if (OperatingSystem.IsLinux())
            {
                // One connection for the app's lifetime; under Wayland this is the X server its X programs share.
                if (_display == 0 && (_display = XOpenDisplay(0)) == 0)
                {
                    _unavailable = true;
                    return null;
                }
                nint root, child;
                int x, y, windowX, windowY;
                uint mask;
                return XQueryPointer(_display, XDefaultRootWindow(_display), &root, &child, &x, &y, &windowX, &windowY, &mask) != 0 ? new PixelPoint(x, y) : null;
            }
            if (OperatingSystem.IsMacOS())
            {
                nint current = CGEventCreate(0);
                if (current == 0) return null;
                CGPoint point = CGEventGetLocation(current);
                CFRelease(current);
                // ponytail: points, with the origin at the main display's top left; not checked against Avalonia's
                // screen pixels on a Mac with a scaled or a second display.
                return new PixelPoint((int)point.X, (int)point.Y);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _unavailable = true;
        }
        return null;
    }
}
