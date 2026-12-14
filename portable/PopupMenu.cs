using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// The list a settings row opens when its values are too many to lie side by side. Windows shows its
/// own popup menu there; Avalonia has none without a theme, so this draws one with the app's colours.
/// </summary>
internal static class PopupMenu
{
    private const float ROW_HEIGHT = 32, SEPARATOR_HEIGHT = 9, EDGE = 4, RADIUS = 8, FONT = 13;
    private const float MARK_WIDTH = 30, RIGHT_PADDING = 18, MIN_WIDTH = 120;
    // "CheckMark" in Segoe Fluent Icons.
    private const string CHECKED_GLYPH = "";

    /// <summary>Shows the items and waits until one is picked or the list is left.</summary>
    /// <returns>The picked item's id, or 0.</returns>
    public static int Pick(IReadOnlyList<(uint Flags, nuint Id, string? Text)> items, int x, int y, bool rightAligned, bool bottomAligned)
    {
        float scale = GetDpiForSystem() / 96f;
        float width = MIN_WIDTH, height = 2 * EDGE;
        using (var probe = new Canvas(1, 1, scale))
        {
            nint font = probe.Font(FONT, semibold: false);
            foreach ((uint flags, _, string? text) in items)
            {
                bool separator = (flags & MF_SEPARATOR) != 0;
                height += separator ? SEPARATOR_HEIGHT : ROW_HEIGHT;
                if (!separator) width = Math.Max(width, MARK_WIDTH + probe.Measure(text ?? "", font) + RIGHT_PADDING);
            }
        }
        int pixelWidth = (int)MathF.Ceiling((width + 2 * Scene.MARGIN) * scale), pixelHeight = (int)MathF.Ceiling((height + 2 * Scene.MARGIN) * scale);
        int margin = (int)(Scene.MARGIN * scale);
        int left = (rightAligned ? x - pixelWidth + margin : x - margin), top = (bottomAligned ? y - pixelHeight + margin : y - margin);

        int picked = 0;
        var frame = new DispatcherFrame();
        var window = new MenuWindow(items, width, height, scale, pixelWidth, pixelHeight, id => picked = id);
        window.Closed += (_, _) => frame.Continue = false;
        window.Position = new PixelPoint(left, top);
        window.Show();
        window.Activate();
        Dispatcher.UIThread.PushFrame(frame);
        return picked;
    }

    private sealed class MenuWindow : Window
    {
        private readonly IReadOnlyList<(uint Flags, nuint Id, string? Text)> _items;
        private readonly float _width, _height, _scale;
        private readonly Action<int> _pick;
        private readonly Canvas _canvas;
        private readonly PictureView _picture = new();
        private int _hot = -1;
        private bool _closing, _pressed;

        public MenuWindow(IReadOnlyList<(uint Flags, nuint Id, string? Text)> items, float width, float height, float scale, int pixelWidth, int pixelHeight, Action<int> pick)
        {
            (_items, _width, _height, _scale, _pick) = (items, width, height, scale, pick);
            WindowDecorations = WindowDecorations.None;
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
            Background = null;
            Topmost = true;
            ShowInTaskbar = false;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Width, Height) = (pixelWidth / scale, pixelHeight / scale);
            _canvas = new Canvas(pixelWidth, pixelHeight, scale);
            Content = _picture;
            Draw();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            int over = ItemAt(e.GetPosition(this));
            if (over == _hot) return;
            _hot = over;
            Draw();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            _pressed = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            // The release of the very click that opened the list is not a pick.
            if (!_pressed) return;
            int over = ItemAt(e.GetPosition(this));
            if (over >= 0) _pick((int)_items[over].Id);
            Leave();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.Key)
            {
                case Key.Escape:
                    Leave();
                    break;
                case Key.Up or Key.Down:
                    int step = e.Key == Key.Down ? 1 : -1, next = _hot;
                    for (int tries = 0; tries < _items.Count; tries++)
                    {
                        next = next < 0 ? (step > 0 ? 0 : _items.Count - 1) : (next + step + _items.Count) % _items.Count;
                        if (Usable(next)) break;
                    }
                    _hot = Usable(next) ? next : -1;
                    Draw();
                    break;
                case Key.Enter or Key.Space when _hot >= 0:
                    _pick((int)_items[_hot].Id);
                    Leave();
                    break;
            }
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsActiveProperty && change.NewValue is false && IsVisible) Leave();
        }

        protected override void OnClosed(EventArgs e)
        {
            _picture.Dispose();
            _canvas.Dispose();
            base.OnClosed(e);
        }

        private void Leave()
        {
            if (_closing) return;
            _closing = true;
            Close();
        }

        private bool Usable(int index) => index >= 0 && (_items[index].Flags & (MF_SEPARATOR | MF_GRAYED)) == 0 && _items[index].Id != 0;

        private int ItemAt(Point point)
        {
            float x = (float)point.X - Scene.MARGIN, y = (float)point.Y - Scene.MARGIN - EDGE;
            if (x < 0 || x >= _width) return -1;
            for (int i = 0; i < _items.Count; i++)
            {
                float rowHeight = (_items[i].Flags & MF_SEPARATOR) != 0 ? SEPARATOR_HEIGHT : ROW_HEIGHT;
                if (y >= 0 && y < rowHeight) return Usable(i) ? i : -1;
                y -= rowHeight;
            }
            return -1;
        }

        private void Draw()
        {
            Canvas canvas = _canvas;
            Look look = Palette.CurrentLook();
            Palette palette = Palette.For(look);
            uint accent = Palette.Accent(look);
            canvas.Clear();
            Scene.DrawSurface(canvas, Scene.MARGIN, Scene.MARGIN, _width, _height, RADIUS, palette);
            nint font = canvas.Font(FONT, semibold: false), icons = canvas.IconFont(FONT);
            float y = Scene.MARGIN + EDGE;
            for (int i = 0; i < _items.Count; i++)
            {
                (uint flags, _, string? text) = _items[i];
                if ((flags & MF_SEPARATOR) != 0)
                {
                    canvas.FillRect(Scene.MARGIN + EDGE, y + SEPARATOR_HEIGHT / 2, _width - 2 * EDGE, 1, palette.Track);
                    y += SEPARATOR_HEIGHT;
                    continue;
                }
                if (i == _hot) canvas.FillRoundRect(Scene.MARGIN + EDGE, y, _width - 2 * EDGE, ROW_HEIGHT, RADIUS - EDGE, palette.Hover);
                if ((flags & MF_CHECKED) != 0) canvas.Text(CHECKED_GLYPH, icons, Scene.MARGIN, y, MARK_WIDTH, ROW_HEIGHT, Scene.Readable(accent, palette), Canvas.ALIGN_CENTER);
                canvas.Text(text ?? "", font, Scene.MARGIN + MARK_WIDTH, y, _width - MARK_WIDTH - EDGE, ROW_HEIGHT, (flags & MF_GRAYED) != 0 ? palette.Secondary : palette.Text);
                y += ROW_HEIGHT;
            }
            _picture.Take(canvas, canvas.Width, canvas.Height, byte.MaxValue);
        }
    }
}
