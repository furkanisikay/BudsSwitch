using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering;
using Avalonia.Styling;
using Avalonia.Threading;

namespace BudsSwitch;

/// <summary>
/// The Win32 calls the app's windows make, carried out by Avalonia on Linux and macOS. The windows
/// (Card, Panel, SettingsWindow, HistoryWindow) and Program are the Windows program's own sources:
/// they create windows, set timers and read messages the way they do on Windows, and each call lands
/// here. Only what those sources use is here, and each body says where it falls short of Windows.
/// </summary>
internal static unsafe partial class Native
{
    private const nint FIRST_WINDOW = 0x1000;
    private const uint FIRST_REGISTERED_MESSAGE = 0xC000;
    // How long one wait for the next frame lasts; the windows' own loops call it once per frame.
    private const int FRAME_MS = 16;
    private const int ERROR_CALL_NOT_IMPLEMENTED = 120;
    private const int E_NOTIMPL = unchecked((int)0x80004001);
    private const uint DEFAULT_MESSAGE_SECONDS = 5;
    private const int SHELL_EXECUTE_OK = 33, SHELL_EXECUTE_NOT_FOUND = 2;
    private const string BLUETOOTH_SETTINGS = "ms-settings:bluetooth";
    private const string COLOR_SETTING = "ImmersiveColorSet";
    // The colours of a black contrast theme, as COLORREF (0x00BBGGRR), for a system that reports no such theme's colours.
    private const uint CONTRAST_WINDOW = 0x000000, CONTRAST_TEXT = 0xFFFFFF, CONTRAST_GRAY = 0x3FF23F, CONTRAST_HIGHLIGHT = 0xFFEB1A, CONTRAST_HIGHLIGHT_TEXT = 0x000000;

    private sealed class Host(nint handle, nint proc)
    {
        public readonly nint Handle = handle;
        /// <summary>The window's procedure, a <c>delegate* unmanaged[Stdcall]</c> kept as a number.</summary>
        public readonly nint Proc = proc;
        public HostWindow? Window;
        public readonly Dictionary<nuint, DispatcherTimer> Timers = [];
        public bool TracksLeave, PaintPending;
    }

    private static readonly Dictionary<string, nint> _classes = [];
    private static readonly Dictionary<nint, Host> _hosts = [];
    private static readonly Dictionary<nint, List<(uint Flags, nuint Id, string? Text)>> _menus = [];
    private static readonly nint _colorSetting = Marshal.StringToHGlobalUni(COLOR_SETTING);
    private static ClassicDesktopStyleApplicationLifetime? _lifetime;
    private static Window? _anchor;
    private static nint _lastHandle = FIRST_WINDOW;
    private static uint _lastMessage = FIRST_REGISTERED_MESSAGE;
    private static bool _quitting;
    private static int _exitCode;
    private static PixelPoint _pointer = new(-1, -1);
    private static KeyModifiers _modifiers;

    /// <summary>Starts Avalonia the first time a window, a screen or a colour is asked for; "--selftest" and "--render" never get here.</summary>
    private static void EnsureApp()
    {
        if (_lifetime is not null) return;
        _lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        AppBuilder builder = AppBuilder.Configure<App>();
#if DEBUG
        if (Headless) builder = Avalonia.Headless.AvaloniaHeadlessPlatformExtensions.UseHeadless(builder.UseSkia(), new() { UseHeadlessDrawing = false });
        else
#endif
        builder = builder.UsePlatformDetect()
            // A menu bar program: no Dock icon and no menu of its own next to the Apple menu.
            .With(new MacOSPlatformOptions { ShowInDock = false, DisableDefaultApplicationMenuItems = true });
        builder.SetupWithLifetime(_lifetime);
        // Never shown; it is where Avalonia keeps the screens and the clipboard.
        _anchor = new Window();
        if (Application.Current?.PlatformSettings is { } settings) settings.ColorValuesChanged += (_, _) => Broadcast(WM_SETTINGCHANGE, 0, _colorSetting);
    }

#if DEBUG
    /// <summary>Set by "--hostcheck": windows are drawn into memory instead of onto a screen, so a build machine can run them.</summary>
    internal static bool Headless;

    /// <summary>The Avalonia window behind a handle, for the host check.</summary>
    internal static HostWindow? WindowOf(nint window) => _hosts.GetValueOrDefault(window)?.Window;

    /// <summary>Every window Avalonia has open, for the host check.</summary>
    internal static IReadOnlyList<Window> OpenWindows => _lifetime?.Windows ?? [];
#endif

    /// <summary>Calls a window's procedure, as DispatchMessageW does on Windows.</summary>
    internal static nint Dispatch(nint window, uint message, nint wParam = 0, nint lParam = 0) =>
        _hosts.TryGetValue(window, out Host? host) && host.Proc != 0
            ? ((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)host.Proc)(window, message, wParam, lParam)
            : 0;

    private static void Broadcast(uint message, nint wParam, nint lParam)
    {
        foreach (nint window in _hosts.Keys.ToArray()) Dispatch(window, message, wParam, lParam);
    }

    /// <summary>Lets everything that is waiting on the interface thread run, for a while; the windows' own loops rely on it.</summary>
    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        if (milliseconds == 0) Dispatcher.UIThread.Post(() => frame.Continue = false, DispatcherPriority.Background);
        else DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(milliseconds));
        Dispatcher.UIThread.PushFrame(frame);
    }

    private static PlatformColorValues? Colors()
    {
        EnsureApp();
        return Application.Current?.PlatformSettings?.GetColorValues();
    }

    private static Screen? PrimaryScreen()
    {
        EnsureApp();
        return _anchor!.Screens.Primary ?? _anchor.Screens.All.FirstOrDefault();
    }

    private static RECT ToRect(PixelRect area) => new() { Left = area.X, Top = area.Y, Right = area.Right, Bottom = area.Bottom };

    // ---- the app's own additions, which have no Win32 name ----

    /// <summary>Whether the system is set to a light look; Windows reads this from its registry.</summary>
    public static bool AppsUseLightTheme() => Colors()?.ThemeVariant != PlatformThemeVariant.Dark;

    /// <summary>What UpdateLayeredWindow does on Windows: a place, an opacity and the pixels in one step.</summary>
    public static bool Present(nint window, Canvas canvas, int x, int y, byte opacity)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || host.Window is not { } target) return false;
        target.Take(canvas, canvas.Width, canvas.Height, opacity);
        target.MoveTo(x, y, canvas.Width, canvas.Height);
        return true;
    }

    // ---- kernel32 ----
    public static nint GetModuleHandleW(char* name) => 0;
    public static int CloseHandle(nint handle) => 1;
    public static nint GetCurrentProcess() => 0;
    public static nint GetCurrentThread() => 0;

    /// <summary>Not measured here: the log's "cpu cycles" stay at 0 on Linux and macOS.</summary>
    public static int QueryThreadCycleTime(nint thread, ulong* cycles)
    {
        *cycles = 0;
        return 0;
    }

    public static int SetProcessWorkingSetSize(nint process, nint minimum, nint maximum) => 0;

    /// <summary>Nothing here starts the app again after a crash; the caller logs the refusal.</summary>
    public static int RegisterApplicationRestart(char* commandLine, uint flags) => E_NOTIMPL;

    public static nint GlobalAlloc(uint flags, nuint bytes) => (nint)NativeMemory.Alloc(bytes);
    public static void* GlobalLock(nint memory) => (void*)memory;
    public static int GlobalUnlock(nint memory) => 1;

    public static nint GlobalFree(nint memory)
    {
        NativeMemory.Free((void*)memory);
        return 0;
    }

    // ---- user32: the message loop ----
    public static ushort RegisterClassExW(WNDCLASSEXW* windowClass)
    {
        _classes[new string(windowClass->ClassName)] = (nint)windowClass->WndProc;
        return 1;
    }

    public static uint RegisterWindowMessageW(string name) => ++_lastMessage;

    /// <summary>Runs the whole message loop and returns 0, the way GetMessageW does when the app quits.</summary>
    public static int GetMessageW(MSG* message, nint window, uint min, uint max)
    {
        EnsureApp();
        if (!_quitting) _lifetime!.Start([]);
        return 0;
    }

    /// <summary>Handles what is waiting and reports no message of its own, except the one that ends the app.</summary>
    public static int PeekMessageW(MSG* message, nint window, uint min, uint max, uint remove)
    {
        if (!_quitting) Pump(0);
        if (!_quitting) return 0;
        *message = new MSG { Message = WM_QUIT, WParam = _exitCode };
        return 1;
    }

    public static int TranslateMessage(MSG* message) => 0;
    public static nint DispatchMessageW(MSG* message) => 0;

    /// <summary>Safe from any thread, as on Windows: the message reaches the window's procedure on the interface thread.</summary>
    public static int PostMessageW(nint window, uint message, nint wParam, nint lParam)
    {
        Dispatcher.UIThread.Post(() => Dispatch(window, message, wParam, lParam));
        return 1;
    }

    public static void PostQuitMessage(int exitCode)
    {
        if (_quitting) return;
        (_quitting, _exitCode) = (true, exitCode);
        Dispatcher.UIThread.Post(() => _lifetime?.Shutdown(exitCode));
    }

    public static nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam) => 0;

    public static nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback)
    {
        if (!_hosts.TryGetValue(window, out Host? host)) return 0;
        if (host.Timers.Remove(id, out DispatcherTimer? running)) running.Stop();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(milliseconds, 1u)) };
        timer.Tick += (_, _) => Dispatch(window, WM_TIMER, (nint)id);
        host.Timers[id] = timer;
        timer.Start();
        return id;
    }

    public static int KillTimer(nint window, nuint id)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || !host.Timers.Remove(id, out DispatcherTimer? timer)) return 0;
        timer.Stop();
        return 1;
    }

    /// <summary>The wait for the screen's next refresh; what is waiting on the interface thread runs meanwhile.</summary>
    public static int DwmFlush()
    {
        if (!_quitting) Pump(FRAME_MS);
        return 0;
    }

    // ---- user32: windows ----

    /// <summary>
    /// A window of one of three kinds, told apart by its styles: one that is never shown and only takes
    /// messages (no size, not layered), a card or panel (layered: no frame, see-through, on top), or an
    /// ordinary window with a title bar.
    /// </summary>
    public static nint CreateWindowExW(uint exStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param)
    {
        EnsureApp();
        if (!_classes.TryGetValue(className, out nint proc)) return 0;
        var host = new Host(++_lastHandle, proc);
        _hosts[host.Handle] = host;
        bool layered = (exStyle & WS_EX_LAYERED) != 0;
        if (!layered && (style & WS_CAPTION) != WS_CAPTION) return host.Handle;

        var window = new HostWindow(host.Handle, layered, takesFocus: (exStyle & WS_EX_NOACTIVATE) == 0, resizable: (style & WS_OVERLAPPEDWINDOW) == WS_OVERLAPPEDWINDOW)
        {
            Title = title ?? Program.APP_NAME,
        };
        host.Window = window;
        if (!layered)
        {
            window.MoveTo(x, y, width, height);
            MINMAXINFO limits = default;
            Dispatch(host.Handle, WM_GETMINMAXINFO, 0, (nint)(&limits));
            if (limits.MinTrackSize.X > 0) (window.MinWidth, window.MinHeight) = (limits.MinTrackSize.X / window.Scale, limits.MinTrackSize.Y / window.Scale);
        }
        return host.Handle;
    }

    /// <summary>Called by a window that the user or the app has closed.</summary>
    internal static void Forget(nint window)
    {
        if (!_hosts.Remove(window, out Host? host)) return;
        foreach (DispatcherTimer timer in host.Timers.Values) timer.Stop();
    }

    public static int DestroyWindow(nint window)
    {
        if (!_hosts.TryGetValue(window, out Host? host)) return 0;
        if (host.Window is { } real) real.Close();
        else Forget(window);
        return 1;
    }

    public static int ShowWindow(nint window, int command)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || host.Window is not { } target) return 0;
        if (command == SW_HIDE)
        {
            target.Hide();
            return 1;
        }
        if (target.WindowState == WindowState.Minimized) target.WindowState = WindowState.Normal;
        if (!target.IsVisible) target.Show();
        return 1;
    }

    public static int SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || host.Window is not { } target) return 0;
        if (insertAfter == HWND_TOPMOST) target.Topmost = true;
        return 1;
    }

    public static int SetForegroundWindow(nint window)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || host.Window is not { } target) return 0;
        target.Activate();
        return 1;
    }

    public static int SetWindowTextW(nint window, string text)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || host.Window is not { } target) return 0;
        target.Title = text;
        return 1;
    }

    /// <summary>Cards cannot be kept out of screen sharing and recordings here; the caller logs the refusal.</summary>
    public static int SetWindowDisplayAffinity(nint window, uint affinity)
    {
        Marshal.SetLastPInvokeError(ERROR_CALL_NOT_IMPLEMENTED);
        return 0;
    }

    /// <summary>The frame's size is the system's business here: a window's size is the size of what it shows.</summary>
    public static int AdjustWindowRectEx(RECT* area, uint style, int menu, uint extendedStyle) => 1;

    public static int GetClientRect(nint window, RECT* area)
    {
        *area = default;
        if (!_hosts.TryGetValue(window, out Host? host) || host.Window is not { } target) return 0;
        (area->Right, area->Bottom) = target.PixelSize;
        return 1;
    }

    public static int ClientToScreen(nint window, POINT* point)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || host.Window is not { } target) return 0;
        PixelPoint onScreen = target.PointToScreen(new Point(point->X / target.Scale, point->Y / target.Scale));
        (point->X, point->Y) = (onScreen.X, onScreen.Y);
        return 1;
    }

    /// <summary>Asks for a WM_PAINT; several requests before it arrives make one.</summary>
    public static int InvalidateRect(nint window, RECT* area, int erase)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || host.Window is null) return 0;
        if (host.PaintPending) return 1;
        host.PaintPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            host.PaintPending = false;
            Dispatch(window, WM_PAINT);
        }, DispatcherPriority.Render);
        return 1;
    }

    /// <summary>The "device context" of a window is the window itself here.</summary>
    public static nint BeginPaint(nint window, PAINTSTRUCT* paint) => window;

    public static int EndPaint(nint window, PAINTSTRUCT* paint) => 1;

    /// <summary>Shows the top left part of a drawing surface in a window; the only way the windows use BitBlt.</summary>
    public static int BitBlt(nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation)
    {
        if (!_hosts.TryGetValue(target, out Host? host) || host.Window is not { } window || Canvas.Of(source) is not { } canvas) return 0;
        window.Take(canvas, Math.Min(width, canvas.Width), Math.Min(height, canvas.Height), 255);
        return 1;
    }

    public static int TrackMouseEvent(TRACKMOUSEEVENT* tracking)
    {
        if (!_hosts.TryGetValue(tracking->Window, out Host? host)) return 0;
        host.TracksLeave = (tracking->Flags & TME_LEAVE) != 0;
        return 1;
    }

    /// <summary>Whether a window asked to be told when the pointer leaves; asking counts once, as on Windows.</summary>
    internal static bool TakeLeaveRequest(nint window)
    {
        if (!_hosts.TryGetValue(window, out Host? host) || !host.TracksLeave) return false;
        host.TracksLeave = false;
        return true;
    }

    internal static void Seen(PixelPoint pointer) => _pointer = pointer;

    internal static void Seen(KeyModifiers modifiers) => _modifiers = modifiers;

    /// <summary>Where the pointer is on screen; where the system does not say, where it was last seen over one of the app's windows.</summary>
    public static int GetCursorPos(POINT* point)
    {
        PixelPoint pointer = Pointer.Locate() ?? _pointer;
        (point->X, point->Y) = (pointer.X, pointer.Y);
        return 1;
    }

    public static short GetKeyState(int key) => key switch
    {
        VK_SHIFT when _modifiers.HasFlag(KeyModifiers.Shift) => short.MinValue,
        VK_CONTROL when _modifiers.HasFlag(KeyModifiers.Control) || _modifiers.HasFlag(KeyModifiers.Meta) => short.MinValue,
        _ => 0,
    };

    public static nint LoadCursorW(nint instance, nint name) => 0;
    public static nint LoadIconW(nint instance, nint name) => 0;

    // ---- user32: what the system is set to ----
    public static uint GetDpiForSystem() => (uint)MathF.Round(96 * (float)(PrimaryScreen()?.Scaling ?? 1));

    public static nint MonitorFromPoint(POINT point, uint flags)
    {
        EnsureApp();
        Screens screens = _anchor!.Screens;
        Screen? screen = screens.ScreenFromPoint(new PixelPoint(point.X, point.Y)) ?? screens.Primary;
        return screen is null ? 0 : screens.All.ToList().IndexOf(screen) + 1;
    }

    public static int GetMonitorInfoW(nint monitor, MONITORINFO* info)
    {
        EnsureApp();
        IReadOnlyList<Screen> all = _anchor!.Screens.All;
        if (monitor < 1 || monitor > all.Count) return 0;
        (info->Monitor, info->Work) = (ToRect(all[(int)monitor - 1].Bounds), ToRect(all[(int)monitor - 1].WorkingArea));
        return 1;
    }

    public static int SystemParametersInfoW(uint action, uint param, void* value, uint flags)
    {
        switch (action)
        {
            case SPI_GETWORKAREA:
                *(RECT*)value = PrimaryScreen() is { } screen ? ToRect(screen.WorkingArea) : default;
                return 1;
            case SPI_GETMESSAGEDURATION:
                *(uint*)value = DEFAULT_MESSAGE_SECONDS;
                return 1;
            // ponytail: the system's "reduce motion" setting is not read here; a D-Bus and an NSWorkspace query when someone needs it.
            case SPI_GETCLIENTAREAANIMATION:
                *(int*)value = 1;
                return 1;
            // No screen reader is detected here; the tray icon's menu is a native one on every system.
            case SPI_GETSCREENREADER:
                *(int*)value = 0;
                return 1;
            case SPI_GETHIGHCONTRAST:
                ((HIGHCONTRASTW*)value)->Flags = Colors()?.ContrastPreference == ColorContrastPreference.High ? HCF_HIGHCONTRASTON : 0;
                return 1;
            default:
                return 0;
        }
    }

    public static uint GetSysColor(int index) => index switch
    {
        COLOR_WINDOW => CONTRAST_WINDOW,
        COLOR_WINDOWTEXT => CONTRAST_TEXT,
        COLOR_GRAYTEXT => CONTRAST_GRAY,
        COLOR_HIGHLIGHT => CONTRAST_HIGHLIGHT,
        COLOR_HIGHLIGHTTEXT => CONTRAST_HIGHLIGHT_TEXT,
        _ => 0,
    };

    // ---- user32: menus and the clipboard ----
    public static nint CreatePopupMenu()
    {
        _menus[++_lastHandle] = [];
        return _lastHandle;
    }

    public static int AppendMenuW(nint menu, uint flags, nuint id, string? text)
    {
        if (!_menus.TryGetValue(menu, out var items)) return 0;
        items.Add((flags, id, text));
        return 1;
    }

    /// <summary>Destroys a menu and, as on Windows, the menus that hang under it.</summary>
    public static int DestroyMenu(nint menu)
    {
        if (!_menus.Remove(menu, out var items)) return 0;
        foreach ((uint flags, nuint id, _) in items)
            if ((flags & MF_POPUP) != 0) DestroyMenu((nint)id);
        return 1;
    }

    /// <summary>The items of a menu made with <see cref="CreatePopupMenu"/>, for the tray icon's native menu.</summary>
    internal static IReadOnlyList<(uint Flags, nuint Id, string? Text)> MenuItems(nint menu) => _menus.TryGetValue(menu, out var items) ? items : [];

    /// <summary>Shows a menu at a place on screen and waits for the pick; 0 when nothing was picked.</summary>
    public static int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters)
    {
        if (!_menus.TryGetValue(menu, out var items)) return 0;
        return PopupMenu.Pick(items, x, y, rightAligned: (flags & TPM_RIGHTALIGN) != 0, bottomAligned: (flags & TPM_BOTTOMALIGN) != 0);
    }

    public static int OpenClipboard(nint owner) => 1;
    public static int EmptyClipboard() => 1;
    public static int CloseClipboard() => 1;

    /// <summary>Takes a text the way Windows takes it, as memory from <see cref="GlobalAlloc"/> that the clipboard then owns.</summary>
    public static nint SetClipboardData(uint format, nint memory)
    {
        EnsureApp();
        if (format != CF_UNICODETEXT || _anchor!.Clipboard is not { } clipboard) return 0;
        string text = new((char*)memory);
        NativeMemory.Free((void*)memory);
        _ = clipboard.SetTextAsync(text);
        return 1;
    }

    // ---- dwmapi, shell32 ----
    public static int DwmSetWindowAttribute(nint window, uint attribute, void* value, uint size)
    {
        if (attribute != DWMWA_USE_IMMERSIVE_DARK_MODE || !_hosts.TryGetValue(window, out Host? host) || host.Window is not { } target) return E_NOTIMPL;
        target.RequestedThemeVariant = *(int*)value != 0 ? ThemeVariant.Dark : ThemeVariant.Light;
        return 0;
    }

    /// <summary>The system's accent colour as 0xAARRGGBB; fails where the system has none to tell.</summary>
    public static int DwmGetColorizationColor(uint* color, int* opaqueBlend)
    {
        if (Colors() is not { } colors) return E_NOTIMPL;
        *color = colors.AccentColor1.ToUInt32();
        *opaqueBlend = 1;
        return 0;
    }

    // ponytail: "do not disturb" and full-screen apps are not detected here, so a card always shows.
    public static int SHQueryUserNotificationState(int* state)
    {
        *state = QUNS_ACCEPTS_NOTIFICATIONS;
        return 0;
    }

    /// <summary>Opens the system's Bluetooth settings for the one address the app opens; anything else goes to the system's opener.</summary>
    public static nint ShellExecuteW(nint window, string verb, string file, string? parameters, string? directory, int show)
    {
        string opener = OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        string[][] commands = file != BLUETOOTH_SETTINGS ? [[opener, file]]
            : OperatingSystem.IsMacOS() ? [[opener, "x-apple.systempreferences:com.apple.BluetoothSettings"]]
            : [["gnome-control-center", "bluetooth"], ["systemsettings", "kcm_bluetooth"], ["blueman-manager"], ["blueberry"]];
        foreach (string[] command in commands)
        {
            try
            {
                var start = new ProcessStartInfo(command[0]) { UseShellExecute = false };
                foreach (string argument in command.Skip(1)) start.ArgumentList.Add(argument);
                using Process? started = Process.Start(start);
                return SHELL_EXECUTE_OK;
            }
            catch (Win32Exception) { }
        }
        Log.Write($"could not open {(file == BLUETOOTH_SETTINGS ? "the Bluetooth settings" : file)}");
        return SHELL_EXECUTE_NOT_FOUND;
    }
}

/// <summary>The Avalonia application: no theme and no markup, because every window draws itself.</summary>
internal sealed class App : Application;

/// <summary>
/// What fills each of the app's windows: the pixels a <see cref="Canvas"/> held when it was handed
/// over. It is the window's content, so nothing Avalonia draws for a window lies over it.
/// </summary>
internal sealed unsafe class PictureView : Control, ICustomHitTest, IDisposable
{
    private WriteableBitmap? _bitmap;
    private int _width, _height;

    /// <summary>
    /// Copies the top left part of a surface. An overall opacity goes into the pixels themselves, which
    /// works wherever a see-through window does; a window's own opacity does not on every system.
    /// </summary>
    public void Take(Canvas canvas, int width, int height, byte opacity)
    {
        if (width <= 0 || height <= 0) return;
        InvalidateVisual();
        if (_bitmap is null || _bitmap.PixelSize.Width < width || _bitmap.PixelSize.Height < height)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        (_width, _height) = (width, height);
        using ILockedFramebuffer target = _bitmap.Lock();
        byte* from = (byte*)canvas.Pixels, to = (byte*)target.Address;
        for (int row = 0; row < height; row++)
        {
            var source = new ReadOnlySpan<byte>(from + (long)row * canvas.Width * 4, width * 4);
            var destination = new Span<byte>(to + (long)row * target.RowBytes, width * 4);
            if (opacity == byte.MaxValue) source.CopyTo(destination);
            else for (int i = 0; i < source.Length; i++) destination[i] = (byte)(source[i] * opacity / byte.MaxValue);
        }
    }

    public override void Render(DrawingContext context)
    {
        // One pixel of the picture is one pixel of the screen.
        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        if (_bitmap is not null) context.DrawImage(_bitmap, new Rect(0, 0, _width, _height), new Rect(0, 0, _width / scaling, _height / scaling));
    }

    /// <summary>The whole window takes the pointer, also where nothing is drawn.</summary>
    public bool HitTest(Point point) => true;

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }
}

/// <summary>
/// One of the app's windows as Avalonia sees it: it shows the pixels it is handed and passes what the
/// user does on to the window's procedure as the messages Windows would send.
/// </summary>
internal sealed unsafe class HostWindow : Window
{
    private readonly nint _handle;
    private readonly bool _layered;
    private readonly PictureView _picture = new();

    public HostWindow(nint handle, bool layered, bool takesFocus, bool resizable)
    {
        _handle = handle;
        _layered = layered;
        Content = _picture;
        // The picture is all there is to see; a card's is see-through at its corners.
        Background = null;
        CanResize = resizable;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = takesFocus;
        Focusable = takesFocus;
        if (!layered) return;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        // ponytail: on the one X11 desktop tried (WSLg) a card still took the keyboard focus, with ShowActivated
        // off and also with the window type set to "dock". Another desktop was not tried.
    }

    /// <summary>Device pixels per unit of Avalonia's.</summary>
    public float Scale => (float)RenderScaling;

    /// <summary>The size of what the window shows, in device pixels.</summary>
    public (int Width, int Height) PixelSize => ((int)Math.Round(ClientSize.Width * RenderScaling), (int)Math.Round(ClientSize.Height * RenderScaling));

    /// <summary>Takes a place and a size in device pixels.</summary>
    public void MoveTo(int x, int y, int width, int height)
    {
        var place = new PixelPoint(x, y);
        if (Position != place) Position = place;
        (double w, double h) = (width / RenderScaling, height / RenderScaling);
        if (Width != w) Width = w;
        if (Height != h) Height = h;
    }

    /// <summary>Shows the top left part of a surface, with an overall opacity.</summary>
    public void Take(Canvas canvas, int width, int height, byte opacity) => _picture.Take(canvas, width, height, opacity);

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (!_layered) Native.Dispatch(_handle, Native.WM_PAINT);
    }

    protected override void OnResized(WindowResizedEventArgs e)
    {
        base.OnResized(e);
        if (_layered) return;
        Native.Dispatch(_handle, Native.WM_SIZE);
        Native.Dispatch(_handle, Native.WM_PAINT);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Native.Seen(this.PointToScreen(e.GetPosition(this)));
        Native.Dispatch(_handle, Native.WM_MOUSEMOVE, 0, Place(e));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (Native.TakeLeaveRequest(_handle)) Native.Dispatch(_handle, Native.WM_MOUSELEAVE);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Left) Native.Dispatch(_handle, Native.WM_LBUTTONUP, 0, Place(e));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Native.Dispatch(_handle, Native.WM_MOUSEWHEEL, (nint)(short)Math.Round(e.Delta.Y * Native.WHEEL_DELTA) << 16, Place(e));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Native.Seen(e.KeyModifiers);
        if (VirtualKey(e.Key) is int key) Native.Dispatch(_handle, Native.WM_KEYDOWN, key);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        Native.Seen(e.KeyModifiers);
    }

    protected override void OnClosed(EventArgs e)
    {
        Native.Dispatch(_handle, Native.WM_DESTROY);
        Native.Forget(_handle);
        _picture.Dispose();
        base.OnClosed(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // A panel closes when the user turns to something else.
        if (change.Property == IsActiveProperty && change.NewValue is false && IsVisible) Native.Dispatch(_handle, Native.WM_ACTIVATE, Native.WA_INACTIVE);
    }

    /// <summary>The pointer's place in the window, in device pixels, packed the way a mouse message carries it.</summary>
    private nint Place(PointerEventArgs e)
    {
        Point point = e.GetPosition(this);
        int x = (int)Math.Round(point.X * RenderScaling), y = (int)Math.Round(point.Y * RenderScaling);
        return (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
    }

    /// <summary>The Windows key code of the keys the windows listen for.</summary>
    private static int? VirtualKey(Key key) => key switch
    {
        Key.Escape => Native.VK_ESCAPE,
        Key.Tab => Native.VK_TAB,
        Key.Enter => Native.VK_RETURN,
        Key.Space => Native.VK_SPACE,
        Key.Up => Native.VK_UP,
        Key.Down => Native.VK_DOWN,
        Key.Left => Native.VK_LEFT,
        Key.Right => Native.VK_RIGHT,
        Key.PageUp => Native.VK_PRIOR,
        Key.PageDown => Native.VK_NEXT,
        Key.Home => Native.VK_HOME,
        Key.End => Native.VK_END,
        >= Key.A and <= Key.Z => 'A' + (key - Key.A),
        _ => null,
    };
}
