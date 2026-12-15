namespace BudsSwitch;

/// <summary>Which card is on screen.</summary>
internal enum CardKind
{
    /// <summary>The earbuds connected to this PC: both earbuds with their battery levels.</summary>
    Connected,
    /// <summary>The earbuds' audio moved to this PC: a compact pill.</summary>
    Switched,
    /// <summary>An earbud is about to run out: the same pill, in the warning color.</summary>
    LowBattery,
    /// <summary>The earbuds are near and not connected to this PC: both earbuds over a button that connects them.</summary>
    Nearby,
}

/// <summary>Which colors are used.</summary>
internal enum Look
{
    Dark,
    Light,
    /// <summary>A Windows contrast theme is on: only the system's own colors are used.</summary>
    Contrast,
}

/// <summary>Everything a card shows.</summary>
/// <param name="Take">On the nearby card: how the request its button makes stands.</param>
/// <param name="Hot">The pointer is on the card's button.</param>
internal readonly record struct CardContent(
    CardKind Kind, string Title, string Subtitle, int? BatteryLeft, int? BatteryRight, Look Look, uint Accent,
    TakeState Take = TakeState.Ready, bool Hot = false, ushort Model = 0);

/// <summary>
/// Draws the cards, the earbuds and the tray icon. A card has a part that never moves (surface,
/// text) and a small part that does (the earbuds settling, the levels filling); the window draws
/// the first once and only the second per frame. Sizes are in 96-DPI units, times in milliseconds.
/// </summary>
internal static class Scene
{
    /// <summary>Room around a card for its shadow.</summary>
    public const float MARGIN = 28;
    public const float CARD_WIDTH = 316;
    public const float CARD_HEIGHT = 200;
    public const float PILL_HEIGHT = 60;

    /// <summary>A time at which every animation has long finished.</summary>
    public const float REST_TIME = 1e7f;

    public const int LOW_BATTERY_PERCENT = 30;
    public const int CRITICAL_BATTERY_PERCENT = 15;

    /// <summary>The side of the square picture one earbud is kept in, as a multiple of the earbud's size.</summary>
    public const float BUD_ROOM = 1.25f;

    private const float CARD_RADIUS = 24;
    private const float SHADOW_REACH = 19.8f;
    private const int SHADOW_LAYERS = 22;
    private const float BUD_SIZE = 64;
    private const float BUD_Y = 100;
    private const float BUD_OFFSET = 52;
    private const float BUD_TRAVEL = 8;
    private const float SETTLE_MS = 300;
    private const float STAGGER_MS = 60;
    private const float LEVEL_START_MS = 140;
    private const float LEVEL_MS = 450;
    private const float LEVEL_WIDTH = 56;
    private const float LEVEL_Y = 170;
    private const float BARS_START_MS = 180;
    private const float BARS_MS = 700;
    private const float BARS_X = CARD_WIDTH - 44;
    private const float BUTTON_WIDTH = 148;
    private const float BUTTON_HEIGHT = 36;
    private const float BUTTON_Y = 144;
    private const float DOT_GAP = 12;
    // WCAG 2.2, 1.4.11: what carries meaning without being text needs this much contrast.
    private const float MIN_GRAPHIC_CONTRAST = 3;
    // WCAG 2.2, 1.4.3: and text this much.
    private const float MIN_TEXT_CONTRAST = 4.5f;

    /// <summary>The button of the nearby card, within the card's window.</summary>
    public static readonly (float X, float Y, float Width, float Height) BUTTON_AREA =
        (MARGIN + (CARD_WIDTH - BUTTON_WIDTH) / 2, MARGIN + BUTTON_Y, BUTTON_WIDTH, BUTTON_HEIGHT);

    public static float WidthOf(CardKind kind) => CARD_WIDTH + 2 * MARGIN;

    public static float HeightOf(CardKind kind) => (IsTall(kind) ? CARD_HEIGHT : PILL_HEIGHT) + 2 * MARGIN;

    /// <summary>Whether a card shows both earbuds, as opposed to the compact pill.</summary>
    public static bool IsTall(CardKind kind) => kind is CardKind.Connected or CardKind.Nearby;

    /// <summary>For how long after it appeared something on the card moves; without end while a request waits for its answer.</summary>
    public static float MovingMs(in CardContent content) => content.Kind switch
    {
        CardKind.Connected => STAGGER_MS + LEVEL_START_MS + LEVEL_MS,
        CardKind.Switched => BARS_START_MS + BARS_MS,
        CardKind.Nearby => content.Take == TakeState.Asking ? float.PositiveInfinity : STAGGER_MS + SETTLE_MS,
        _ => 0,
    };

    /// <summary>The only part of the card <see cref="DrawMoving"/> touches.</summary>
    public static (float X, float Y, float Width, float Height) MovingArea(CardKind kind) => IsTall(kind)
        ? (MARGIN + CARD_WIDTH / 2 - BUD_OFFSET - BUD_SIZE, MARGIN + BUD_Y - BUD_SIZE - BUD_TRAVEL, 2 * (BUD_OFFSET + BUD_SIZE),
            Math.Max(LEVEL_Y + 8, BUTTON_Y + BUTTON_HEIGHT + 1) - BUD_Y + BUD_SIZE + BUD_TRAVEL)
        : (MARGIN + BARS_X - 2, MARGIN + 14, 26, PILL_HEIGHT - 28);

    /// <summary>The pictures of the left and the right earbud that <see cref="DrawMoving"/> stamps onto the connected card.</summary>
    public static (Canvas Left, Canvas Right) BudPictures(float scale, in CardContent content) =>
        (BudPicture(scale, content.Look, mirrored: false, IsAway(content.BatteryLeft, content.BatteryRight), content.Model),
         BudPicture(scale, content.Look, mirrored: true, IsAway(content.BatteryRight, content.BatteryLeft), content.Model));

    /// <summary>
    /// Whether an earbud is drawn as "not there": it reports no level while the other one does.
    /// With no level from either, nothing is known yet and both are drawn as usual.
    /// </summary>
    public static bool IsAway(int? level, int? otherLevel) => level is null && otherLevel is not null;

    /// <summary>Draws everything on a card that stays where it is.</summary>
    public static void DrawStill(Canvas canvas, in CardContent content)
    {
        Palette palette = Palette.For(content.Look);
        const float x = MARGIN, y = MARGIN;
        if (IsTall(content.Kind))
        {
            DrawSurface(canvas, x, y, CARD_WIDTH, CARD_HEIGHT, CARD_RADIUS, palette);
            // A little light behind the earbuds, so they stand on something instead of floating.
            if (palette.Stage > 0)
                canvas.FillEllipse(x + CARD_WIDTH / 2 - 120, y + BUD_Y - 62, 240, 124, 0.5f, 0.5f, Fade(content.Accent, palette.Stage), content.Accent & 0xFFFFFF, soft: true);
            canvas.Text(content.Title, canvas.Font(18, semibold: true), x + 20, y + 14, CARD_WIDTH - 40, 26, palette.Text, Canvas.ALIGN_CENTER);
            canvas.Text(content.Subtitle, canvas.Font(14, semibold: false), x + 20, y + 39, CARD_WIDTH - 40, 20, palette.Secondary, Canvas.ALIGN_CENTER);
            if (content.Kind == CardKind.Nearby) return;
            DrawLevelText(canvas, x + CARD_WIDTH / 2 - BUD_OFFSET, y + 143, Texts.Left, content.BatteryLeft, palette);
            DrawLevelText(canvas, x + CARD_WIDTH / 2 + BUD_OFFSET, y + 143, Texts.Right, content.BatteryRight, palette);
            return;
        }

        DrawSurface(canvas, x, y, CARD_WIDTH, PILL_HEIGHT, PILL_HEIGHT / 2, palette);
        bool warning = content.Kind == CardKind.LowBattery;
        uint tone = warning ? palette.Critical : content.Accent;
        canvas.FillCircle(x + 30, y + 30, 21, Fade(tone, palette.Tint));
        DrawBud(canvas, x + 30, y + 31, 30, mirrored: false, palette, shadow: false);
        float textWidth = CARD_WIDTH - 62 - 56;
        canvas.Text(content.Title, canvas.Font(14, semibold: true), x + 62, y + 9, textWidth, 22, palette.Text);
        canvas.Text(content.Subtitle, canvas.Font(13, semibold: false), x + 62, y + 30, textWidth, 20, palette.Secondary);
        if (warning) DrawLevel(canvas, x + CARD_WIDTH - 62, y + 28, 38, Lower(content.BatteryLeft, content.BatteryRight), 1, palette);
    }

    /// <summary>Draws the part of a card that moves, as it looks at a moment.</summary>
    /// <param name="time">Milliseconds since the card appeared; <see cref="REST_TIME"/> gives the resting state.</param>
    /// <param name="buds">The earbud pictures for the connected card; other cards need none.</param>
    public static void DrawMoving(Canvas canvas, in CardContent content, float time, (Canvas Left, Canvas Right) buds = default)
    {
        Palette palette = Palette.For(content.Look);
        const float x = MARGIN, y = MARGIN;
        if (IsTall(content.Kind))
        {
            float room = BUD_SIZE * BUD_ROOM;
            for (int side = 0; side < 2; side++)
            {
                // The left earbud settles first, the right one a moment later; each level fills once its earbud sits.
                float own = time - side * STAGGER_MS;
                float centerX = x + CARD_WIDTH / 2 + (side == 0 ? -BUD_OFFSET : BUD_OFFSET);
                float settled = Decelerate(Progress(own, 0, SETTLE_MS));
                canvas.Stamp((side == 0 ? buds.Left : buds.Right)!, centerX - room / 2, y + BUD_Y - room / 2 - (1 - settled) * BUD_TRAVEL);
                if (content.Kind == CardKind.Connected)
                    DrawLevel(canvas, centerX - LEVEL_WIDTH / 2, y + LEVEL_Y, LEVEL_WIDTH, side == 0 ? content.BatteryLeft : content.BatteryRight,
                        Decelerate(Progress(own, LEVEL_START_MS, LEVEL_MS)), palette);
            }
            if (content.Kind == CardKind.Nearby) DrawButton(canvas, content, time, palette);
        }
        else if (content.Kind == CardKind.Switched)
        {
            // Three bars move for a moment, like sound arriving, then stand still as a "playing" mark.
            ReadOnlySpan<float> rest = [9, 15, 11], speed = [0.021f, 0.027f, 0.024f];
            float since = time - BARS_START_MS;
            float energy = since < 0 ? 0 : MathF.Pow(1 - Progress(since, 0, BARS_MS), 1.5f);
            uint color = Readable(content.Accent, palette);
            for (int i = 0; i < rest.Length; i++)
            {
                float height = Math.Max(4, rest[i] + energy * 7 * MathF.Sin(since * speed[i] + i * 2.1f));
                canvas.FillRoundRect(x + BARS_X + i * 7, y + PILL_HEIGHT / 2 - height / 2, 3.5f, height, 1.75f, color);
            }
        }
    }

    /// <summary>
    /// The nearby card's button. While its request waits for the earbuds it turns quiet and three dots
    /// take turns; the card's second line says the same in words.
    /// </summary>
    private static void DrawButton(Canvas canvas, in CardContent content, float time, Palette palette)
    {
        var (x, y, width, height) = BUTTON_AREA;
        if (content.Take == TakeState.Asking)
        {
            canvas.FillRoundRect(x, y, width, height, height / 2, palette.Track);
            for (int i = 0; i < 3; i++)
                canvas.FillCircle(x + width / 2 + (i - 1) * DOT_GAP, y + height / 2, 3, Fade(palette.Text, 0.3f + 0.6f * (0.5f + 0.5f * MathF.Sin(time * 0.007f - i * 1.1f))));
            return;
        }

        uint fill = content.Hot ? Over(Fade(palette.Text | 0xFF000000, 0.14f), content.Accent | 0xFF000000) : content.Accent | 0xFF000000;
        uint ink = content.Look == Look.Contrast ? SystemColor(Native.COLOR_HIGHLIGHTTEXT)
            : Contrast(fill, 0xFFFFFFFF) >= MIN_TEXT_CONTRAST ? 0xFFFFFFFF : 0xFF1B1B1F;
        canvas.FillRoundRect(x, y, width, height, height / 2, fill);
        canvas.Text(content.Take == TakeState.NoAnswer ? Texts.Retry : Texts.Connect, canvas.Font(14, semibold: true),
            x, y + (height - 20) / 2, width, 20, ink, Canvas.ALIGN_CENTER);
    }

    /// <summary>A battery level as a bar; the number next to it says the same, so the color is only a second hint.</summary>
    /// <param name="fill">How much of the level the bar shows, 0 to 1.</param>
    /// <param name="charging">A battery that is filling up is green however low it is.</param>
    public static void DrawLevel(Canvas canvas, float x, float y, float width, int? percent, float fill, Palette palette, bool charging = false)
    {
        const float HEIGHT = 5;
        canvas.FillRoundRect(x, y, width, HEIGHT, HEIGHT / 2, palette.Track);
        if (percent is not int level) return;
        uint color = charging ? palette.Good : level < CRITICAL_BATTERY_PERCENT ? palette.Critical : level < LOW_BATTERY_PERCENT ? palette.Low : palette.Good;
        canvas.FillRoundRect(x, y, Math.Max(HEIGHT, width * level / 100) * fill, HEIGHT, HEIGHT / 2, color);
    }

    // "LightningBolt" in Segoe Fluent Icons.
    private const string CHARGING_GLYPH = "";

    /// <summary>"Left 95%" centered on a point: the side in the quiet color, the number in the strong one.</summary>
    public static void DrawLevelText(Canvas canvas, float centerX, float y, string side, int? percent, Palette palette, float size = 14)
    {
        nint sideFont = canvas.Font(size - 1, semibold: false), numberFont = canvas.Font(size, semibold: true);
        string number = percent is int level ? Texts.Percent(level) : "–";
        float sideWidth = canvas.Measure(side, sideFont), numberWidth = canvas.Measure(number, numberFont);
        float left = centerX - (sideWidth + 5 + numberWidth) / 2;
        canvas.Text(side, sideFont, left, y, sideWidth + 4, 20, palette.Secondary);
        canvas.Text(number, numberFont, left + sideWidth + 5, y, numberWidth + 4, 20, palette.Text);
    }

    /// <summary>The mark on an earbud or the case while it charges: a bolt on a green disc, ringed in the surface's color so it stands off what is under it.</summary>
    public static void DrawChargingBadge(Canvas canvas, float centerX, float centerY, Palette palette)
    {
        const float RADIUS = 8;
        canvas.FillCircle(centerX, centerY, RADIUS + 2, palette.SurfaceTop);
        canvas.FillCircle(centerX, centerY, RADIUS, palette.Good);
        canvas.Text(CHARGING_GLYPH, canvas.IconFont(10), centerX - RADIUS, centerY - RADIUS, RADIUS * 2, RADIUS * 2,
            Contrast(palette.Good, 0xFFFFFFFF) >= 3 ? 0xFFFFFFFF : 0xFF000000, Canvas.ALIGN_CENTER);
    }

    /// <summary>Shadow, surface and outline of a card or panel.</summary>
    public static void DrawSurface(Canvas canvas, float x, float y, float width, float height, float radius, Palette palette)
    {
        // A soft shadow from stacked outlines; it sits a little below the surface.
        float step = SHADOW_REACH / SHADOW_LAYERS;
        for (int i = SHADOW_LAYERS; i >= 1 && palette.ShadowStrength > 0; i--)
        {
            float alpha = palette.ShadowStrength * (SHADOW_LAYERS - i + 1) / SHADOW_LAYERS / (SHADOW_LAYERS + 1) * 2.3f;
            canvas.FillRoundRect(x - i * step, y - i * step + 7, width + i * step * 2, height + i * step * 2, radius + i * step, Fade(0xFF000000, alpha));
        }
        canvas.FillRoundRect(x, y, width, height, radius, palette.SurfaceTop, palette.SurfaceBottom);
        canvas.StrokeRoundRect(x + 0.5f, y + 0.5f, width - 1, height - 1, radius - 0.5f, 1, palette.Border);
    }

    /// <summary>
    /// One earbud, lit from the upper left, on a 100 x 100 grid; the right one is the left one mirrored.
    /// </summary>
    /// <param name="ghost">Draws only the outline's shape in a quiet color, for "not connected".</param>
    /// <param name="model">The product number of an Apple headset, which is drawn as an AirPod; 0 for Galaxy Buds.</param>
    public static void DrawBud(Canvas canvas, float centerX, float centerY, float size, bool mirrored, Palette palette, bool shadow = true, bool ghost = false, ushort model = 0)
    {
        uint state = canvas.Save();
        canvas.Translate(centerX, centerY);
        canvas.Scale(size / 100 * (mirrored ? -1 : 1), size / 100);
        canvas.Translate(-50, -50);
        if (model != 0)
        {
            DrawPod(canvas, palette, shadow, ghost, HasTip(model));
            canvas.Restore(state);
            return;
        }
        if (ghost)
        {
            // Solid colors: see-through ones would show where the two shapes overlap.
            uint tip = Over(palette.Track, palette.SurfaceTop), body = Over(palette.Ghost, palette.SurfaceTop);
            Tilted(canvas, 73, 66, 36, 28, 32, tip, tip);
            Tilted(canvas, 46, 46, 62, 72, -18, body, body);
            canvas.Restore(state);
            return;
        }
        if (shadow && palette.ShadowStrength > 0)
            canvas.FillEllipse(14, 82, 70, 16, 0.5f, 0.5f, Fade(0xFF000000, palette.ShadowStrength * 0.8f), 0, soft: true);
        // The silicone tip that goes into the ear, with its opening.
        Tilted(canvas, 73, 66, 36, 28, 32, palette.TipLight, palette.TipDark);
        Tilted(canvas, 81, 71, 12, 10, 32, palette.TipDark, palette.TipDark);
        // The body, and the flat touch surface on it.
        Tilted(canvas, 46, 46, 62, 72, -18, palette.BudLight, palette.BudShade);
        Tilted(canvas, 43.5f, 43, 41, 49, -18, palette.FaceLight, palette.FaceShade, 0.3f, 0.22f);
        // The highlight where the light hits, and the microphone opening.
        if (palette.Gloss > 0) Tilted(canvas, 33, 27, 22, 11, -40, Fade(0xFFFFFFFF, palette.Gloss), 0x00FFFFFF, soft: true);
        canvas.FillEllipse(57, 19.5f, 5, 5, palette.TipDark);
        canvas.Restore(state);
    }

    /// <summary>AirPods Pro and the Beats that seal the ear have a silicone tip; the other AirPods do not.</summary>
    private static bool HasTip(ushort model) => model is 0x200E or 0x2014 or 0x2024 or 0x2027 or 0x200B or 0x2011 or 0x2012 or 0x2016 or 0x201D or 0x2026;

    /// <summary>
    /// An AirPod on the earbud's grid, in the colors of the look and not in its own white: the head
    /// that sits in the ear and the stem below it. Drawn after photographs; no AirPod was at hand.
    /// </summary>
    // ponytail: every Apple headset is drawn this way, AirPods Max and Beats too. Their own drawings when someone has one.
    private static void DrawPod(Canvas canvas, Palette palette, bool shadow, bool ghost, bool tip)
    {
        if (ghost)
        {
            // Solid colors: see-through ones would show where the shapes overlap.
            uint behind = Over(palette.Track, palette.SurfaceTop), body = Over(palette.Ghost, palette.SurfaceTop);
            Tilted(canvas, 72, 44, tip ? 26 : 20, tip ? 22 : 18, 28, behind, behind);
            Stem(canvas, body, body);
            Tilted(canvas, 46, 32, 53, 46, -18, body, body);
            return;
        }
        if (shadow && palette.ShadowStrength > 0)
            canvas.FillEllipse(16, 87, 50, 11, 0.5f, 0.5f, Fade(0xFF000000, palette.ShadowStrength * 0.8f), 0, soft: true);
        if (tip)
        {
            Tilted(canvas, 73, 45, 26, 22, 28, palette.TipLight, palette.TipDark);
            Tilted(canvas, 79, 48, 9, 8, 28, palette.TipDark, palette.TipDark);
        }
        else
        {
            // The speaker that points into the ear.
            Tilted(canvas, 69, 42, 20, 18, 28, palette.BudLight, palette.BudShade);
            Tilted(canvas, 73, 44, 8, 7, 28, palette.TipDark, palette.TipDark);
        }
        Stem(canvas, palette.BudLight, palette.BudShade);
        Tilted(canvas, 46, 32, 53, 46, -18, palette.BudLight, palette.BudShade);
        if (palette.Gloss > 0) Tilted(canvas, 35, 20, 20, 9, -40, Fade(0xFFFFFFFF, palette.Gloss), 0x00FFFFFF, soft: true);
        // The vent on the head.
        Tilted(canvas, 58, 15.5f, 9, 4, 24, palette.TipDark, palette.TipDark);
    }

    private static void Stem(Canvas canvas, uint top, uint bottom)
    {
        uint state = canvas.Save();
        canvas.Translate(41, 42);
        canvas.Rotate(5);
        canvas.FillRoundRect(-8.5f, 0, 17, 48, 8.5f, top, bottom);
        canvas.Restore(state);
    }

    /// <summary>The charging case, closed and seen from the front, in the earbuds' own colors.</summary>
    /// <param name="charging">Lights the case's lamp.</param>
    public static void DrawCase(Canvas canvas, float centerX, float centerY, float size, Palette palette, bool charging = false)
    {
        float height = size * 0.86f, x = centerX - size / 2, y = centerY - height / 2;
        canvas.FillRoundRect(x, y, size, height, height * 0.32f, palette.BudLight, palette.BudShade);
        // The seam where the lid opens, and the charging light under it.
        canvas.FillRect(x + 1, y + height * 0.4f, size - 2, 1, palette.TipDark);
        float lampY = y + height * 0.58f, glow = size * 0.16f;
        if (charging) canvas.FillEllipse(centerX - glow, lampY - glow, glow * 2, glow * 2, 0.5f, 0.5f, Fade(palette.Good, 0.6f), palette.Good & 0xFFFFFF, soft: true);
        canvas.FillCircle(centerX, lampY, size * (charging ? 0.06f : 0.045f), charging ? palette.Good : palette.TipDark);
    }

    /// <summary>
    /// Draws the tray icon: an outline while nothing is connected, the earbud's face filled in while
    /// it plays this PC's audio, and a dot in the corner when a battery is low.
    /// </summary>
    /// <param name="size">Icon size in pixels; the canvas must be that size with scale 1.</param>
    /// <param name="charging">An earbud is charging; the dot is then green, low battery or not.</param>
    public static void DrawTrayIcon(Canvas canvas, float size, bool connected, bool audioHere, bool lowBattery, bool lightTaskbar, bool charging = false)
    {
        uint ink = lightTaskbar ? 0xFF000000 : 0xFFFFFFFF;
        uint line = Fade(ink, connected ? 1 : 0.5f);
        float stroke = Math.Max(1.2f, size / 13);

        uint state = canvas.Save();
        canvas.Scale(size / 64, size / 64);
        float s = stroke * 64 / size;
        Tilted(canvas, 46, 43, 20, 15, 32, line, line);
        uint body = canvas.Save();
        canvas.Translate(28, 29);
        canvas.Rotate(-18);
        // The ear tip must not show through the hollow body.
        canvas.EraseEllipse(-21, -24, 42, 48);
        if (audioHere) canvas.FillEllipse(-21, -24, 42, 48, line);
        else canvas.StrokeEllipse(-21 + s / 2, -24 + s / 2, 42 - s, 48 - s, s, line);
        canvas.Restore(body);
        canvas.Restore(state);

        if (charging || lowBattery) canvas.FillCircle(size * 0.78f, size * 0.78f, size * 0.2f, charging ? 0xFF34C759 : 0xFFE8443A);
    }

    /// <summary>A system color (a COLOR_ index) as 0xAARRGGBB.</summary>
    public static uint SystemColor(int index)
    {
        uint color = Native.GetSysColor(index);
        return 0xFF000000 | ((color & 0xFF) << 16) | (color & 0xFF00) | ((color >> 16) & 0xFF);
    }

    /// <summary>The Windows entrance curve: fast in, long soft landing.</summary>
    public static float Decelerate(float t) => Bezier(0, 0, 0, 1, t);

    /// <summary>The Windows exit curve: gathers speed on the way out.</summary>
    public static float Accelerate(float t) => Bezier(1, 0, 1, 1, t);

    /// <summary>The lower of two battery levels; null when neither is known.</summary>
    public static int? Lower(int? left, int? right) => left is int l && right is int r ? Math.Min(l, r) : left ?? right;

    /// <summary>
    /// The accent color, moved toward the text color just far enough to be told apart from the
    /// surface: the accent is the user's choice and may be nearly as dark or as light as the surface.
    /// </summary>
    public static uint Readable(uint accent, Palette palette)
    {
        uint color = accent | 0xFF000000;
        for (int step = 1; step <= 10 && Contrast(color, palette.SurfaceBottom) < MIN_GRAPHIC_CONTRAST; step++)
            color = Over(Fade(palette.Text | 0xFF000000, step / 10f), accent | 0xFF000000);
        return color;
    }

    /// <summary>The WCAG contrast ratio of two solid colors, 1 to 21.</summary>
    public static float Contrast(uint first, uint second)
    {
        float a = Luminance(first), b = Luminance(second);
        return (Math.Max(a, b) + 0.05f) / (Math.Min(a, b) + 0.05f);

        static float Luminance(uint color) =>
            0.2126f * Linear((color >> 16) & 0xFF) + 0.7152f * Linear((color >> 8) & 0xFF) + 0.0722f * Linear(color & 0xFF);
        static float Linear(uint channel)
        {
            float c = channel / 255f;
            return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }
    }

    public static uint Fade(uint color, float opacity) =>
        (color & 0x00FFFFFF) | ((uint)MathF.Round((color >> 24) * Math.Clamp(opacity, 0, 1)) << 24);

    /// <summary>A see-through color as the solid color it becomes on a solid background.</summary>
    public static uint Over(uint color, uint background)
    {
        float alpha = (color >> 24) / 255f;
        uint result = 0xFF000000;
        for (int shift = 0; shift <= 16; shift += 8)
            result |= (uint)MathF.Round(((color >> shift) & 0xFF) * alpha + ((background >> shift) & 0xFF) * (1 - alpha)) << shift;
        return result;
    }

    private static Canvas BudPicture(float scale, Look look, bool mirrored, bool away, ushort model)
    {
        float room = BUD_SIZE * BUD_ROOM;
        int side = (int)MathF.Ceiling(room * scale);
        var picture = new Canvas(side, side, scale);
        DrawBud(picture, room / 2, room / 2, BUD_SIZE, mirrored, Palette.For(look), ghost: away, model: model);
        return picture;
    }

    /// <summary>An ellipse turned around its center, shaded from the light's side to the far side.</summary>
    private static void Tilted(Canvas canvas, float centerX, float centerY, float width, float height, float degrees, uint inner, uint outer,
        float focusX = 0.32f, float focusY = 0.26f, bool soft = false)
    {
        uint state = canvas.Save();
        canvas.Translate(centerX, centerY);
        canvas.Rotate(degrees);
        if (inner == outer) canvas.FillEllipse(-width / 2, -height / 2, width, height, inner);
        else canvas.FillEllipse(-width / 2, -height / 2, width, height, soft ? 0.5f : focusX, soft ? 0.5f : focusY, inner, outer, soft);
        canvas.Restore(state);
    }

    /// <summary>An easing curve given the way CSS gives it, cubic-bezier(x1, y1, x2, y2).</summary>
    private static float Bezier(float x1, float y1, float x2, float y2, float t)
    {
        t = Math.Clamp(t, 0, 1);
        float low = 0, high = 1, s = t;
        for (int i = 0; i < 16; i++)
        {
            s = (low + high) / 2;
            if (Axis(x1, x2, s) < t) low = s;
            else high = s;
        }
        return Axis(y1, y2, s);

        static float Axis(float a, float b, float s) => 3 * (1 - s) * (1 - s) * s * a + 3 * (1 - s) * s * s * b + s * s * s;
    }

    /// <summary>How far along an animation is, 0 to 1.</summary>
    private static float Progress(float time, float start, float duration) => Math.Clamp((time - start) / duration, 0, 1);
}

/// <summary>The colors of one look.</summary>
/// <param name="Stage">How strong the light behind the earbuds is, 0 to 1.</param>
/// <param name="Tint">How strongly a colored disc is filled, 0 to 1.</param>
/// <param name="Gloss">How bright the highlight on an earbud is, 0 to 1.</param>
internal readonly record struct Palette(
    uint SurfaceTop, uint SurfaceBottom, uint Border, uint Text, uint Secondary, uint Track, uint Hover, uint Ghost,
    uint BudLight, uint BudShade, uint FaceLight, uint FaceShade, uint TipLight, uint TipDark,
    uint Good, uint Low, uint Critical, float ShadowStrength, float Stage, float Tint, float Gloss)
{
    public static Palette For(Look look) => look switch
    {
        // Graphite earbuds on the light surface, porcelain ones on the dark surface: each stands out on its own ground.
        Look.Light => new(0xFFFFFFFF, 0xFFF3F3F6, 0x1F000000, 0xFF1B1B1F, 0xB3000000, 0x1F000000, 0x0F000000, 0x24000000,
            0xFF7A7D88, 0xFF24252A, 0xFF5C5F69, 0xFF2E2F35, 0xFF4A4C54, 0xFF17181B,
            0xFF1E9E45, 0xFFC77700, 0xFFD13438, 0.30f, 0.10f, 0.16f, 0.55f),
        Look.Dark => new(0xFF333337, 0xFF28282B, 0x24FFFFFF, 0xFFFFFFFF, 0xC7FFFFFF, 0x29FFFFFF, 0x14FFFFFF, 0x2EFFFFFF,
            0xFFFFFFFF, 0xFFAEB1BD, 0xFFF4F5F8, 0xFFC6C9D3, 0xFFA2A5B0, 0xFF5B5E68,
            0xFF4CD964, 0xFFFFA726, 0xFFFF5449, 0.55f, 0.20f, 0.26f, 0.9f),
        _ => Contrast(),
    };

    /// <summary>The look Windows is set to right now.</summary>
    public static unsafe Look CurrentLook()
    {
        var contrast = new Native.HIGHCONTRASTW { Size = (uint)sizeof(Native.HIGHCONTRASTW) };
        if (Native.SystemParametersInfoW(Native.SPI_GETHIGHCONTRAST, contrast.Size, &contrast, 0) != 0 && (contrast.Flags & Native.HCF_HIGHCONTRASTON) != 0)
            return Look.Contrast;
#if WINDOWS
        return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 0
            ? Look.Light : Look.Dark;
#else
        return Native.AppsUseLightTheme() ? Look.Light : Look.Dark;
#endif
    }

    /// <summary>The user's accent color; in a contrast theme, that theme's highlight color.</summary>
    public static unsafe uint Accent(Look look)
    {
        const uint FALLBACK = 0xFF7C5CFF;
        if (look == Look.Contrast) return Scene.SystemColor(Native.COLOR_HIGHLIGHT);
        uint color;
        int opaque;
        return Native.DwmGetColorizationColor(&color, &opaque) == 0 ? color | 0xFF000000 : FALLBACK;
    }

    // Contrast themes promise that text, background and their own few colors are all there is:
    // no shadow, no shading, a solid outline, and the level told by the number instead of a color.
    private static Palette Contrast()
    {
        uint window = Scene.SystemColor(Native.COLOR_WINDOW), text = Scene.SystemColor(Native.COLOR_WINDOWTEXT), gray = Scene.SystemColor(Native.COLOR_GRAYTEXT);
        return new(window, window, text, text, text, gray, Scene.SystemColor(Native.COLOR_HIGHLIGHT), gray,
            text, text, window, window, gray, gray, text, text, text, 0, 0, 0, 0);
    }
}
