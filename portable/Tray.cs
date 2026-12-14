using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// The icon in the system's tray or menu bar, with the same shapes as on Windows. A click opens the
/// panel where the system tells the app about clicks (Windows and some Linux desktops); everywhere
/// the icon also carries a native menu with the panel's rows, which is all a click shows on macOS.
/// </summary>
internal sealed unsafe class Tray : IDisposable
{
    // Drawn larger than any tray shows it, so that it stays sharp on a dense screen; the system scales it down.
    private const int ICON_PIXELS = 44;

    private readonly nint _window;
    private readonly uint _callbackMessage;
    private TrayIcon? _icon;
    private NativeMenu? _native;
    private BudsStatus? _status;
    private int _look = -1;
    private string _tip = "", _menu = "";

    /// <param name="window">Receives <paramref name="callbackMessage"/> when the icon is clicked.</param>
    public Tray(nint window, uint callbackMessage)
    {
        _window = window;
        _callbackMessage = callbackMessage;
    }

    public void Add(BudsStatus? status)
    {
        _look = -1;
        _tip = _menu = "";
        Update(status, add: true);
    }

    /// <summary>Brings icon, tooltip and menu up to date. Only what actually changed is handed to the system.</summary>
    public void Update(BudsStatus? status, bool add = false)
    {
        _status = status;
        if (_icon is null)
        {
            // One menu object for the icon's whole life, refilled when it changes: macOS refuses a second
            // one ("The menu being updated does not match") and the program died of it at its first start there.
            _native = new NativeMenu();
            _icon = new TrayIcon { IsVisible = true, Menu = _native };
            _icon.Clicked += (_, _) => PostMessageW(_window, _callbackMessage, 0, (nint)NIN_SELECT);
            TrayIcon.SetIcons(Application.Current!, [_icon]);
        }

        // ponytail: the bar's own colour is not known here; the app's light or dark setting stands in for it.
        bool lightBar = AppsUseLightTheme();
        bool lowBattery = status is not null
            && (status.BatteryLeft < Scene.CRITICAL_BATTERY_PERCENT || status.BatteryRight < Scene.CRITICAL_BATTERY_PERCENT);
        bool charging = status?.Settings is { ChargingLeft: true } or { ChargingRight: true };
        int look = (status is null ? 0 : 1) | (status?.OwnsAudio == true ? 2 : 0) | (lowBattery ? 4 : 0) | (lightBar ? 8 : 0) | (charging ? 16 : 0);
        if (look != _look)
        {
            using var canvas = new Canvas(ICON_PIXELS, ICON_PIXELS, 1);
            Scene.DrawTrayIcon(canvas, ICON_PIXELS, status is not null, status?.OwnsAudio == true, lowBattery, lightBar, charging);
            using var bitmap = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, canvas.Pixels, new PixelSize(ICON_PIXELS, ICON_PIXELS), new Vector(96, 96), ICON_PIXELS * 4);
            _icon.Icon = new WindowIcon(bitmap);
            _look = look;
        }

        string tip = Texts.Tooltip(status);
        if (tip != _tip) _icon.ToolTipText = _tip = tip;

        nint menu = Program.BuildMenu();
        string described = Describe(menu);
        if (described != _menu)
        {
            _native!.Items.Clear();
            var open = new NativeMenuItem(Texts.OpenPanel);
            open.Click += (_, _) => Program.TogglePanel();
            _native.Add(open);
            _native.Add(new NativeMenuItemSeparator());
            Fill(_native, menu);
            _menu = described;
        }
        DestroyMenu(menu);
    }

    /// <summary>Where the panel belongs: the tray icon was just clicked, so the pointer is on it.</summary>
    public POINT Anchor()
    {
        POINT cursor;
        GetCursorPos(&cursor);
        return cursor;
    }

    public void Dispose()
    {
        if (_icon is null) return;
        _icon.IsVisible = false;
        _icon.Dispose();
        _icon = null;
        _native = null;
    }

    /// <summary>A menu's items in one text, to tell whether the menu the system shows is still right.</summary>
    private static string Describe(nint menu) => string.Join('\n', MenuItems(menu).Select(item =>
        (item.Flags & MF_POPUP) != 0 ? $"{item.Text}>{Describe((nint)item.Id)}<" : $"{item.Flags}|{item.Id}|{item.Text}"));

    private void Fill(NativeMenu native, nint menu)
    {
        foreach ((uint flags, nuint id, string? text) in MenuItems(menu))
        {
            if ((flags & MF_SEPARATOR) != 0)
            {
                native.Add(new NativeMenuItemSeparator());
                continue;
            }
            var item = new NativeMenuItem(text ?? "") { IsEnabled = (flags & MF_GRAYED) == 0 };
            if ((flags & MF_POPUP) != 0)
            {
                item.Menu = new NativeMenu();
                Fill(item.Menu, (nint)id);
            }
            else
            {
                if ((flags & MF_CHECKED) != 0) (item.ToggleType, item.IsChecked) = (MenuItemToggleType.CheckBox, true);
                int picked = (int)id;
                if (picked != 0)
                    item.Click += (_, _) =>
                    {
                        Program.DoMenuItem(picked);
                        // Not every row changes the earbuds' state, which is what brings the menu up to date otherwise.
                        Update(_status);
                    };
            }
            native.Add(item);
        }
    }
}
