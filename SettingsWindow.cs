using System.Diagnostics;
using System.Runtime.InteropServices;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>What the settings window shows: the earbuds as they stand, and the page that is open.</summary>
/// <param name="Status">Null means no earbuds are connected.</param>
/// <param name="Page">A <see cref="BudsSetting"/> PAGE value.</param>
internal readonly record struct SettingsView(BudsStatus? Status, int Page);

/// <summary>
/// The window with the earbuds' settings: the earbuds on the left with the pages under them, the
/// open page on the right. It holds no value of its own. A click only asks; what is drawn is what
/// the watcher knows, and every movement runs from the state before a change to the state after
/// it, so what the earbuds answer, or their silence, is what moves the controls.
/// </summary>
internal sealed unsafe class SettingsWindow
{
    /// <summary>What a place in the window is.</summary>
    internal enum Part { Page, Noise, Setting, Find, Fit }

    /// <summary>One thing in the window that can be clicked or reached with the keyboard, in window units.</summary>
    /// <param name="Id">The page, the noise mode, or the setting's place in <see cref="BudsSetting.ALL"/>.</param>
    internal readonly record struct Control(Part Part, int Id, float X, float Y, float Width, float Height, bool Enabled = true);

    public const string WINDOW_CLASS = "BudsSwitchSettings";
    public const float WIDTH = 860, HEIGHT = 496;
    /// <summary>How long a value takes to reach its new place, and a page to come in.</summary>
    public const float MOVE_MS = 220;
    /// <summary>The first controls of every page are the pages themselves.</summary>
    public const int PAGE_COUNT = BudsSetting.PAGE_MORE;

    private const uint STYLE = WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
    // The mark that the earbuds took a setting stays this long, then fades; nothing moves after that.
    private const float TAKEN_SHOWN_MS = 600, TAKEN_FADE_MS = 400, SETTLED_MS = TAKEN_SHOWN_MS + TAKEN_FADE_MS + 100;
    // A wait shorter than this shows nothing: a mark that only flashes says nothing.
    private const float WAIT_SHOWS_AFTER_MS = 150, WAIT_FADE_MS = 150;
    private const float SHAKE_MS = 360, RING_MS = 1400, ENTER_RISE = 12;
    // By now a value has moved, a noise mode's picture has played and the shake has ended.
    private const float MOVED_MS = 420;
    private const float SIDE = 288, SIDE_PAD = 12, HERO_Y = 4, TABS_Y = 204, TAB_HEIGHT = 44;
    private const float CONTENT_X = SIDE + 16, CONTENT_WIDTH = WIDTH - SIDE - 32, CONTENT_Y = 16, INSET = 12;
    private const float ROW = 52, PLAIN_ROW = 40, GROUP_GAP = 9, HALF_GAP = 8;
    private const float TILE_HEIGHT = 96, TILE_GAP = 8;
    private const float SWITCH_LONG = 40, SWITCH_HIGH = 20, TRACK = 150, THUMB = 8, VALUE_NAME = 96, BUTTON_HEIGHT = 30;
    private const float DISABLED_OPACITY = 0.4f;
    private const nuint MOTION_TIMER = 50;
    private const uint FRAME_MS = 15, BUSY_FRAME_MS = 33;
    private const int CLOCK_WRAP_MS = 3_600_000;
    // "Headphone", "Volume", "Touch", "Phone" and "More" in Segoe Fluent Icons, in the pages' order.
    private static readonly string[] PAGE_GLYPHS = ["", "", "", "", ""];
    // "Warning", "CheckMark" and "ChevronDown" in Segoe Fluent Icons.
    private const string WARNING_GLYPH = "", CHECK_GLYPH = "", CHEVRON_GLYPH = "";

    private Canvas? _canvas;
    private SettingsView _from, _to;
    private long _changedAt;
    private float _scale = 1;
    private int _hot = -1, _focus = -1;
    private bool _trackingMouse, _byKeyboard, _motion;

    public nint Handle { get; }

    /// <summary>Raised when the window has been closed and must not be used again.</summary>
    public event Action? Closed;

    /// <summary>Raised with what a click asks for, as the panel's rows are: the action, the value picked and the setting.</summary>
    public event Action<PanelAction, int, int>? Chosen;

    public SettingsWindow(BudsStatus? status)
    {
        float scale = GetDpiForSystem() / 96f;
        RECT work;
        SystemParametersInfoW(SPI_GETWORKAREA, 0, &work, 0);
        var outer = new RECT { Right = (int)(WIDTH * scale), Bottom = (int)(HEIGHT * scale) };
        AdjustWindowRectEx(&outer, STYLE, 0, 0);
        // A screen too small for the window gets a smaller one; the content is drawn to fit whatever it gets.
        float fit = Math.Min(1, Math.Min((work.Right - work.Left) / (float)(outer.Right - outer.Left), (work.Bottom - work.Top) / (float)(outer.Bottom - outer.Top)));
        int width = (int)((outer.Right - outer.Left) * fit), height = (int)((outer.Bottom - outer.Top) * fit);
        Handle = CreateWindowExW(0, WINDOW_CLASS, Texts.EarbudSettings, STYLE,
            (work.Left + work.Right - width) / 2, (work.Top + work.Bottom - height) / 2, width, height, 0, 0, GetModuleHandleW(null), 0);
        if (Handle == 0) throw new InvalidOperationException($"could not create the settings window, error {Marshal.GetLastPInvokeError()}");
        MatchTitleBar();
        // The first page comes in the way a page does that was just picked.
        _from = new SettingsView(null, BudsSetting.PAGE_NOISE);
        _to = new SettingsView(status, BudsSetting.PAGE_NOISE);
        Move();
    }

    /// <summary>Brings the window to the front, also when it was minimized.</summary>
    public void Show()
    {
        ShowWindow(Handle, SW_SHOWNORMAL);
        SetForegroundWindow(Handle);
    }

    /// <summary>Shows what the watcher now knows; the controls move there from where they were.</summary>
    public void Refresh(BudsStatus? status) => Show(_to with { Status = status });

    /// <summary>Draws again without anything moving, for a new language.</summary>
    public void Redraw()
    {
        SetWindowTextW(Handle, Texts.EarbudSettings);
        InvalidateRect(Handle, null, 0);
    }

    /// <summary>The pages, then everything on the open page, each with its place.</summary>
    internal static List<Control> Lay(SettingsView view)
    {
        var controls = new List<Control>();
        for (int page = BudsSetting.PAGE_NOISE; page <= PAGE_COUNT; page++)
            controls.Add(new(Part.Page, page, SIDE_PAD, TABS_Y + (page - 1) * TAB_HEIGHT, SIDE - 2 * SIDE_PAD, TAB_HEIGHT));
        if (view.Status?.Settings is not { } known || !BudsSetting.Knows(known.Confirmed)) return controls;

        byte[] extended = known.Extended!;
        float y = CONTENT_Y;
        if (view.Page == BudsSetting.PAGE_NOISE)
        {
            float tile = (CONTENT_WIDTH - 2 * TILE_GAP) / 3;
            // The earbuds turn the noise control off themselves while one of them is out of the ear, unless set to keep it.
            bool needsBoth = !BudsSetting.KeepsNoiseWithOneEarbud(extended)
                && view.Status is { PlaceLeft: not null, PlaceRight: not null } and not { PlaceLeft: BudsProperties.PLACE_IN_EAR, PlaceRight: BudsProperties.PLACE_IN_EAR };
            for (int mode = 0; mode < 3; mode++)
                controls.Add(new(Part.Noise, mode, CONTENT_X + mode * (tile + TILE_GAP), y, tile, TILE_HEIGHT, mode == (int)NoiseControl.Off || !needsBoth));
            y += TILE_HEIGHT + GROUP_GAP;
        }
        bool second = false;
        for (int i = 0; i < BudsSetting.ALL.Length; i++)
        {
            BudsSetting setting = BudsSetting.ALL[i];
            if (setting.Page != view.Page) continue;
            if (setting.StartsGroup) y += GROUP_GAP;
            // A row keeps the room for its second line also while it has nothing to say there.
            float height = setting.Hint.Turkish is null && setting.Needs.Turkish is null ? PLAIN_ROW : ROW;
            bool usable = setting.Usable?.Invoke(extended) ?? true;
            if (setting.Half)
            {
                float half = (CONTENT_WIDTH - HALF_GAP) / 2;
                controls.Add(new(Part.Setting, i, CONTENT_X + (second ? half + HALF_GAP : 0), y, half, height, usable));
                if (second) y += height;
                second = !second;
            }
            else
            {
                controls.Add(new(Part.Setting, i, CONTENT_X, y, CONTENT_WIDTH, height, usable));
                y += height;
            }
        }
        if (view.Page == BudsSetting.PAGE_MORE)
        {
            bool both = view.Status is { PlaceLeft: BudsProperties.PLACE_IN_EAR, PlaceRight: BudsProperties.PLACE_IN_EAR };
            // The search sound is loud and never goes into an ear; one that is playing can always be stopped. The fit test plays into both ears.
            controls.Add(new(Part.Find, 0, CONTENT_X, y + GROUP_GAP, CONTENT_WIDTH, ROW, known.Finding || BudsWatcher.MayRing(view.Status)));
            controls.Add(new(Part.Fit, 0, CONTENT_X, y + GROUP_GAP + ROW, CONTENT_WIDTH, ROW, known.Fitting || both));
        }
        return controls;
    }

    /// <summary>What a click or a key on a control asks for, as the panel's rows do; null when it asks for nothing.</summary>
    /// <param name="pointerX">Where it was clicked, in window units; NaN when Enter or Space pressed it.</param>
    /// <param name="step">-1 or 1 when the Left or the Right key moves its value instead.</param>
    /// <returns>The action, the value picked and the setting. A page is <see cref="PanelAction.OpenPage"/> with the page as the setting.</returns>
    internal static (PanelAction Action, int Choice, int Id)? Asked(Canvas canvas, SettingsView view, Control control, float pointerX, int step = 0)
    {
        if (!control.Enabled) return null;
        switch (control.Part)
        {
            case Part.Page: return step == 0 && control.Id != view.Page ? (PanelAction.OpenPage, 0, control.Id) : null;
            case Part.Noise: return step == 0 && control.Id != (int?)view.Status!.Noise ? (PanelAction.Noise, control.Id, 0) : null;
            case Part.Find: return step == 0 ? (PanelAction.Find, 0, 0) : null;
            case Part.Fit: return step == 0 ? (PanelAction.FitTest, 0, 0) : null;
        }
        BudsSetting setting = BudsSetting.ALL[control.Id];
        byte[] extended = view.Status!.Settings!.Extended!;
        if (setting.Values?.Invoke(extended) is not { } values) return step == 0 ? (PanelAction.Setting, 0, control.Id) : null;

        int current = setting.Get(extended), picked = current;
        float right = control.X + control.Width - INSET;
        // A value that is picked from a menu is not stepped through: each step would be sent.
        if (step != 0) picked = setting.Shape == SettingShape.Menu ? current : current + step;
        else if (setting.Shape == SettingShape.Chips)
            picked = float.IsNaN(pointerX) ? (current + 1) % values.Length : Panel.ChoiceAt(Panel.ChoicePlaces(canvas, Names(values), right), pointerX);
        // A click on the track takes the nearest stop; no dragging, the stops are three to five.
        else if (setting.Shape == SettingShape.Slider && pointerX >= right - TRACK - THUMB)
            picked = (int)MathF.Round(Math.Clamp((pointerX - StopX(right, 0, values.Length)) / (StopX(right, 1, values.Length) - StopX(right, 0, values.Length)), 0, values.Length - 1));
        return picked >= 0 && picked < values.Length && picked != current ? (PanelAction.Setting, picked, control.Id) : null;
    }

    /// <summary>Draws the window as it is on the way from one view to the next; also used for the pictures in the README.</summary>
    /// <param name="ms">Milliseconds since <paramref name="to"/> replaced <paramref name="from"/>; <see cref="Scene.REST_TIME"/> gives the resting state.</param>
    /// <param name="clock">A running time in milliseconds, for what turns for as long as the earbuds are busy.</param>
    /// <param name="hot">The control under the pointer, or -1; so <paramref name="focus"/> for the keyboard.</param>
    public static void Draw(Canvas canvas, SettingsView from, SettingsView to, float ms, float clock, int hot, int focus, Look look, uint accent)
    {
        Palette palette = Palette.For(look);
        float moved = Scene.Decelerate(ms / MOVE_MS);
        // The earbuds stand on the lighter side, as on the panel; the page is the ground next to it.
        canvas.FillRect(0, 0, WIDTH, HEIGHT, palette.SurfaceBottom);
        canvas.FillRect(0, 0, SIDE, HEIGHT, palette.SurfaceTop);
        canvas.FillRect(SIDE, 0, 1, HEIGHT, palette.Track);
        List<Control> controls = Lay(to);
        DrawSide(canvas, from, to, moved, ms, clock, controls, hot, look, palette, accent);
        DrawPage(canvas, from, to, moved, ms, clock, controls, hot, look, palette, accent);
        if (focus >= 0 && focus < controls.Count)
        {
            Control at = controls[focus];
            canvas.StrokeRoundRect(at.X + 1, at.Y + 1, at.Width - 2, at.Height - 2, 7, 2, look == Look.Contrast ? palette.Hover : Scene.Readable(accent, palette));
        }
    }

    private static void DrawSide(Canvas canvas, SettingsView from, SettingsView to, float moved, float ms, float clock, List<Control> controls, int hot,
        Look look, Palette palette, uint accent)
    {
        uint state = canvas.Save();
        canvas.Translate(SIDE / 2 - Scene.MARGIN - Panel.WIDTH / 2, HERO_Y - Scene.MARGIN);
        Panel.DrawEarbuds(canvas, to.Status, noiseBelow: true, palette, accent);
        canvas.Restore(state);

        uint tone = Scene.Readable(accent, palette);
        if (to.Status?.Settings is { } known)
        {
            float offset = known.CaseBattery is null ? Panel.BUD_OFFSET : Panel.BUD_OFFSET_AROUND_CASE, budY = HERO_Y + Panel.BUD_Y;
            for (int side = 0; side < 2; side++)
            {
                float budX = SIDE / 2 + (side == 0 ? -offset : offset);
                // The search sound: rings leave each earbud for as long as it plays.
                for (int ring = 0; ring < 2 && known.Finding; ring++)
                {
                    float phase = (clock / RING_MS + ring * 0.5f) % 1;
                    canvas.StrokeCircle(budX, budY, 24 + 12 * phase, 2, Scene.Fade(tone, 1 - phase));
                }
                // The fit test: an arc goes round each earbud while it measures, then its result stays on it.
                if (known.Fitting) canvas.Arc(budX, budY, 36, clock * 0.36f % 360, 100, 2.5f, tone);
                else if (known.Fit is { } fit && (side == 0 ? fit.Left : fit.Right) is BudsSettings.FIT_GOOD or BudsSettings.FIT_LOOSE)
                    DrawFit(canvas, budX + (side == 0 ? -1 : 1) * 22, budY - 22, (side == 0 ? fit.Left : fit.Right) == BudsSettings.FIT_GOOD, palette);
            }
        }

        // The mark of the open page slides to the page that was picked.
        float at = from.Page + (to.Page - from.Page) * moved;
        Mark(canvas, SIDE_PAD, TABS_Y + (at - 1) * TAB_HEIGHT + 2, SIDE - 2 * SIDE_PAD, TAB_HEIGHT - 4, 8, look, palette, accent);
        for (int i = 0; i < PAGE_COUNT; i++)
        {
            Control tab = controls[i];
            bool open = tab.Id == to.Page;
            if (i == hot && !open) Hover(canvas, tab, look, palette);
            canvas.Text(PAGE_GLYPHS[i], canvas.IconFont(16), tab.X + 10, tab.Y, 28, tab.Height, open ? tone : palette.Secondary, Canvas.ALIGN_CENTER);
            canvas.Text(Texts.PageTitle(tab.Id), canvas.Font(14, semibold: open), tab.X + 48, tab.Y, tab.Width - 58, tab.Height, palette.Text);
        }

        if (to.Status?.Settings is not { Unanswered: true }) return;
        // It arrives with a short shake, the way a refusal does. What the earbuds did with the setting, their next status message tells.
        float shake = from.Status?.Settings is { Unanswered: true } ? 0 : MathF.Sin(ms / 28) * 5 * (1 - Math.Clamp(ms / SHAKE_MS, 0, 1));
        canvas.Text(WARNING_GLYPH, canvas.IconFont(16), SIDE_PAD + 10 + shake, HEIGHT - 48, 28, 32, palette.Low, Canvas.ALIGN_CENTER);
        canvas.Text(Texts.NoAnswer, canvas.Font(13, semibold: false), SIDE_PAD + 48 + shake, HEIGHT - 48, SIDE - SIDE_PAD - 60, 32, palette.Text);
    }

    private static void DrawPage(Canvas canvas, SettingsView from, SettingsView to, float moved, float ms, float clock, List<Control> controls, int hot,
        Look look, Palette palette, uint accent)
    {
        if (to.Status?.Settings is not { } known || !BudsSetting.Knows(known.Confirmed))
        {
            // Without earbuds the side says so, and how to connect them.
            string why = to.Status is null ? "" : to.Status.Settings is null ? Texts.SettingsUnread
                : to.Status.Settings.Confirmed is null ? Texts.SettingsAwaited : Texts.SettingsUnknown;
            canvas.Text(why, canvas.Font(14, semibold: false), CONTENT_X, 0, CONTENT_WIDTH, HEIGHT, palette.Secondary, Canvas.ALIGN_CENTER);
            return;
        }

        // Values move only on a page that was already there; a page that was just picked comes in whole.
        BudsStatus? before = from.Page == to.Page && BudsSetting.Knows(from.Status?.Settings?.Confirmed) ? from.Status : null;
        float entered = before is null ? moved : 1;
        uint state = canvas.Save();
        canvas.Translate(0, (1 - entered) * ENTER_RISE * (to.Page < from.Page ? -1 : 1));
        if (to.Page == BudsSetting.PAGE_NOISE) DrawNoise(canvas, before, to.Status, moved, ms, clock, controls, hot, look, palette, accent);
        for (int i = PAGE_COUNT; i < controls.Count; i++)
        {
            Control control = controls[i];
            if (control.Part == Part.Noise) continue;
            if (control.Part == Part.Find || (control.Part == Part.Setting && BudsSetting.ALL[control.Id].StartsGroup))
                canvas.FillRect(CONTENT_X + INSET, control.Y - GROUP_GAP / 2 - 0.5f, CONTENT_WIDTH - 2 * INSET, 1, palette.Track);
            if (control.Part == Part.Setting) DrawSetting(canvas, control, known, before?.Settings, moved, ms, clock, i == hot, look, palette, accent);
            else DrawAction(canvas, control, known, i == hot, look, palette, accent);
        }
        canvas.Restore(state);
        // A page comes out of the ground instead of standing there at once.
        if (entered < 1) canvas.FillRect(SIDE + 1, 0, WIDTH - SIDE - 1, HEIGHT, Scene.Fade(palette.SurfaceBottom | 0xFF000000, 1 - entered));
    }

    /// <summary>The three noise modes as pictures. The mark follows what the earbuds report; the mode asked for only waits.</summary>
    /// <param name="before">The earbuds before the last change; null when the page was not there then.</param>
    private static void DrawNoise(Canvas canvas, BudsStatus? before, BudsStatus status, float moved, float ms, float clock, List<Control> controls, int hot,
        Look look, Palette palette, uint accent)
    {
        NoiseControl? now = status.Noise, then = before is null ? now : before.Noise ?? now;
        Control first = controls[PAGE_COUNT];
        // Adaptive has no picture here; the mark is away while it is on and comes back in place.
        if (then == NoiseControl.Adaptive) then = now;
        if (now is { } mode and not NoiseControl.Adaptive)
            Mark(canvas, first.X + ((int)then! + ((int)mode - (int)then!) * moved) * (first.Width + TILE_GAP), first.Y, first.Width, first.Height, 10, look, palette, accent);
        int asked = Array.FindLast(status.Settings!.Pending, sent => sent.Message == BudsSetting.SET_NOISE) is { Payload: [byte value] } ? value : -1;
        for (int i = 0; i < 3; i++)
        {
            Control tile = controls[PAGE_COUNT + i];
            var kind = (NoiseControl)i;
            bool chosen = now == kind;
            // High contrast has no fainter look; there the pointer does not mark the mode that cannot be taken.
            float opacity = tile.Enabled || chosen || look == Look.Contrast ? 1 : DISABLED_OPACITY;
            if (PAGE_COUNT + i == hot && !chosen && tile.Enabled) Hover(canvas, tile, look, palette);
            DrawNoisePicture(canvas, tile.X + tile.Width / 2, tile.Y + 36, kind, chosen ? Scene.Readable(accent, palette) : Scene.Fade(palette.Secondary, opacity),
                chosen && then != now ? ms : Scene.REST_TIME, palette);
            canvas.Text(Texts.NoiseNames[i], canvas.Font(13, semibold: chosen), tile.X, tile.Y + 66, tile.Width, 20, Scene.Fade(palette.Text, opacity), Canvas.ALIGN_CENTER);
            // The mode asked for waits with a ring around its picture until the earbuds report it.
            if (!chosen && asked == SettingsChannel.NoiseValue(kind)) DrawWaiting(canvas, tile.X + tile.Width / 2, tile.Y + 36, ms, clock, palette, radius: 31);
        }
    }

    /// <summary>
    /// A dot for the ear with the sound around it as waves. Ambient sound lets them in, the outermost
    /// first; noise cancelling closes a ring around the ear and leaves them outside; off just leaves them.
    /// </summary>
    /// <param name="ms">Milliseconds since this mode was reported; the picture plays once.</param>
    private static void DrawNoisePicture(Canvas canvas, float centerX, float centerY, NoiseControl kind, uint tone, float ms, Palette palette)
    {
        uint faint = Scene.Fade(palette.Secondary, 0.3f);
        canvas.FillCircle(centerX, centerY, 5, kind == NoiseControl.Off ? palette.Secondary : tone);
        for (int wave = 0; wave < 3; wave++)
        {
            float radius = 13 + wave * 7;
            uint color = kind == NoiseControl.Ambient ? Scene.Fade(tone, Math.Clamp((ms - (2 - wave) * 90) / 180, 0, 1)) : 0;
            if (kind == NoiseControl.NoiseCancelling && wave == 0) continue;
            foreach (float start in (ReadOnlySpan<float>)[-38, 142])
            {
                canvas.Arc(centerX, centerY, radius, start, 76, 2, faint);
                if (color >> 24 != 0) canvas.Arc(centerX, centerY, radius, start, 76, 2, color);
            }
        }
        if (kind == NoiseControl.NoiseCancelling) canvas.Arc(centerX, centerY, 12, -90, 360 * Math.Clamp(ms / 320, 0, 1), 2.5f, tone);
    }

    private static void DrawSetting(Canvas canvas, Control control, BudsSettings known, BudsSettings? before, float moved, float ms, float clock, bool hot,
        Look look, Palette palette, uint accent)
    {
        BudsSetting setting = BudsSetting.ALL[control.Id];
        byte[] extended = known.Extended!;
        // High contrast has no fainter text; there the line under the name says what the setting needs.
        float opacity = control.Enabled || look == Look.Contrast ? 1 : DISABLED_OPACITY;
        uint ink = Scene.Fade(palette.Text, opacity), quiet = Scene.Fade(palette.Secondary, opacity), fill = Scene.Fade(Scene.Readable(accent, palette), opacity);
        int value = setting.Get(extended), was = before is null ? value : setting.Get(before.Extended!);
        float shown = was + (value - was) * moved;
        float left = control.X + INSET, right = control.X + control.Width - INSET, mid = control.Y + control.Height / 2, valueLeft;
        Words[]? values = setting.Values?.Invoke(extended);
        nint small = canvas.Font(13, semibold: false);
        if (values is null)
        {
            if (hot && control.Enabled) Hover(canvas, control, look, palette);
            DrawSwitch(canvas, valueLeft = right - SWITCH_LONG, mid - SWITCH_HIGH / 2, Math.Clamp(shown, 0, 1), palette, fill, opacity);
        }
        else if (setting.Shape == SettingShape.Chips)
        {
            string[] names = Names(values);
            (float X, float Width)[] places = Panel.ChoicePlaces(canvas, names, right);
            float y = mid - Panel.CHOICE_HEIGHT / 2;
            canvas.StrokeRoundRect((valueLeft = places[0].X) + 0.5f, y + 0.5f, right - valueLeft - 1, Panel.CHOICE_HEIGHT - 1, 6, 1, quiet);
            // The filled one slides from the value it was to the value it is, taking each one's width on the way.
            int low = Math.Clamp((int)MathF.Floor(shown), 0, places.Length - 1), high = Math.Min(low + 1, places.Length - 1);
            float part = Math.Clamp(shown - low, 0, 1);
            if (value >= 0)
                canvas.FillRoundRect(places[low].X + (places[high].X - places[low].X) * part + 2, y + 2,
                    places[low].Width + (places[high].Width - places[low].Width) * part - 4, Panel.CHOICE_HEIGHT - 4, 4, fill);
            for (int i = 0; i < names.Length; i++)
                canvas.Text(names[i], small, places[i].X, y, places[i].Width, Panel.CHOICE_HEIGHT, value >= 0 && i == (int)MathF.Round(shown) ? OnFill(fill) : quiet, Canvas.ALIGN_CENTER);
        }
        else if (setting.Shape == SettingShape.Slider)
        {
            canvas.FillRoundRect(right - TRACK, mid - 2, TRACK, 4, 2, Scene.Fade(palette.Track, opacity));
            for (int i = 0; i < values.Length; i++) canvas.FillCircle(StopX(right, i, values.Length), mid, 2, quiet);
            valueLeft = right - TRACK - INSET - VALUE_NAME;
            if (value >= 0 && value < values.Length)
            {
                float x = StopX(right, 0, values.Length) + shown * (StopX(right, 1, values.Length) - StopX(right, 0, values.Length));
                // Ringed in the ground's color, so the stops do not touch it.
                canvas.FillCircle(x, mid, THUMB + 2, palette.SurfaceBottom | 0xFF000000);
                canvas.FillCircle(x, mid, THUMB, fill);
                canvas.Text(values[value].ToString(), small, valueLeft, mid - 10, VALUE_NAME, 20, quiet, Canvas.ALIGN_FAR);
            }
        }
        else
        {
            string text = value >= 0 && value < values.Length ? values[value].ToString() : "–";
            float width = MathF.Ceiling(canvas.Measure(text, small)) + 40;
            canvas.StrokeRoundRect((valueLeft = right - width) + 0.5f, mid - BUTTON_HEIGHT / 2 + 0.5f, width - 1, BUTTON_HEIGHT - 1, 6, 1, quiet);
            canvas.Text(text, small, valueLeft + 12, mid - BUTTON_HEIGHT / 2, width - 36, BUTTON_HEIGHT, ink);
            canvas.Text(CHEVRON_GLYPH, canvas.IconFont(10), right - 28, mid - BUTTON_HEIGHT / 2, 24, BUTTON_HEIGHT, quiet, Canvas.ALIGN_CENTER);
        }

        // Next to the value: it waits for the earbuds' answer, or they just took it.
        if (setting.IsWaiting(known)) DrawWaiting(canvas, valueLeft - 14, mid, before is not null && setting.IsWaiting(before) ? Scene.REST_TIME : ms, clock, palette);
        else if (before is not null && setting.IsWaiting(before) && value == was)
            canvas.Text(CHECK_GLYPH, canvas.IconFont(12), valueLeft - 24, mid - 10, 20, 20,
                Scene.Fade(palette.Good, 1 - Math.Clamp((ms - TAKEN_SHOWN_MS) / TAKEN_FADE_MS, 0, 1)), Canvas.ALIGN_CENTER);

        if (setting.Taps != 0)
        {
            // The gesture as a picture: a dot for each tap, a bar for a touch that is held.
            const float BOX = 22, DOT = 3, PITCH = 8;
            if (setting.Taps == BudsSetting.HELD) canvas.FillRoundRect(left + 2, mid - DOT, BOX - 4, 2 * DOT, DOT, quiet);
            else for (int tap = 0; tap < setting.Taps; tap++) canvas.FillCircle(left + BOX / 2 + (tap - (setting.Taps - 1) / 2f) * PITCH, mid, DOT, quiet);
            left += BOX + 6;
        }
        Words line = setting.Line(extended);
        float room = valueLeft - 24 - left;
        if (line.Turkish is null)
        {
            canvas.Text(setting.Label.ToString(), canvas.Font(14, semibold: false), left, control.Y, room, control.Height, ink);
            return;
        }
        canvas.Text(setting.Label.ToString(), canvas.Font(14, semibold: false), left, mid - 21, room, 20, ink);
        canvas.Text(line.ToString(), canvas.Font(12, semibold: false), left, mid, room, 18, quiet);
    }

    /// <summary>The search sound and the fit test: a line that says where each stands, and the button that starts or stops it.</summary>
    private static void DrawAction(Canvas canvas, Control control, BudsSettings known, bool hot, Look look, Palette palette, uint accent)
    {
        bool find = control.Part == Part.Find, running = find ? known.Finding : known.Fitting;
        string line = find ? (running ? Texts.Ringing : !control.Enabled ? Texts.NotWhileWorn : Texts.FindHint)
            : running ? Texts.Measuring : !control.Enabled ? Texts.WearBoth : known.Fit is { } fit ? Texts.Fit(fit) : Texts.FitHint;
        string button = running ? Texts.Stop : find ? Texts.Play : Texts.Start;
        float opacity = control.Enabled || look == Look.Contrast ? 1 : DISABLED_OPACITY;
        float left = control.X + INSET, right = control.X + control.Width - INSET, mid = control.Y + control.Height / 2;
        if (hot && control.Enabled) Hover(canvas, control, look, palette);
        nint font = canvas.Font(13, semibold: true);
        float width = Math.Max(76, MathF.Ceiling(canvas.Measure(button, font)) + 28), x = right - width, y = mid - BUTTON_HEIGHT / 2;
        uint fill = Scene.Readable(accent, palette);
        // Filled while it starts something; the one that stops, and the one that cannot start, are only outlined.
        if (running || !control.Enabled) canvas.StrokeRoundRect(x + 0.5f, y + 0.5f, width - 1, BUTTON_HEIGHT - 1, BUTTON_HEIGHT / 2, 1, Scene.Fade(palette.Secondary, opacity));
        else canvas.FillRoundRect(x, y, width, BUTTON_HEIGHT, BUTTON_HEIGHT / 2, fill);
        canvas.Text(button, font, x, y, width, BUTTON_HEIGHT, running || !control.Enabled ? Scene.Fade(palette.Text, opacity) : OnFill(fill), Canvas.ALIGN_CENTER);
        canvas.Text(find ? Texts.FindEarbuds : Texts.FitTest, canvas.Font(14, semibold: false), left, mid - 21, x - 16 - left, 20, Scene.Fade(palette.Text, opacity));
        canvas.Text(line, canvas.Font(12, semibold: false), left, mid, x - 16 - left, 18, palette.Secondary);
    }

    /// <summary>A switch on its way: where the knob sits tells its state, the color only repeats it.</summary>
    /// <param name="on">0 for off, 1 for on, between them while it moves.</param>
    private static void DrawSwitch(Canvas canvas, float x, float y, float on, Palette palette, uint fill, float opacity)
    {
        canvas.StrokeRoundRect(x + 0.5f, y + 0.5f, SWITCH_LONG - 1, SWITCH_HIGH - 1, SWITCH_HIGH / 2, 1, Scene.Fade(palette.Secondary, (1 - on) * opacity));
        canvas.FillRoundRect(x, y, SWITCH_LONG, SWITCH_HIGH, SWITCH_HIGH / 2, Scene.Fade(fill, on));
        canvas.FillCircle(x + SWITCH_HIGH / 2 + on * (SWITCH_LONG - SWITCH_HIGH), y + SWITCH_HIGH / 2, 5 + on,
            on > 0.5f ? OnFill(fill) : Scene.Fade(palette.Secondary, opacity));
    }

    /// <summary>An open ring that turns while a setting waits for the earbuds' answer.</summary>
    private static void DrawWaiting(Canvas canvas, float centerX, float centerY, float ms, float clock, Palette palette, float radius = 6) =>
        canvas.Arc(centerX, centerY, radius, clock * 0.6f % 360, radius > 6 ? 90 : 260, 1.5f, Scene.Fade(palette.Secondary, Math.Clamp((ms - WAIT_SHOWS_AFTER_MS) / WAIT_FADE_MS, 0, 1)));

    /// <summary>A fit test's result on its earbud: a check on green, or a warning sign; the words are on the page.</summary>
    private static void DrawFit(Canvas canvas, float centerX, float centerY, bool good, Palette palette)
    {
        const float RADIUS = 9;
        uint color = good ? palette.Good : palette.Low;
        canvas.FillCircle(centerX, centerY, RADIUS + 2, palette.SurfaceTop);
        canvas.FillCircle(centerX, centerY, RADIUS, color);
        canvas.Text(good ? CHECK_GLYPH : "!", good ? canvas.IconFont(10) : canvas.Font(13, semibold: true), centerX - RADIUS, centerY - RADIUS, RADIUS * 2, RADIUS * 2,
            Scene.Contrast(color, 0xFFFFFFFF) >= 3 ? 0xFFFFFFFF : 0xFF000000, Canvas.ALIGN_CENTER);
    }

    /// <summary>What is chosen: tinted in the accent color, or outlined where a contrast theme allows no tint.</summary>
    private static void Mark(Canvas canvas, float x, float y, float width, float height, float radius, Look look, Palette palette, uint accent)
    {
        if (look == Look.Contrast) canvas.StrokeRoundRect(x + 1, y + 1, width - 2, height - 2, radius, 2, palette.Hover);
        else canvas.FillRoundRect(x, y, width, height, radius, Scene.Fade(accent, palette.Tint));
    }

    private static void Hover(Canvas canvas, Control control, Look look, Palette palette)
    {
        if (look == Look.Contrast) canvas.StrokeRoundRect(control.X + 1, control.Y + 2, control.Width - 2, control.Height - 4, 7, 1, palette.Hover);
        else canvas.FillRoundRect(control.X, control.Y + 1, control.Width, control.Height - 2, 7, palette.Hover);
    }

    private static uint OnFill(uint fill) => Scene.Contrast(fill | 0xFF000000, 0xFFFFFFFF) >= 4.5f ? 0xFFFFFFFF : 0xFF000000;

    private static string[] Names(Words[] values) => [.. values.Select(value => value.ToString())];

    /// <summary>Where a slider's stop sits; the first and the last leave room for the thumb.</summary>
    /// <param name="right">Where the track ends.</param>
    private static float StopX(float right, int stop, int stops) => right - TRACK + THUMB + stop * (TRACK - 2 * THUMB) / (stops - 1);

    /// <summary>Handles the window's messages.</summary>
    public nint WindowProc(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_PAINT:
                Paint();
                return 0;
            // Every pixel is painted anyway; erasing first would only flicker.
            case WM_ERASEBKGND:
                return 1;
            case WM_MOUSEMOVE:
                if (!_trackingMouse)
                {
                    var tracking = new TRACKMOUSEEVENT { Size = (uint)sizeof(TRACKMOUSEEVENT), Flags = TME_LEAVE, Window = Handle };
                    _trackingMouse = TrackMouseEvent(&tracking) != 0;
                }
                Heat(ControlAt((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)));
                return 0;
            case WM_MOUSELEAVE:
                _trackingMouse = false;
                Heat(-1);
                return 0;
            case WM_LBUTTONUP:
                Press(ControlAt((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)), (short)(lParam & 0xFFFF) / _scale);
                return 0;
            case WM_KEYDOWN:
                OnKey((int)wParam);
                return 0;
            case WM_TIMER when (nuint)wParam == MOTION_TIMER:
                // Only an answer leaves a mark that outlasts the movement.
                if (Stopwatch.GetElapsedTime(_changedAt).TotalMilliseconds > (_from.Status?.Settings is { Pending.Length: > 0 } ? SETTLED_MS : MOVED_MS))
                {
                    // Nothing turns once the last change has settled and the earbuds are not busy; what turns while they are needs fewer frames.
                    if (_to.Status?.Settings is not ({ Finding: true } or { Fitting: true } or { Pending.Length: > 0 })) KillTimer(Handle, MOTION_TIMER);
                    else SetTimer(Handle, MOTION_TIMER, BUSY_FRAME_MS, 0);
                }
                InvalidateRect(Handle, null, 0);
                return 0;
            // Windows may have changed between light and dark.
            case WM_SETTINGCHANGE:
                MatchTitleBar();
                InvalidateRect(Handle, null, 0);
                return 0;
            case WM_DESTROY:
                KillTimer(Handle, MOTION_TIMER);
                _canvas?.Dispose();
                _canvas = null;
                Closed?.Invoke();
                SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
                return 0;
            default:
                return DefWindowProcW(Handle, message, wParam, lParam);
        }
    }

    private void MatchTitleBar()
    {
        int dark = Palette.CurrentLook() == Look.Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));
    }

    private void Show(SettingsView next)
    {
        if (next == _to) return;
        (_from, _to) = (_to, next);
        Move();
    }

    /// <summary>Starts the movement to <see cref="_to"/>; with animations turned off in Windows it is there at once.</summary>
    private void Move()
    {
        int enabled = 1;
        SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &enabled, 0);
        _motion = enabled != 0;
        _changedAt = Stopwatch.GetTimestamp();
        if (_motion) SetTimer(Handle, MOTION_TIMER, FRAME_MS, 0);
        InvalidateRect(Handle, null, 0);
    }

    private void Paint()
    {
        PAINTSTRUCT paint;
        nint dc = BeginPaint(Handle, &paint);
        RECT client;
        GetClientRect(Handle, &client);
        if (client.Right > 0 && client.Bottom > 0)
        {
            if (_canvas is null || _canvas.Width != client.Right || _canvas.Height != client.Bottom)
            {
                _canvas?.Dispose();
                _scale = Math.Min(client.Right / WIDTH, client.Bottom / HEIGHT);
                _canvas = new Canvas(client.Right, client.Bottom, _scale);
            }
            Look look = Palette.CurrentLook();
            Draw(_canvas, _from, _to, _motion ? (float)Stopwatch.GetElapsedTime(_changedAt).TotalMilliseconds : Scene.REST_TIME,
                _motion ? Environment.TickCount64 % CLOCK_WRAP_MS : 0, _hot, _byKeyboard ? _focus : -1, look, Palette.Accent(look));
            BitBlt(dc, 0, 0, client.Right, client.Bottom, _canvas.Dc, 0, 0, SRCCOPY);
        }
        EndPaint(Handle, &paint);
    }

    /// <summary>The control at a point of the window, in pixels; -1 when there is none.</summary>
    private int ControlAt(int x, int y)
    {
        float unitX = x / _scale, unitY = y / _scale;
        return Lay(_to).FindIndex(at => unitX >= at.X && unitX < at.X + at.Width && unitY >= at.Y && unitY < at.Y + at.Height);
    }

    private void Heat(int control)
    {
        if (control == _hot && !_byKeyboard) return;
        (_hot, _byKeyboard) = (control, false);
        InvalidateRect(Handle, null, 0);
    }

    private void OnKey(int key)
    {
        List<Control> controls = Lay(_to);
        _focus = Math.Min(_focus, controls.Count - 1);
        switch (key)
        {
            case VK_ESCAPE:
                DestroyWindow(Handle);
                return;
            case VK_TAB or VK_DOWN or VK_UP:
                int step = key == VK_UP || (key == VK_TAB && GetKeyState(VK_SHIFT) < 0) ? -1 : 1;
                // Past what does nothing right now; the pages always do something.
                do _focus = _focus < 0 ? (step > 0 ? 0 : controls.Count - 1) : (_focus + step + controls.Count) % controls.Count;
                while (!controls[_focus].Enabled);
                _byKeyboard = true;
                InvalidateRect(Handle, null, 0);
                return;
            case VK_LEFT or VK_RIGHT:
                Press(_focus, float.NaN, key == VK_RIGHT ? 1 : -1);
                return;
            case VK_RETURN or VK_SPACE:
                Press(_focus, float.NaN);
                return;
        }
    }

    /// <param name="pointerX">Where the control was clicked, in window units; NaN when the keyboard pressed it.</param>
    /// <param name="step">-1 or 1 when the Left or the Right key moves its value instead.</param>
    private void Press(int index, float pointerX, int step = 0)
    {
        List<Control> controls = Lay(_to);
        if (index < 0 || index >= controls.Count || _canvas is null) return;
        Control control = controls[index];
        (PanelAction Action, int Choice, int Id)? asked = Asked(_canvas, _to, control, pointerX, step);
        // A list too long to lie open is picked from a menu, which a screen reader can read too.
        if (step == 0 && control is { Part: Part.Setting, Enabled: true } && BudsSetting.ALL[control.Id] is { Shape: SettingShape.Menu, Values: { } list } setting)
        {
            byte[] extended = _to.Status!.Settings!.Extended!;
            Words[] values = list(extended);
            int current = setting.Get(extended);
            nint menu = CreatePopupMenu();
            for (int i = 0; i < values.Length; i++) AppendMenuW(menu, MF_STRING | (i == current ? MF_CHECKED : 0), (nuint)(i + 1), values[i].ToString());
            var under = new POINT { X = (int)((control.X + control.Width - INSET) * _scale), Y = (int)((control.Y + control.Height / 2 + BUTTON_HEIGHT / 2 + 2) * _scale) };
            ClientToScreen(Handle, &under);
            int picked = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTALIGN, under.X, under.Y, Handle, 0) - 1;
            DestroyMenu(menu);
            asked = picked >= 0 && picked != current ? (PanelAction.Setting, picked, control.Id) : null;
        }
        if (asked is not { } wanted) return;
        if (wanted.Action == PanelAction.OpenPage) Show(_to with { Page = wanted.Id });
        else Chosen?.Invoke(wanted.Action, wanted.Choice, wanted.Id);
    }
}
