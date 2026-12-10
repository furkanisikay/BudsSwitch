using Microsoft.Win32;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// The icon in the taskbar corner. Its shape shows the state at a glance: an outline while nothing
/// is connected, a solid outline when the earbuds are connected, filled while they play this PC's
/// audio, and a red dot when a battery is low. The tooltip has the details.
/// </summary>
internal sealed unsafe class Tray : IDisposable
{
    private const uint ICON_ID = 1;
    private const int TIP_CAPACITY = 128;

    private readonly nint _window;
    private readonly uint _callbackMessage;
    private nint _icon;
    private int _look = -1;
    private string _tip = "";

    /// <param name="window">Receives <paramref name="callbackMessage"/> when the icon is clicked.</param>
    public Tray(nint window, uint callbackMessage)
    {
        _window = window;
        _callbackMessage = callbackMessage;
    }

    /// <summary>Adds the icon; also called again when Explorer restarts and forgets it.</summary>
    public void Add(BudsStatus? status)
    {
        _look = -1;
        _tip = "";
        Update(status, add: true);
    }

    /// <summary>Brings icon and tooltip up to date. Only what actually changed is sent to the taskbar.</summary>
    public void Update(BudsStatus? status, bool add = false)
    {
        bool lightTaskbar = Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is not 0;
        // The same level at which the card's battery ring turns red.
        bool lowBattery = status is not null
            && (status.BatteryLeft < Scene.CRITICAL_BATTERY_PERCENT || status.BatteryRight < Scene.CRITICAL_BATTERY_PERCENT);
        bool charging = status?.Settings is { ChargingLeft: true } or { ChargingRight: true };
        int size = GetSystemMetrics(SM_CXSMICON);
        int look = (status is null ? 0 : 1) | (status?.OwnsAudio == true ? 2 : 0) | (lowBattery ? 4 : 0) | (lightTaskbar ? 8 : 0) | (charging ? 16 : 0) | (size << 5);
        string tip = Texts.Tooltip(status);
        if (!add && look == _look && tip == _tip) return;

        var data = new NOTIFYICONDATAW
        {
            Size = (uint)sizeof(NOTIFYICONDATAW), Window = _window, Id = ICON_ID,
            Flags = NIF_MESSAGE | NIF_TIP | NIF_SHOWTIP, CallbackMessage = _callbackMessage,
        };
        tip.AsSpan(0, Math.Min(tip.Length, TIP_CAPACITY - 1)).CopyTo(new Span<char>(data.Tip, TIP_CAPACITY));

        nint oldIcon = 0;
        if (look != _look)
        {
            using var canvas = new Canvas(size, size, 1);
            Scene.DrawTrayIcon(canvas, size, status is not null, status?.OwnsAudio == true, lowBattery, lightTaskbar, charging);
            oldIcon = _icon;
            _icon = canvas.ToIcon();
        }
        data.Icon = _icon;
        data.Flags |= NIF_ICON;

        if (add)
        {
            Shell_NotifyIconW(NIM_ADD, &data);
            data.Version = NOTIFYICON_VERSION_4;
            Shell_NotifyIconW(NIM_SETVERSION, &data);
        }
        else
        {
            Shell_NotifyIconW(NIM_MODIFY, &data);
        }
        if (oldIcon != 0) DestroyIcon(oldIcon);
        _look = look;
        _tip = tip;
    }

    /// <summary>The top center of the icon on screen, where its panel or menu belongs; the pointer's place if Windows does not say.</summary>
    public POINT Anchor()
    {
        var identifier = new NOTIFYICONIDENTIFIER { Size = (uint)sizeof(NOTIFYICONIDENTIFIER), Window = _window, Id = ICON_ID };
        RECT icon;
        if (Shell_NotifyIconGetRect(&identifier, &icon) == 0) return new POINT { X = (icon.Left + icon.Right) / 2, Y = icon.Top };
        POINT cursor;
        GetCursorPos(&cursor);
        return cursor;
    }

    public void Dispose()
    {
        var data = new NOTIFYICONDATAW { Size = (uint)sizeof(NOTIFYICONDATAW), Window = _window, Id = ICON_ID };
        Shell_NotifyIconW(NIM_DELETE, &data);
        if (_icon != 0) DestroyIcon(_icon);
        _icon = 0;
    }
}
