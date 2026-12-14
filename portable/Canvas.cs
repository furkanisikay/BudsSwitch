using System.Reflection;
using SkiaSharp;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// The drawing surface of the Linux and macOS program: the same members as the Windows one, drawn
/// with Skia instead of GDI+. Coordinates are in 96-DPI units; the scale is applied once.
/// Colors are 0xAARRGGBB.
/// </summary>
internal sealed unsafe class Canvas : IDisposable
{
    public const int ALIGN_NEAR = 0;
    public const int ALIGN_CENTER = 1;
    public const int ALIGN_FAR = 2;

    private const string REGULAR_FILE = "Inter-Regular.ttf", SEMIBOLD_FILE = "Inter-SemiBold.ttf", ICON_FILE = "BudsSwitchIcons.ttf";
    private const int FACE_REGULAR = 0, FACE_SEMIBOLD = 1, FACE_ICON = 2;
    // The layout's sizes were chosen for Windows' fonts. At the same size Inter's letters are larger than
    // Segoe UI's and a Fluent System Icons picture is smaller than a Segoe Fluent Icons one; these make
    // them come out alike (compared side by side on rendered pictures).
    private const float TEXT_SIZE = 0.93f, ICON_SIZE = 1.25f;
    // Segoe UI's line spacing as a share of the font size.
    private const float LINE_SPACING = 1.33f;
    private const string ELLIPSIS = "…";
    // GDI+'s bell-shaped blend, which the Windows program uses for glows and shadows, as colour stops:
    // how much of the outer colour is left at each tenth of the way from the edge to the middle.
    private static readonly float[] BELL = [1, 0.976f, 0.908f, 0.794f, 0.655f, 0.5f, 0.345f, 0.206f, 0.092f, 0.024f, 0];
    private static readonly SKTypeface?[] FACES = new SKTypeface?[3];
    private static readonly Dictionary<int, SKTypeface?> FALLBACKS = [];
    private static readonly Dictionary<nint, Canvas> SURFACES = [];
    private static nint _lastDc;

    private readonly SKBitmap _bitmap;
    private readonly SKCanvas _canvas;
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private readonly float _scale;
    private readonly List<(SKFont Font, int Face)> _fonts = [];
    private readonly Dictionary<(float Size, int Face), nint> _fontIds = [];

    public int Width { get; }
    public int Height { get; }

    /// <summary>What stands for this surface where the windows' code hands a device context to BitBlt.</summary>
    public nint Dc { get; }

    /// <summary>The pixels, top row first, four bytes each: blue, green, red, alpha, colours multiplied by alpha.</summary>
    public nint Pixels => _bitmap.GetPixels();

    /// <param name="width">Width in device pixels.</param>
    /// <param name="height">Height in device pixels.</param>
    /// <param name="scale">Device pixels per 96-DPI unit.</param>
    public Canvas(int width, int height, float scale)
    {
        Width = width;
        Height = height;
        _scale = scale;
        _bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        _bitmap.Erase(SKColors.Transparent);
        _canvas = new SKCanvas(_bitmap);
        _canvas.Scale(scale);
        lock (SURFACES) SURFACES[Dc = ++_lastDc] = this;
    }

    /// <summary>The surface a <see cref="Dc"/> stands for, or null once it is disposed.</summary>
    public static Canvas? Of(nint dc)
    {
        lock (SURFACES) return SURFACES.GetValueOrDefault(dc);
    }

    public void Clear(uint color = 0) => _canvas.Clear(new SKColor(color));

    /// <summary>Replaces every pixel with those of another canvas of the same size.</summary>
    public void CopyFrom(Canvas source)
    {
        if (source.Width != Width || source.Height != Height) throw new ArgumentException("canvas sizes differ", nameof(source));
        long bytes = (long)Width * Height * 4;
        Buffer.MemoryCopy((void*)source.Pixels, (void*)Pixels, bytes, bytes);
    }

    /// <summary>Creates a font that lives as long as this canvas.</summary>
    /// <param name="size">Height in 96-DPI units.</param>
    public nint Font(float size, bool semibold) => FontOf(size, semibold ? FACE_SEMIBOLD : FACE_REGULAR);

    /// <summary>A font whose characters are the interface icons; it lives as long as this canvas.</summary>
    public nint IconFont(float size) => FontOf(size, FACE_ICON);

    /// <summary>Draws text vertically centered in the box; too long text ends in an ellipsis.</summary>
    /// <param name="wrap">True lets the text use as many lines as fit in the box.</param>
    public void Text(string text, nint font, float x, float y, float width, float height, uint color, int align = ALIGN_NEAR, bool wrap = false)
    {
        if (color >> 24 == 0 || text.Length == 0) return;
        (SKFont face, int kind) = _fonts[(int)font - 1];
        _fill.Shader = null;
        _fill.Color = new SKColor(color);
        if (kind == FACE_ICON)
        {
            // An icon sits in the middle of its box by its own outline; the two icon fonts do not agree on a baseline.
            string icon = Icons(text);
            float advance = face.MeasureText(icon, out SKRect ink);
            float left = align switch { ALIGN_CENTER => x + (width - advance) / 2, ALIGN_FAR => x + width - advance, _ => x };
            _canvas.DrawText(icon, left, y + (height - ink.Height) / 2 - ink.Top, SKTextAlign.Left, face, _fill);
            return;
        }

        SKFontMetrics metrics = face.Metrics;
        // Lines stand as far apart as Segoe UI's do, so that wrapped text takes the room the layout gives it.
        float lineHeight = face.Size / TEXT_SIZE * LINE_SPACING, letters = metrics.Descent - metrics.Ascent;
        List<string> lines = wrap ? Wrap(text, face, width) : [text];
        int room = Math.Max(1, (int)(height / lineHeight));
        if (lines.Count > room)
        {
            lines.RemoveRange(room, lines.Count - room);
            lines[^1] += ELLIPSIS;
        }
        float top = y + (height - lines.Count * lineHeight) / 2;
        for (int i = 0; i < lines.Count; i++)
        {
            string line = Trim(lines[i], face, width);
            float lineWidth = align == ALIGN_NEAR ? 0 : MeasureRuns(line, face);
            float left = align switch { ALIGN_CENTER => x + (width - lineWidth) / 2, ALIGN_FAR => x + width - lineWidth, _ => x };
            DrawRuns(line, face, left, top + i * lineHeight + (lineHeight - letters) / 2 - metrics.Ascent);
        }
    }

    /// <summary>The width one line of text takes, in 96-DPI units.</summary>
    public float Measure(string text, nint font)
    {
        (SKFont face, int kind) = _fonts[(int)font - 1];
        return kind == FACE_ICON ? face.MeasureText(Icons(text)) : MeasureRuns(text, face);
    }

    public void FillRoundRect(float x, float y, float width, float height, float radius, uint color)
    {
        _fill.Shader = null;
        _fill.Color = new SKColor(color);
        float r = Math.Min(radius, Math.Min(width, height) / 2);
        _canvas.DrawRoundRect(new SKRect(x, y, x + width, y + height), r, r, _fill);
    }

    /// <summary>Fills a rounded rectangle with a color that changes from its top edge to its bottom edge.</summary>
    public void FillRoundRect(float x, float y, float width, float height, float radius, uint top, uint bottom)
    {
        using SKShader gradient = SKShader.CreateLinearGradient(new SKPoint(0, y - 1), new SKPoint(0, y + height + 1),
            [new SKColor(top), new SKColor(bottom)], SKShaderTileMode.Clamp);
        _fill.Shader = gradient;
        _fill.Color = SKColors.Black;
        float r = Math.Min(radius, Math.Min(width, height) / 2);
        _canvas.DrawRoundRect(new SKRect(x, y, x + width, y + height), r, r, _fill);
        _fill.Shader = null;
    }

    /// <summary>
    /// Fills an ellipse with a color that changes from a point inside it to its edge: the way light
    /// falls on something round, or, with <paramref name="soft"/>, a glow or shadow without an edge.
    /// </summary>
    /// <param name="focusX">Where the inner color sits, as a fraction of the width from the left.</param>
    /// <param name="focusY">The same from the top.</param>
    public void FillEllipse(float x, float y, float width, float height, float focusX, float focusY, uint inner, uint outer, bool soft = false)
    {
        if (width <= 0 || height <= 0) return;
        // The Windows program draws the rim first and the shading just inside it; the same here keeps the two alike.
        if (outer >> 24 == 0xFF)
        {
            FillEllipse(x, y, width, height, outer);
            (x, y, width, height) = (x + 1.5f, y + 1.5f, width - 3, height - 3);
            if (width <= 0 || height <= 0) return;
        }
        // Drawn as a circle of radius 1 around the origin, stretched to the ellipse; the colour runs from the focus to the rim.
        SKColor from = new(inner), to = new(outer);
        SKColor[] colors;
        float[]? stops = null;
        if (soft)
        {
            colors = new SKColor[BELL.Length];
            stops = new float[BELL.Length];
            for (int i = 0; i < BELL.Length; i++)
            {
                // BELL runs from the edge inwards, the gradient from the focus outwards.
                float outerShare = BELL[BELL.Length - 1 - i];
                stops[i] = i / (float)(BELL.Length - 1);
                colors[i] = Mix(from, to, outerShare);
            }
        }
        else colors = [from, to];
        SKMatrix place = SKMatrix.CreateScale(width / 2, height / 2).PostConcat(SKMatrix.CreateTranslation(x + width / 2, y + height / 2));
        using SKShader gradient = SKShader.CreateTwoPointConicalGradient(new SKPoint(focusX * 2 - 1, focusY * 2 - 1), 0, new SKPoint(0, 0), 1,
            colors, stops, SKShaderTileMode.Clamp, place);
        _fill.Shader = gradient;
        _fill.Color = SKColors.Black;
        _canvas.DrawOval(new SKRect(x, y, x + width, y + height), _fill);
        _fill.Shader = null;
    }

    public void StrokeRoundRect(float x, float y, float width, float height, float radius, float stroke, uint color)
    {
        SetPen(stroke, color);
        float r = Math.Min(radius, Math.Min(width, height) / 2);
        _canvas.DrawRoundRect(new SKRect(x, y, x + width, y + height), r, r, _stroke);
    }

    public void FillRect(float x, float y, float width, float height, uint color)
    {
        _fill.Shader = null;
        _fill.Color = new SKColor(color);
        _canvas.DrawRect(new SKRect(x, y, x + width, y + height), _fill);
    }

    public void FillCircle(float centerX, float centerY, float radius, uint color) =>
        FillEllipse(centerX - radius, centerY - radius, radius * 2, radius * 2, color);

    public void FillEllipse(float x, float y, float width, float height, uint color)
    {
        if (color >> 24 == 0) return;
        _fill.Shader = null;
        _fill.Color = new SKColor(color);
        _canvas.DrawOval(new SKRect(x, y, x + width, y + height), _fill);
    }

    public void StrokeCircle(float centerX, float centerY, float radius, float stroke, uint color)
    {
        if (color >> 24 == 0) return;
        SetPen(stroke, color);
        _canvas.DrawCircle(centerX, centerY, radius, _stroke);
    }

    public void StrokeEllipse(float x, float y, float width, float height, float stroke, uint color)
    {
        SetPen(stroke, color);
        _canvas.DrawOval(new SKRect(x, y, x + width, y + height), _stroke);
    }

    /// <summary>Makes an ellipse fully transparent again, whatever was drawn there.</summary>
    public void EraseEllipse(float x, float y, float width, float height)
    {
        using var eraser = new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.Clear };
        _canvas.DrawOval(new SKRect(x, y, x + width, y + height), eraser);
    }

    /// <summary>Draws part of a circle with round ends; angles in degrees, clockwise, 0 pointing right.</summary>
    public void Arc(float centerX, float centerY, float radius, float start, float sweep, float stroke, uint color)
    {
        if (sweep <= 0) return;
        SetPen(stroke, color);
        // Skia draws nothing for a full turn given as one arc.
        _canvas.DrawArc(new SKRect(centerX - radius, centerY - radius, centerX + radius, centerY + radius), start, Math.Min(sweep, 359.99f), false, _stroke);
    }

    /// <summary>Remembers the current transform; pass the result to <see cref="Restore"/>.</summary>
    public uint Save() => (uint)_canvas.Save();

    public void Restore(uint state) => _canvas.RestoreToCount((int)state);

    public void Translate(float dx, float dy) => _canvas.Translate(dx, dy);

    public void Scale(float sx, float sy) => _canvas.Scale(sx, sy);

    public void Rotate(float degrees) => _canvas.RotateDegrees(degrees);

    /// <summary>Copies another canvas onto this one at its own size.</summary>
    public void DrawCanvas(Canvas source, int x, int y) => _canvas.DrawBitmap(source._bitmap, new SKRect(x, y, x + source.Width, y + source.Height));

    /// <summary>
    /// Puts a picture drawn at this canvas's scale onto it, pixel for pixel, with its top left
    /// corner at a place given in 96-DPI units. Much cheaper than drawing the picture again.
    /// </summary>
    public void Stamp(Canvas picture, float x, float y)
    {
        int state = _canvas.Save();
        _canvas.ResetMatrix();
        _canvas.DrawBitmap(picture._bitmap, MathF.Round(x * _scale), MathF.Round(y * _scale));
        _canvas.RestoreToCount(state);
    }

    /// <summary>Makes a window show this surface at a place on screen, with an overall opacity.</summary>
    /// <param name="dirty">Not used here: the whole surface is handed over each time.</param>
    /// <returns>False when the window is gone.</returns>
    public bool ShowOn(nint window, int x, int y, byte opacity, RECT* dirty = null) => Present(window, this, x, y, opacity);

    public void SavePng(string path)
    {
        using SKData png = _bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream file = File.Create(path);
        png.SaveTo(file);
    }

    public void Dispose()
    {
        lock (SURFACES) SURFACES.Remove(Dc);
        foreach ((SKFont font, _) in _fonts) font.Dispose();
        _fonts.Clear();
        _fill.Dispose();
        _stroke.Dispose();
        _canvas.Dispose();
        _bitmap.Dispose();
    }

    private nint FontOf(float size, int face)
    {
        if (_fontIds.TryGetValue((size, face), out nint id)) return id;
        _fonts.Add((new SKFont(Face(face), size * (face == FACE_ICON ? ICON_SIZE : TEXT_SIZE)) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None }, face));
        return _fontIds[(size, face)] = _fonts.Count;
    }

    private static SKTypeface Face(int face)
    {
        lock (FACES)
        {
            if (FACES[face] is { } known) return known;
            string file = face switch { FACE_SEMIBOLD => SEMIBOLD_FILE, FACE_ICON => ICON_FILE, _ => REGULAR_FILE };
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(file) ?? throw new InvalidOperationException($"no font: {file}");
            return FACES[face] = SKTypeface.FromStream(stream) ?? throw new InvalidOperationException($"font not read: {file}");
        }
    }

    private void SetPen(float stroke, uint color)
    {
        // The Windows program's pen is measured in device pixels whatever the scale (seen on its pictures:
        // a 1.5 outline is 1.5 pixels wide at 200 %), so the same number means the same line here.
        SKMatrix matrix = _canvas.TotalMatrix;
        _stroke.StrokeWidth = stroke / MathF.Max(MathF.Sqrt(matrix.ScaleX * matrix.ScaleX + matrix.SkewY * matrix.SkewY), 0.001f);
        _stroke.Color = new SKColor(color);
    }

    private static SKColor Mix(SKColor inner, SKColor outer, float outerShare)
    {
        byte Part(byte a, byte b) => (byte)MathF.Round(a + (b - a) * outerShare);
        return new SKColor(Part(inner.Red, outer.Red), Part(inner.Green, outer.Green), Part(inner.Blue, outer.Blue), Part(inner.Alpha, outer.Alpha));
    }

    /// <summary>
    /// The sources name icons by their place in Windows' icon font, which cannot be shipped elsewhere;
    /// here each becomes the same picture's place in Fluent System Icons (fonts/BudsSwitchIcons.ttf).
    /// </summary>
    private static string Icons(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (int i = 0; i < source.Length; i++)
            span[i] = source[i] switch
            {
                '' => '', // Copy
                '' => '', // Headphone
                '' => '', // Warning
                '' => '', // PC1 -> desktop
                '' => '', // CellPhone -> phone
                '' => '', // Battery1
                '' => '', // OpenInNewWindow -> open
                '' => '', // Back -> arrow left
                '' => '', // ChevronRight
                '' => '', // CheckMark
                '' => '', // Settings
                '' => '', // History
                '' => '', // Bluetooth
                '' => '', // PowerButton
                '' => '', // LocaleLanguage
                '' => '', // ChromeClose -> dismiss
                '' => '', // LightningBolt -> flash
                '' => '', // Volume -> speaker
                '' => '', // Touch -> tap
                '' => '', // Phone -> call
                '' => '', // More
                '' => '', // ChevronDown
                char other => other,
            };
    });

    /// <summary>Splits text into stretches one font can draw; a character the interface font lacks takes a font of the system that has it.</summary>
    private static IEnumerable<(string Text, SKFont Font, bool Owned)> Runs(string text, SKFont font)
    {
        int start = 0;
        SKTypeface? current = null;
        for (int i = 0; i < text.Length;)
        {
            int rune = char.ConvertToUtf32(text, i);
            SKTypeface? needed = font.ContainsGlyph(rune) ? null : Fallback(rune);
            if (!ReferenceEquals(needed, current) && i > start)
            {
                yield return Run(text[start..i], font, current);
                start = i;
            }
            current = needed;
            i += char.IsSurrogatePair(text, i) ? 2 : 1;
        }
        if (start < text.Length) yield return Run(text[start..], font, current);

        static (string, SKFont, bool) Run(string part, SKFont font, SKTypeface? other) =>
            other is null ? (part, font, false) : (part, new SKFont(other, font.Size) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None }, true);
    }

    private static SKTypeface? Fallback(int rune)
    {
        lock (FALLBACKS)
        {
            if (FALLBACKS.TryGetValue(rune, out SKTypeface? known)) return known;
            return FALLBACKS[rune] = SKFontManager.Default.MatchCharacter(rune);
        }
    }

    private static float MeasureRuns(string text, SKFont font)
    {
        float width = 0;
        foreach ((string part, SKFont face, bool owned) in Runs(text, font))
        {
            width += face.MeasureText(part);
            if (owned) face.Dispose();
        }
        return width;
    }

    private void DrawRuns(string text, SKFont font, float x, float baseline)
    {
        foreach ((string part, SKFont face, bool owned) in Runs(text, font))
        {
            _canvas.DrawText(part, x, baseline, SKTextAlign.Left, face, _fill);
            x += face.MeasureText(part);
            if (owned) face.Dispose();
        }
    }

    /// <summary>Cuts a line that is too wide and ends it in an ellipsis.</summary>
    private static string Trim(string line, SKFont font, float width)
    {
        if (MeasureRuns(line, font) <= width) return line;
        string cut = line.EndsWith(ELLIPSIS, StringComparison.Ordinal) ? line[..^1] : line;
        while (cut.Length > 0)
        {
            cut = cut[..^(char.IsLowSurrogate(cut[^1]) && cut.Length > 1 ? 2 : 1)];
            if (MeasureRuns(cut.TrimEnd() + ELLIPSIS, font) <= width) return cut.TrimEnd() + ELLIPSIS;
        }
        return ELLIPSIS;
    }

    /// <summary>Breaks text at spaces so that each line fits the width; a single word that is wider stays whole.</summary>
    private static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>();
        foreach (string paragraph in text.Split('\n'))
        {
            string line = "";
            foreach (string word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && MeasureRuns(longer, font) > width)
                {
                    lines.Add(line);
                    line = word;
                }
                else line = longer;
            }
            lines.Add(line);
        }
        return lines;
    }
}
