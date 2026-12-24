using System.Runtime.InteropServices;

namespace BudsSwitch;

/// <summary>
/// Windows API declarations. Constants and structure layouts are copied from the Windows SDK
/// headers (10.0.26100); the self test checks the structure sizes.
/// </summary>
internal static unsafe partial class Native
{
    // ---- window messages and styles (WinUser.h) ----
    public const uint WM_NULL = 0x0000;
    public const uint WM_ACTIVATE = 0x0006;
    public const uint WM_SETTINGCHANGE = 0x001A;
    public const uint WM_MOUSEACTIVATE = 0x0021;
    public const uint WM_CONTEXTMENU = 0x007B;
    public const uint WM_KEYDOWN = 0x0100;
    public const uint WM_TIMER = 0x0113;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint WM_RBUTTONUP = 0x0205;
    public const uint WM_MOUSELEAVE = 0x02A3;
    public const int WA_INACTIVE = 0;
    public const int VK_ESCAPE = 0x1B;
    public const nint IDC_ARROW = 32512;
    public const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    public const uint SPI_GETMESSAGEDURATION = 0x2016;
    public const uint RESTART_NO_PATCH = 4, RESTART_NO_REBOOT = 8;
    public const uint TME_LEAVE = 0x00000002;
    public const uint SPI_GETHIGHCONTRAST = 0x0042;
    public const uint SPI_GETSCREENREADER = 0x0046;
    public const int VK_RETURN = 0x0D, VK_SPACE = 0x20, VK_UP = 0x26, VK_DOWN = 0x28;
    public const uint HCF_HIGHCONTRASTON = 0x00000001;
    public const int COLOR_WINDOW = 5;
    public const int COLOR_WINDOWTEXT = 8;
    public const int COLOR_HIGHLIGHT = 13;
    public const int COLOR_HIGHLIGHTTEXT = 14;
    public const int COLOR_GRAYTEXT = 17;
    public const uint WM_POWERBROADCAST = 0x0218;
    public const uint WM_DEVICECHANGE = 0x0219;
    public const uint WM_APP = 0x8000;
    public const uint WS_POPUP = 0x80000000;
    public const uint WS_EX_TOPMOST = 0x00000008;
    public const uint WS_EX_TOOLWINDOW = 0x00000080;
    public const uint WS_EX_LAYERED = 0x00080000;
    public const uint WS_EX_NOACTIVATE = 0x08000000;
    public const int MA_NOACTIVATE = 3;
    public const int SW_HIDE = 0;
    public const int SW_SHOWNORMAL = 1;
    public const int SW_SHOWNOACTIVATE = 4;
    public const int SW_SHOW = 5;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const nint HWND_TOPMOST = -1;
    public const uint ULW_ALPHA = 0x00000002;
    public const byte AC_SRC_ALPHA = 0x01;
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    public const uint SPI_GETWORKAREA = 0x0030;
    public const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
    public const int SM_CXSMICON = 49;
    public const uint PBT_APMRESUMEAUTOMATIC = 0x0012;
    public const uint MB_YESNO = 0x00000004;
    public const uint MB_ICONQUESTION = 0x00000020;
    public const uint MB_SETFOREGROUND = 0x00010000;
    public const int IDYES = 6;
    public const uint MF_STRING = 0x0000;
    public const uint MF_GRAYED = 0x0001;
    public const uint MF_CHECKED = 0x0008;
    public const uint MF_SEPARATOR = 0x0800;
    public const uint MF_POPUP = 0x0010;
    public const uint TPM_RIGHTBUTTON = 0x0002;
    public const uint TPM_RIGHTALIGN = 0x0008;
    public const uint TPM_BOTTOMALIGN = 0x0020;
    public const uint TPM_RETURNCMD = 0x0100;
    public const uint PM_REMOVE = 0x0001;
    public const uint WM_QUIT = 0x0012;
    public const uint WM_DESTROY = 0x0002, WM_SIZE = 0x0005, WM_PAINT = 0x000F, WM_ERASEBKGND = 0x0014;
    public const uint WM_GETMINMAXINFO = 0x0024, WM_MOUSEWHEEL = 0x020A;
    public const int WHEEL_DELTA = 120;
    public const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    public const uint WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000, WS_MINIMIZEBOX = 0x00020000;
    public const int VK_SHIFT = 0x10;
    public const int VK_TAB = 0x09, VK_CONTROL = 0x11, VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_END = 0x23, VK_HOME = 0x24, VK_LEFT = 0x25, VK_RIGHT = 0x27;
    public const nint IDI_APPLICATION = 32512;
    public const uint SRCCOPY = 0x00CC0020;
    public const uint CF_UNICODETEXT = 13;
    public const uint GMEM_MOVEABLE = 0x0002;
    public const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    // ---- device notifications (Dbt.h) ----
    public const uint DBT_DEVICEARRIVAL = 0x8000;
    public const uint DBT_DEVICEQUERYREMOVE = 0x8001;
    public const uint DBT_DEVICEQUERYREMOVEFAILED = 0x8002;
    public const uint DBT_DEVICEREMOVEPENDING = 0x8003;
    public const uint DBT_DEVICEREMOVECOMPLETE = 0x8004;
    public const uint DBT_CUSTOMEVENT = 0x8006;
    public const uint DBT_DEVTYP_DEVICEINTERFACE = 5;
    public const uint DBT_DEVTYP_HANDLE = 6;
    public const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0;

    // ---- Bluetooth (bthdef.h, ws2bth.h, ws2def.h) ----
    public static readonly Guid GUID_BTHPORT_DEVICE_INTERFACE = new(0x0850302A, 0xB344, 0x4FDA, 0x9B, 0xE9, 0x90, 0x57, 0x6B, 0x8D, 0x46, 0xF0);
    public static readonly Guid GUID_BLUETOOTH_HCI_EVENT = new(0xFC240062, 0x1541, 0x49BE, 0xB4, 0x63, 0x84, 0xC4, 0xDC, 0xD7, 0xBF, 0x7F);
    public const byte HCI_CONNECTION_TYPE_ACL = 1;
    public const ushort AF_BTH = 32;
    public const int SOCK_STREAM = 1;
    public const int BTHPROTO_RFCOMM = 3;
    /// <summary>Windows opens no such socket for a program (ws2bth.h has the number, the system has no user-mode L2CAP); Linux does.</summary>
    public const int BTHPROTO_L2CAP = 0x0100;
    public const nint INVALID_SOCKET = -1;

    // ---- tray icon (shellapi.h) ----
    public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    public const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_SHOWTIP = 0x80;
    public const uint NOTIFYICON_VERSION_4 = 4;
    public const uint NIN_SELECT = 0x0400;
    public const uint NIN_KEYSELECT = 0x0401;
    public const int QUNS_ACCEPTS_NOTIFICATIONS = 5;
    public const int QUNS_APP = 7;

    // ---- GDI+ (gdiplusenums.h, gdipluspixelformats.h) ----
    public const int PIXEL_FORMAT_32BPP_ARGB = 0x26200A;
    public const int PIXEL_FORMAT_32BPP_PARGB = 0xE200B;
    public const int SMOOTHING_ANTIALIAS = 4;
    public const int PIXEL_OFFSET_HALF = 4;
    public const int TEXT_ANTIALIAS = 4;
    public const int UNIT_PIXEL = 2;
    public const int LINE_CAP_ROUND = 2;
    public const int STRING_FORMAT_NO_WRAP = 0x1000;
    public const int STRING_TRIMMING_ELLIPSIS = 3;
    public const int COMPOSITING_SOURCE_OVER = 0;
    public const int COMPOSITING_SOURCE_COPY = 1;
    public const int FONT_REGULAR = 0;
    public const int FONT_BOLD = 1;
    public const int LINEAR_GRADIENT_VERTICAL = 1;
    public const int WRAP_TILE_FLIP_XY = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int Cx, Cy; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECTF { public float X, Y, Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINTF { public float X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public uint Size;
        public RECT Monitor, Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct UPDATELAYEREDWINDOWINFO
    {
        public uint Size;
        public nint Destination;
        public POINT* Position;
        public SIZE* WindowSize;
        public nint Source;
        public POINT* SourcePosition;
        public uint ColorKey;
        public BLENDFUNCTION* Blend;
        public uint Flags;
        public RECT* Dirty;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam, LParam;
        public uint Time;
        public POINT Point;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WNDCLASSEXW
    {
        public uint Size, Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> WndProc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* MenuName, ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TRACKMOUSEEVENT
    {
        public uint Size, Flags;
        public nint Window;
        public uint HoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIGHCONTRASTW
    {
        public uint Size, Flags;
        public char* DefaultScheme;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BLENDFUNCTION { public byte Op, Flags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PAINTSTRUCT
    {
        public nint Dc;
        public int Erase;
        public RECT Paint;
        public int Restore, IncUpdate;
        public fixed byte Reserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NOTIFYICONDATAW
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NOTIFYICONIDENTIFIER
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public Guid Item;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DEV_BROADCAST_HDR { public uint Size, DeviceType, Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DEV_BROADCAST_HANDLE
    {
        public uint Size, DeviceType, Reserved;
        public nint Handle, Notify;
        public Guid EventGuid;
        public int NameOffset;
        public byte Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DEV_BROADCAST_DEVICEINTERFACE_W
    {
        public uint Size, DeviceType, Reserved;
        public Guid ClassGuid;
        public char Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BTH_HCI_EVENT_INFO
    {
        public ulong Address;
        public byte ConnectionType, Connected;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SOCKADDR_BTH
    {
        public ushort AddressFamily;
        public ulong Address;
        public Guid ServiceClassId;
        public uint Port;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TIMEVAL { public int Seconds, Microseconds; }

    /// <summary>The start of an fd_set; select reads only as many sockets as the count says.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FD_SET_ONE
    {
        public uint Count;
        public nint Socket;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        public uint Size;
        public int ReturnAuthenticated, ReturnRemembered, ReturnUnknown, ReturnConnected, IssueInquiry;
        public byte TimeoutMultiplier;
        public nint Radio;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BLUETOOTH_DEVICE_INFO
    {
        public uint Size;
        public ulong Address;
        public uint ClassOfDevice;
        public int Connected, Remembered, Authenticated;
        public fixed ushort LastSeen[8];
        public fixed ushort LastUsed[8];
        public fixed char Name[248];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BLUETOOTH_RADIO_INFO
    {
        public uint Size;
        public ulong Address;
        public fixed char Name[248];
        public uint ClassOfDevice;
        public ushort LmpSubversion, Manufacturer;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GDIPLUS_STARTUP_INPUT
    {
        public uint Version;
        public nint DebugEventCallback;
        public int SuppressBackgroundThread, SuppressExternalCodecs;
    }

    // From here on Windows carries the calls out. The Linux and macOS program has its own bodies for
    // the ones its windows make, in portable/Native.*.cs.
#if WINDOWS
    // ---- kernel32 ----
    [LibraryImport("kernel32.dll")] public static partial nint GetModuleHandleW(char* name);
    [LibraryImport("kernel32.dll")] public static partial int CloseHandle(nint handle);
    [LibraryImport("kernel32.dll")] public static partial ushort GetUserDefaultUILanguage();
    [LibraryImport("kernel32.dll")] public static partial ushort GetUserDefaultLangID();
    [LibraryImport("kernel32.dll")] public static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] public static partial nint GetCurrentThread();
    [LibraryImport("kernel32.dll")] public static partial int QueryThreadCycleTime(nint thread, ulong* cycles);
    [LibraryImport("kernel32.dll")] public static partial int SetProcessWorkingSetSize(nint process, nint minimum, nint maximum);
    [LibraryImport("kernel32.dll")] public static partial int RegisterApplicationRestart(char* commandLine, uint flags);

    // ---- user32 ----
    [LibraryImport("user32.dll", SetLastError = true)] public static partial ushort RegisterClassExW(WNDCLASSEXW* windowClass);
    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowExW(uint exStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] public static partial nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] public static partial int DestroyWindow(nint window);
    [LibraryImport("user32.dll")] public static partial int GetMessageW(MSG* message, nint window, uint min, uint max);
    [LibraryImport("user32.dll")] public static partial int PeekMessageW(MSG* message, nint window, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")] public static partial int TranslateMessage(MSG* message);
    [LibraryImport("user32.dll")] public static partial nint DispatchMessageW(MSG* message);
    [LibraryImport("user32.dll")] public static partial int PostMessageW(nint window, uint message, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] public static partial void PostQuitMessage(int exitCode);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial uint RegisterWindowMessageW(string name);
    [LibraryImport("user32.dll")] public static partial nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);
    [LibraryImport("user32.dll")] public static partial int KillTimer(nint window, nuint id);
    [LibraryImport("user32.dll")] public static partial int ShowWindow(nint window, int command);
    [LibraryImport("user32.dll")] public static partial int SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int UpdateLayeredWindow(nint window, nint destination, POINT* position, SIZE* size,
        nint source, POINT* sourcePosition, uint colorKey, BLENDFUNCTION* blend, uint flags);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial int UpdateLayeredWindowIndirect(nint window, UPDATELAYEREDWINDOWINFO* info);
    [LibraryImport("user32.dll")] public static partial nint MonitorFromPoint(POINT point, uint flags);
    [LibraryImport("user32.dll")] public static partial int GetMonitorInfoW(nint monitor, MONITORINFO* info);
    [LibraryImport("user32.dll")] public static partial nint LoadCursorW(nint instance, nint name);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial int SetWindowDisplayAffinity(nint window, uint affinity);
    [LibraryImport("user32.dll")] public static partial int SystemParametersInfoW(uint action, uint param, void* value, uint flags);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] public static partial uint GetDpiForSystem();
    [LibraryImport("user32.dll")] public static partial int GetCursorPos(POINT* point);
    [LibraryImport("user32.dll")] public static partial int ClientToScreen(nint window, POINT* point);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int SetWindowTextW(nint window, string text);
    [LibraryImport("user32.dll")] public static partial int AdjustWindowRectEx(RECT* area, uint style, int menu, uint extendedStyle);
    [LibraryImport("user32.dll")] public static partial int TrackMouseEvent(TRACKMOUSEEVENT* tracking);
    [LibraryImport("user32.dll")] public static partial uint GetSysColor(int index);
    [LibraryImport("user32.dll")] public static partial int SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] public static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [LibraryImport("user32.dll")] public static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);
    [LibraryImport("user32.dll")] public static partial int DestroyMenu(nint menu);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int MessageBoxW(nint owner, string text, string caption, uint type);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial nint RegisterDeviceNotificationW(nint recipient, void* filter, uint flags);
    [LibraryImport("user32.dll")] public static partial int UnregisterDeviceNotification(nint handle);
    [LibraryImport("user32.dll")] public static partial int DestroyIcon(nint icon);
    [LibraryImport("user32.dll")] public static partial nint LoadIconW(nint instance, nint name);
    [LibraryImport("user32.dll")] public static partial nint BeginPaint(nint window, PAINTSTRUCT* paint);
    [LibraryImport("user32.dll")] public static partial int EndPaint(nint window, PAINTSTRUCT* paint);
    [LibraryImport("user32.dll")] public static partial int InvalidateRect(nint window, RECT* area, int erase);
    [LibraryImport("user32.dll")] public static partial int GetClientRect(nint window, RECT* area);
    [LibraryImport("user32.dll")] public static partial short GetKeyState(int key);
    [LibraryImport("user32.dll")] public static partial int OpenClipboard(nint owner);
    [LibraryImport("user32.dll")] public static partial int EmptyClipboard();
    [LibraryImport("user32.dll")] public static partial nint SetClipboardData(uint format, nint memory);
    [LibraryImport("user32.dll")] public static partial int CloseClipboard();
    [LibraryImport("kernel32.dll")] public static partial nint GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport("kernel32.dll")] public static partial void* GlobalLock(nint memory);
    [LibraryImport("kernel32.dll")] public static partial int GlobalUnlock(nint memory);
    [LibraryImport("kernel32.dll")] public static partial nint GlobalFree(nint memory);

    // ---- gdi32, dwmapi ----
    [LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] public static partial nint CreateDIBSection(nint dc, BITMAPINFOHEADER* info, uint usage, void** bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] public static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] public static partial int DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] public static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] public static partial int BitBlt(nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation);
    [LibraryImport("dwmapi.dll")] public static partial int DwmSetWindowAttribute(nint window, uint attribute, void* value, uint size);
    [LibraryImport("dwmapi.dll")] public static partial int DwmFlush();
    [LibraryImport("dwmapi.dll")] public static partial int DwmGetColorizationColor(uint* color, int* opaqueBlend);

    // ---- shell32 ----
    [LibraryImport("shell32.dll")] public static partial int Shell_NotifyIconW(uint message, NOTIFYICONDATAW* data);
    [LibraryImport("shell32.dll")] public static partial int Shell_NotifyIconGetRect(NOTIFYICONIDENTIFIER* identifier, RECT* location);
    [LibraryImport("shell32.dll")] public static partial int SHQueryUserNotificationState(int* state);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint ShellExecuteW(nint window, string verb, string file, string? parameters, string? directory, int show);

    // ---- ole32 ----
    [LibraryImport("ole32.dll")] public static partial int CoInitializeEx(nint reserved, uint model);
    [LibraryImport("ole32.dll")] public static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] public static partial int CoCreateInstance(Guid* classId, nint outer, uint context, Guid* interfaceId, nint* instance);
    [LibraryImport("ole32.dll")] public static partial void CoTaskMemFree(nint memory);
    [LibraryImport("ole32.dll")] public static partial int PropVariantClear(void* value);

    // ---- ws2_32 ----
    [LibraryImport("ws2_32.dll")] public static partial int WSAStartup(ushort version, void* data);
    [LibraryImport("ws2_32.dll", SetLastError = true)] public static partial nint socket(int family, int type, int protocol);
    [LibraryImport("ws2_32.dll", SetLastError = true)] public static partial int connect(nint socket, SOCKADDR_BTH* address, int length);
    [LibraryImport("ws2_32.dll", SetLastError = true)] public static partial int recv(nint socket, byte* buffer, int length, int flags);
    [LibraryImport("ws2_32.dll", SetLastError = true)] public static partial int send(nint socket, byte* buffer, int length, int flags);
    [LibraryImport("ws2_32.dll", SetLastError = true)] public static partial int select(int ignored, FD_SET_ONE* read, void* write, void* except, TIMEVAL* timeout);
    [LibraryImport("ws2_32.dll")] public static partial int closesocket(nint socket);

    // ---- bthprops.cpl (BluetoothAPIs.h) ----
    [LibraryImport("bthprops.cpl", SetLastError = true)] public static partial nint BluetoothFindFirstRadio(uint* parameters, nint* radio);
    [LibraryImport("bthprops.cpl")] public static partial int BluetoothFindRadioClose(nint find);
    [LibraryImport("bthprops.cpl")] public static partial uint BluetoothGetRadioInfo(nint radio, BLUETOOTH_RADIO_INFO* info);
    [LibraryImport("bthprops.cpl", SetLastError = true)]
    public static partial nint BluetoothFindFirstDevice(BLUETOOTH_DEVICE_SEARCH_PARAMS* parameters, BLUETOOTH_DEVICE_INFO* info);
    [LibraryImport("bthprops.cpl")] public static partial int BluetoothFindNextDevice(nint find, BLUETOOTH_DEVICE_INFO* info);
    [LibraryImport("bthprops.cpl")] public static partial int BluetoothFindDeviceClose(nint find);
    [LibraryImport("bthprops.cpl")] public static partial uint BluetoothGetDeviceInfo(nint radio, BLUETOOTH_DEVICE_INFO* info);

    // ---- gdiplus (gdiplusflat.h); every function returns a status, 0 is Ok ----
    [LibraryImport("gdiplus.dll")] public static partial int GdiplusStartup(nuint* token, GDIPLUS_STARTUP_INPUT* input, void* output);
    [LibraryImport("gdiplus.dll")] public static partial int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, void* scan0, nint* bitmap);
    [LibraryImport("gdiplus.dll")] public static partial int GdipGetImageGraphicsContext(nint image, nint* graphics);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDisposeImage(nint image);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDeleteGraphics(nint graphics);
    [LibraryImport("gdiplus.dll")] public static partial int GdipCreateHICONFromBitmap(nint bitmap, nint* icon);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSaveImageToFile(nint image, char* fileName, Guid* encoder, void* parameters);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetCompositingMode(nint graphics, int mode);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetSmoothingMode(nint graphics, int mode);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetPixelOffsetMode(nint graphics, int mode);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetTextRenderingHint(nint graphics, int mode);
    [LibraryImport("gdiplus.dll")] public static partial int GdipGraphicsClear(nint graphics, uint color);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSaveGraphics(nint graphics, uint* state);
    [LibraryImport("gdiplus.dll")] public static partial int GdipRestoreGraphics(nint graphics, uint state);
    [LibraryImport("gdiplus.dll")] public static partial int GdipTranslateWorldTransform(nint graphics, float dx, float dy, int order);
    [LibraryImport("gdiplus.dll")] public static partial int GdipScaleWorldTransform(nint graphics, float sx, float sy, int order);
    [LibraryImport("gdiplus.dll")] public static partial int GdipRotateWorldTransform(nint graphics, float angle, int order);
    [LibraryImport("gdiplus.dll")] public static partial int GdipCreateSolidFill(uint color, nint* brush);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetSolidFillColor(nint brush, uint color);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDeleteBrush(nint brush);
    [LibraryImport("gdiplus.dll")] public static partial int GdipCreatePen1(uint color, float width, int unit, nint* pen);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetPenColor(nint pen, uint color);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetPenWidth(nint pen, float width);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetPenLineCap197819(nint pen, int startCap, int endCap, int dashCap);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDeletePen(nint pen);
    [LibraryImport("gdiplus.dll")] public static partial int GdipCreatePath(int fillMode, nint* path);
    [LibraryImport("gdiplus.dll")] public static partial int GdipResetPath(nint path);
    [LibraryImport("gdiplus.dll")] public static partial int GdipAddPathArc(nint path, float x, float y, float width, float height, float start, float sweep);
    [LibraryImport("gdiplus.dll")] public static partial int GdipClosePathFigure(nint path);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDeletePath(nint path);
    [LibraryImport("gdiplus.dll")] public static partial int GdipFillPath(nint graphics, nint brush, nint path);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDrawPath(nint graphics, nint pen, nint path);
    [LibraryImport("gdiplus.dll")] public static partial int GdipFillEllipse(nint graphics, nint brush, float x, float y, float width, float height);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDrawEllipse(nint graphics, nint pen, float x, float y, float width, float height);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDrawArc(nint graphics, nint pen, float x, float y, float width, float height, float start, float sweep);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDrawImageRectI(nint graphics, nint image, int x, int y, int width, int height);
    [LibraryImport("gdiplus.dll")] public static partial int GdipResetWorldTransform(nint graphics);
    [LibraryImport("gdiplus.dll")] public static partial int GdipAddPathEllipse(nint path, float x, float y, float width, float height);
    [LibraryImport("gdiplus.dll")] public static partial int GdipCreateLineBrushFromRect(RECTF* rect, uint color1, uint color2, int mode, int wrapMode, nint* brush);
    [LibraryImport("gdiplus.dll")] public static partial int GdipCreatePathGradientFromPath(nint path, nint* brush);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetPathGradientCenterColor(nint brush, uint color);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetPathGradientSurroundColorsWithCount(nint brush, uint* colors, int* count);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetPathGradientCenterPoint(nint brush, POINTF* point);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetPathGradientSigmaBlend(nint brush, float focus, float scale);
    [LibraryImport("gdiplus.dll")] public static partial int GdipFillRectangle(nint graphics, nint brush, float x, float y, float width, float height);
    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GdipCreateFontFamilyFromName(string name, nint collection, nint* family);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDeleteFontFamily(nint family);
    [LibraryImport("gdiplus.dll")] public static partial int GdipCreateFont(nint family, float size, int style, int unit, nint* font);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDeleteFont(nint font);
    [LibraryImport("gdiplus.dll")] public static partial int GdipStringFormatGetGenericTypographic(nint* format);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetStringFormatFlags(nint format, int flags);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetStringFormatAlign(nint format, int align);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetStringFormatLineAlign(nint format, int align);
    [LibraryImport("gdiplus.dll")] public static partial int GdipSetStringFormatTrimming(nint format, int trimming);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDeleteStringFormat(nint format);
    [LibraryImport("gdiplus.dll")] public static partial int GdipDrawString(nint graphics, char* text, int length, nint font, RECTF* layout, nint format, nint brush);
    [LibraryImport("gdiplus.dll")] public static partial int GdipMeasureString(nint graphics, char* text, int length, nint font, RECTF* layout, nint format, RECTF* bounds, int* codepoints, int* lines);
#endif
}
