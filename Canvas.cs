using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// A drawing surface with per-pixel transparency, drawn with GDI+. A layered window shows it
/// directly from <see cref="Dc"/>. Coordinates are in 96-DPI units; the DPI scale is applied once.
/// Colors are 0xAARRGGBB.
/// </summary>
internal sealed unsafe class Canvas : IDisposable
{
    public const int ALIGN_NEAR = 0;
    public const int ALIGN_CENTER = 1;
    public const int ALIGN_FAR = 2;

    private static readonly Guid PNG_ENCODER = new("557CF406-1A04-11D3-9A73-0000F81EF32E");
    private static readonly string[] FONT_FAMILIES = ["Segoe UI Variable Display", "Segoe UI"];
    private const string SEMIBOLD_FAMILY = "Segoe UI Semibold";
    // Windows' own icon font; the second name is what Windows 10 has.
    private static readonly string[] ICON_FAMILIES = ["Segoe Fluent Icons", "Segoe MDL2 Assets"];
    private static bool _gdiplusStarted;

    private nint _oldBitmap, _dib, _bitmap, _graphics, _brush, _pen, _path, _format;
    private readonly void* _bits;
    private readonly float _scale;
    private readonly Dictionary<(float Size, int Face), nint> _fonts = [];

    public int Width { get; }
    public int Height { get; }

    /// <summary>Memory device context holding the pixels, for UpdateLayeredWindow.</summary>
    public nint Dc { get; private set; }

    /// <param name="width">Width in device pixels.</param>
    /// <param name="height">Height in device pixels.</param>
    /// <param name="scale">Device pixels per 96-DPI unit.</param>
    public Canvas(int width, int height, float scale)
    {
        StartGdiplus();
        Width = width;
        Height = height;
        _scale = scale;

        // Top-down, premultiplied: the layout UpdateLayeredWindow expects.
        var header = new BITMAPINFOHEADER
        {
            Size = (uint)sizeof(BITMAPINFOHEADER), Width = width, Height = -height, Planes = 1, BitCount = 32,
        };
        void* bits;
        Dc = CreateCompatibleDC(0);
        _dib = CreateDIBSection(Dc, &header, 0, &bits, 0, 0);
        if (Dc == 0 || _dib == 0) throw new InvalidOperationException("could not create the drawing surface");
        _bits = bits;
        _oldBitmap = SelectObject(Dc, _dib);

        nint bitmap, graphics, brush, pen, path, format;
        Check(GdipCreateBitmapFromScan0(width, height, width * 4, PIXEL_FORMAT_32BPP_PARGB, bits, &bitmap));
        _bitmap = bitmap;
        Check(GdipGetImageGraphicsContext(bitmap, &graphics));
        _graphics = graphics;
        GdipSetSmoothingMode(graphics, SMOOTHING_ANTIALIAS);
        GdipSetPixelOffsetMode(graphics, PIXEL_OFFSET_HALF);
        // ClearType cannot be used on a transparent surface.
        GdipSetTextRenderingHint(graphics, TEXT_ANTIALIAS);
        GdipScaleWorldTransform(graphics, scale, scale, 0);

        Check(GdipCreateSolidFill(0, &brush));
        _brush = brush;
        Check(GdipCreatePen1(0, 1, UNIT_PIXEL, &pen));
        _pen = pen;
        GdipSetPenLineCap197819(pen, LINE_CAP_ROUND, LINE_CAP_ROUND, LINE_CAP_ROUND);
        Check(GdipCreatePath(0, &path));
        _path = path;
        Check(GdipStringFormatGetGenericTypographic(&format));
        _format = format;
        GdipSetStringFormatFlags(format, STRING_FORMAT_NO_WRAP);
        GdipSetStringFormatTrimming(format, STRING_TRIMMING_ELLIPSIS);
        GdipSetStringFormatLineAlign(format, ALIGN_CENTER);
    }

    public void Clear(uint color = 0) => GdipGraphicsClear(_graphics, color);

    /// <summary>Replaces every pixel with those of another canvas of the same size.</summary>
    public void CopyFrom(Canvas source)
    {
        if (source.Width != Width || source.Height != Height) throw new ArgumentException("canvas sizes differ", nameof(source));
        long bytes = (long)Width * Height * 4;
        Buffer.MemoryCopy(source._bits, _bits, bytes, bytes);
    }

    /// <summary>Creates a font that lives as long as this canvas.</summary>
    /// <param name="size">Height in 96-DPI units.</param>
    public nint Font(float size, bool semibold)
    {
        if (_fonts.TryGetValue((size, semibold ? 1 : 0), out nint font)) return font;

        nint family = 0;
        if (semibold) GdipCreateFontFamilyFromName(SEMIBOLD_FAMILY, 0, &family);
        // Without the semibold face, bold of the regular one is the closest thing.
        int style = semibold && family == 0 ? FONT_BOLD : FONT_REGULAR;
        return _fonts[(size, semibold ? 1 : 0)] = CreateFont(family, FONT_FAMILIES, size, style);
    }

    /// <summary>A font whose characters are Windows' interface icons; it lives as long as this canvas.</summary>
    public nint IconFont(float size) =>
        _fonts.TryGetValue((size, 2), out nint font) ? font : _fonts[(size, 2)] = CreateFont(0, ICON_FAMILIES, size, FONT_REGULAR);

    /// <summary>Draws text vertically centered in the box; too long text ends in an ellipsis.</summary>
    /// <param name="wrap">True lets the text use as many lines as fit in the box.</param>
    public void Text(string text, nint font, float x, float y, float width, float height, uint color, int align = ALIGN_NEAR, bool wrap = false)
    {
        if (color >> 24 == 0 || text.Length == 0) return;
        var layout = new RECTF { X = x, Y = y, Width = width, Height = height };
        GdipSetSolidFillColor(_brush, color);
        GdipSetStringFormatAlign(_format, align);
        if (wrap) GdipSetStringFormatFlags(_format, 0);
        fixed (char* p = text) GdipDrawString(_graphics, p, text.Length, font, &layout, _format, _brush);
        if (wrap) GdipSetStringFormatFlags(_format, STRING_FORMAT_NO_WRAP);
    }

    /// <summary>The width one line of text takes, in 96-DPI units.</summary>
    public float Measure(string text, nint font)
    {
        var layout = new RECTF { Width = 4096, Height = 256 };
        RECTF bounds;
        fixed (char* p = text) GdipMeasureString(_graphics, p, text.Length, font, &layout, _format, &bounds, null, null);
        return bounds.Width;
    }

    public void FillRoundRect(float x, float y, float width, float height, float radius, uint color)
    {
        RoundRectPath(x, y, width, height, radius);
        GdipSetSolidFillColor(_brush, color);
        GdipFillPath(_graphics, _brush, _path);
    }

    /// <summary>Fills a rounded rectangle with a color that changes from its top edge to its bottom edge.</summary>
    public void FillRoundRect(float x, float y, float width, float height, float radius, uint top, uint bottom)
    {
        // One unit larger than the shape, so the gradient's own edges never show inside it.
        var area = new RECTF { X = x - 1, Y = y - 1, Width = width + 2, Height = height + 2 };
        nint gradient;
        if (GdipCreateLineBrushFromRect(&area, top, bottom, LINEAR_GRADIENT_VERTICAL, WRAP_TILE_FLIP_XY, &gradient) != 0) return;
        RoundRectPath(x, y, width, height, radius);
        GdipFillPath(_graphics, gradient, _path);
        GdipDeleteBrush(gradient);
    }

    /// <summary>
    /// Fills an ellipse with a color that changes from a point inside it to its edge: the way light
    /// falls on something round, or, with <paramref name="soft"/>, a glow or shadow without an edge.
    /// </summary>
    /// <param name="focusX">Where the inner color sits, as a fraction of the width from the left.</param>
    /// <param name="focusY">The same from the top.</param>
    public void FillEllipse(float x, float y, float width, float height, float focusX, float focusY, uint inner, uint outer, bool soft = false)
    {
        // GDI+ leaves the rim of this kind of fill jagged; a plain ellipse in the rim's color
        // gives the smooth edge, and the shading goes just inside it.
        if (outer >> 24 == 0xFF)
        {
            FillEllipse(x, y, width, height, outer);
            (x, y, width, height) = (x + 1.5f, y + 1.5f, width - 3, height - 3);
        }
        GdipResetPath(_path);
        GdipAddPathEllipse(_path, x, y, width, height);
        nint gradient;
        if (GdipCreatePathGradientFromPath(_path, &gradient) != 0) return;
        var focus = new POINTF { X = x + width * focusX, Y = y + height * focusY };
        int count = 1;
        GdipSetPathGradientCenterPoint(gradient, &focus);
        GdipSetPathGradientCenterColor(gradient, inner);
        GdipSetPathGradientSurroundColorsWithCount(gradient, &outer, &count);
        if (soft) GdipSetPathGradientSigmaBlend(gradient, 1, 1);
        GdipFillPath(_graphics, gradient, _path);
        GdipDeleteBrush(gradient);
    }

    public void StrokeRoundRect(float x, float y, float width, float height, float radius, float stroke, uint color)
    {
        RoundRectPath(x, y, width, height, radius);
        SetPen(stroke, color);
        GdipDrawPath(_graphics, _pen, _path);
    }

    public void FillRect(float x, float y, float width, float height, uint color)
    {
        GdipSetSolidFillColor(_brush, color);
        GdipFillRectangle(_graphics, _brush, x, y, width, height);
    }

    public void FillCircle(float centerX, float centerY, float radius, uint color) =>
        FillEllipse(centerX - radius, centerY - radius, radius * 2, radius * 2, color);

    public void FillEllipse(float x, float y, float width, float height, uint color)
    {
        if (color >> 24 == 0) return;
        GdipSetSolidFillColor(_brush, color);
        GdipFillEllipse(_graphics, _brush, x, y, width, height);
    }

    public void StrokeCircle(float centerX, float centerY, float radius, float stroke, uint color)
    {
        if (color >> 24 == 0) return;
        SetPen(stroke, color);
        GdipDrawEllipse(_graphics, _pen, centerX - radius, centerY - radius, radius * 2, radius * 2);
    }

    public void StrokeEllipse(float x, float y, float width, float height, float stroke, uint color)
    {
        SetPen(stroke, color);
        GdipDrawEllipse(_graphics, _pen, x, y, width, height);
    }

    /// <summary>Makes an ellipse fully transparent again, whatever was drawn there.</summary>
    public void EraseEllipse(float x, float y, float width, float height)
    {
        GdipSetCompositingMode(_graphics, COMPOSITING_SOURCE_COPY);
        GdipSetSolidFillColor(_brush, 0);
        GdipFillEllipse(_graphics, _brush, x, y, width, height);
        GdipSetCompositingMode(_graphics, COMPOSITING_SOURCE_OVER);
    }

    /// <summary>Draws part of a circle with round ends; angles in degrees, clockwise, 0 pointing right.</summary>
    public void Arc(float centerX, float centerY, float radius, float start, float sweep, float stroke, uint color)
    {
        if (sweep <= 0) return;
        SetPen(stroke, color);
        GdipDrawArc(_graphics, _pen, centerX - radius, centerY - radius, radius * 2, radius * 2, start, sweep);
    }

    /// <summary>Remembers the current transform; pass the result to <see cref="Restore"/>.</summary>
    public uint Save()
    {
        uint state;
        GdipSaveGraphics(_graphics, &state);
        return state;
    }

    public void Restore(uint state) => GdipRestoreGraphics(_graphics, state);

    public void Translate(float dx, float dy) => GdipTranslateWorldTransform(_graphics, dx, dy, 0);

    public void Scale(float sx, float sy) => GdipScaleWorldTransform(_graphics, sx, sy, 0);

    public void Rotate(float degrees) => GdipRotateWorldTransform(_graphics, degrees, 0);

    /// <summary>Copies another canvas onto this one at its own size.</summary>
    public void DrawCanvas(Canvas source, int x, int y) =>
        GdipDrawImageRectI(_graphics, source._bitmap, x, y, source.Width, source.Height);

    /// <summary>
    /// Puts a picture drawn at this canvas's scale onto it, pixel for pixel, with its top left
    /// corner at a place given in 96-DPI units. Much cheaper than drawing the picture again.
    /// </summary>
    public void Stamp(Canvas picture, float x, float y)
    {
        uint state = Save();
        GdipResetWorldTransform(_graphics);
        GdipDrawImageRectI(_graphics, picture._bitmap, (int)MathF.Round(x * _scale), (int)MathF.Round(y * _scale), picture.Width, picture.Height);
        Restore(state);
    }

    /// <summary>Makes a layered window show this surface at a place on screen, with an overall opacity.</summary>
    /// <param name="dirty">The only part of the surface that changed since the last call, in pixels; null takes all of it.</param>
    /// <returns>False when Windows refused; the last error says why.</returns>
    public bool ShowOn(nint window, int x, int y, byte opacity, RECT* dirty = null)
    {
        var position = new POINT { X = x, Y = y };
        var size = new SIZE { Cx = Width, Cy = Height };
        var origin = new POINT();
        var blend = new BLENDFUNCTION { SourceConstantAlpha = opacity, AlphaFormat = AC_SRC_ALPHA };
        var info = new UPDATELAYEREDWINDOWINFO
        {
            Size = (uint)sizeof(UPDATELAYEREDWINDOWINFO), Position = &position, WindowSize = &size, Source = Dc,
            SourcePosition = &origin, Blend = &blend, Flags = ULW_ALPHA, Dirty = dirty,
        };
        return UpdateLayeredWindowIndirect(window, &info) != 0;
    }

    public void SavePng(string path)
    {
        Guid encoder = PNG_ENCODER;
        fixed (char* p = path) Check(GdipSaveImageToFile(_bitmap, p, &encoder, null));
    }

    /// <summary>Makes an icon from the surface; the caller destroys it with DestroyIcon.</summary>
    public nint ToIcon()
    {
        nint icon;
        Check(GdipCreateHICONFromBitmap(_bitmap, &icon));
        return icon;
    }

    public void Dispose()
    {
        foreach (nint font in _fonts.Values) GdipDeleteFont(font);
        _fonts.Clear();
        if (_format != 0) GdipDeleteStringFormat(_format);
        if (_path != 0) GdipDeletePath(_path);
        if (_pen != 0) GdipDeletePen(_pen);
        if (_brush != 0) GdipDeleteBrush(_brush);
        if (_graphics != 0) GdipDeleteGraphics(_graphics);
        if (_bitmap != 0) GdipDisposeImage(_bitmap);
        _format = _path = _pen = _brush = _graphics = _bitmap = 0;
        if (Dc != 0)
        {
            SelectObject(Dc, _oldBitmap);
            DeleteDC(Dc);
            Dc = 0;
        }
        if (_dib != 0) DeleteObject(_dib);
        _dib = 0;
    }

    private void RoundRectPath(float x, float y, float width, float height, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(width, height));
        GdipResetPath(_path);
        GdipAddPathArc(_path, x, y, d, d, 180, 90);
        GdipAddPathArc(_path, x + width - d, y, d, d, 270, 90);
        GdipAddPathArc(_path, x + width - d, y + height - d, d, d, 0, 90);
        GdipAddPathArc(_path, x, y + height - d, d, d, 90, 90);
        GdipClosePathFigure(_path);
    }

    private void SetPen(float stroke, uint color)
    {
        GdipSetPenWidth(_pen, stroke);
        GdipSetPenColor(_pen, color);
    }

    /// <param name="family">A family that was already found, or 0 to take the first of <paramref name="names"/> that exists.</param>
    private static nint CreateFont(nint family, string[] names, float size, int style)
    {
        for (int i = 0; family == 0 && i < names.Length; i++) GdipCreateFontFamilyFromName(names[i], 0, &family);
        if (family == 0) throw new InvalidOperationException($"no font: {names[0]}");
        nint font;
        int status = GdipCreateFont(family, size, style, UNIT_PIXEL, &font);
        GdipDeleteFontFamily(family);
        Check(status);
        return font;
    }

    private static void StartGdiplus()
    {
        if (_gdiplusStarted) return;
        var input = new GDIPLUS_STARTUP_INPUT { Version = 1 };
        nuint token;
        Check(GdiplusStartup(&token, &input, null));
        _gdiplusStarted = true;
    }

    private static void Check(int status)
    {
        if (status != 0) throw new InvalidOperationException($"GDI+ status {status}");
    }
}
