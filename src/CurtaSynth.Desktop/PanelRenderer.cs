using CurtaSynth.Hal;
using CurtaSynth.Ui;

namespace CurtaSynth.Desktop;

/// <summary>
/// Draws the virtual instrument: two dot-matrix screens side by side (main on the left, second
/// on the right), each with its bank of 4 encoders underneath, the page knob and buttons in a
/// column on the right, and the piano under everything. Also owns the layout, so input
/// hit-testing lives here too.
/// </summary>
internal sealed class PanelRenderer
{
    public const int DotScale = 3;
    private const int Margin = 40;
    private const int ScreenX = Margin, ScreenY = Margin;
    private const int ScreenW = Panel.ScreenWidth * DotScale, ScreenH = Panel.ScreenHeight * DotScale;
    private const int ScreenGapX = Margin; // between the two screens
    private const int SideScreenX = ScreenX + ScreenW + ScreenGapX;
    private const int ScreensW = ScreenW * Panel.ScreenCount + ScreenGapX * (Panel.ScreenCount - 1);
    private const int ColumnX = ScreenX + ScreensW + Margin;
    private const int ButtonW = 120, ButtonH = 48;
    private const float KnobRadius = 40, RingRadius = 56;
    private const int RingDots = 24;
    private const float RingSweep = 300f * MathF.PI / 180f;

    private const int LabelY = ScreenY + ScreenH + 18;
    private const int KnobCenterY = LabelY + 34 + (int)RingRadius;
    private const int PianoX = ScreenX, PianoY = KnobCenterY + (int)RingRadius + 30;
    private const int PianoW = ScreensW, PianoH = 120;
    private const int BlackKeyW = 48, BlackKeyH = PianoH * 62 / 100;
    private static readonly int WhiteKeyW = PianoW / PianoLayout.WhiteKeyCount;
    private const int LegendY = PianoY + PianoH + 20;

    public const int CanvasWidth = ColumnX + ButtonW + Margin;
    public const int CanvasHeight = LegendY + 14 + 22;

    // Colours. The screens take theirs from the theme each framebuffer carries (SETTINGS COLOUR).
    private static readonly uint Body = Canvas.Rgb(24, 24, 27);
    private static readonly uint Bezel = Canvas.Rgb(6, 6, 7);
    private static readonly uint LedOn = Canvas.Rgb(225, 235, 255);
    private static readonly uint LedOff = Canvas.Rgb(48, 48, 54);
    private static readonly uint KnobOuter = Canvas.Rgb(58, 58, 64);
    private static readonly uint KnobInner = Canvas.Rgb(120, 120, 130);
    private static readonly uint Legend = Canvas.Rgb(150, 150, 158);
    private static readonly uint Accent = Canvas.Rgb(235, 80, 50);
    private static readonly uint WhiteKey = Canvas.Rgb(186, 186, 192);
    private static readonly uint BlackKey = Canvas.Rgb(30, 30, 34);
    private static readonly uint KeyEdge = Canvas.Rgb(12, 12, 14);

    // Labels are the UI's to change (DesktopPanel.Buttons); these are for buttons it never mentions.
    private static readonly (PanelButton Button, string Label)[] Buttons =
    [
        (PanelButton.Menu, "MENU"),
        (PanelButton.Shift, "SHIFT"),
        (PanelButton.OctaveDown, "OCT -"),
        (PanelButton.OctaveUp, "OCT +"),
        (PanelButton.Play, "PLAY"),
        (PanelButton.Record, ""),
        (PanelButton.Track, ""),
        (PanelButton.Pattern, ""),
        (PanelButton.Keys, ""),
    ];

    private const int PadColumns = 8, PadRows = Panel.PadCount / PadColumns, PadGap = 8;
    private const int PadW = (PianoW + PadGap) / PadColumns - PadGap, PadH = (PianoH + PadGap) / PadRows - PadGap;

    private readonly uint[] _dotPalette = new uint[Panel.Levels];
    private readonly uint[] _gapPalette = new uint[Panel.Levels];
    private ScreenTheme? _paletteTheme;
    private uint _dotOn;

    private static uint Rgb(Rgb c) => Canvas.Rgb(c.R, c.G, c.B);

    /// <summary>Builds the level → colour tables for a theme (only when the theme changes).</summary>
    private void UsePalette(ScreenTheme theme)
    {
        if (ReferenceEquals(theme, _paletteTheme)) return;
        _paletteTheme = theme;
        uint off = Rgb(theme.Off), on = Rgb(theme.On), gap = Rgb(theme.Gap);
        _dotOn = on;
        for (int i = 0; i < Panel.Levels; i++)
        {
            float t = MathF.Pow(i / (float)(Panel.Levels - 1), theme.Curve);
            _dotPalette[i] = Canvas.Lerp(off, on, t);
            _gapPalette[i] = Canvas.Lerp(gap, on, t * 0.22f); // faint bleed between dots
        }
    }

    private static int ScreenLeft(int screen) => ScreenX + screen * (ScreenW + ScreenGapX);

    /// <summary>Parameter knobs sit under their on-screen cells; the page knob sits under the button column.</summary>
    public static (float X, float Y) KnobCenter(int index)
    {
        if (index == Panel.PageEncoder) return (ColumnX + ButtonW / 2f, KnobCenterY);
        int screen = index / Panel.EncodersPerScreen, cell = index % Panel.EncodersPerScreen;
        return (ScreenLeft(screen) + ScreenW / (float)Panel.EncodersPerScreen * (cell + 0.5f), KnobCenterY);
    }

    public static int HitKnob(float x, float y)
    {
        for (int i = 0; i < Panel.EncoderCount; i++)
        {
            var (cx, cy) = KnobCenter(i);
            float dx = x - cx, dy = y - cy;
            if (dx * dx + dy * dy <= (RingRadius + 8) * (RingRadius + 8)) return i;
        }
        return -1;
    }

    private static (int X, int Y) ButtonPos(int i) => (ColumnX, ScreenY + i * (ButtonH + 20));

    public static PanelButton? HitButton(float x, float y)
    {
        for (int i = 0; i < Buttons.Length; i++)
        {
            var (bx, by) = ButtonPos(i);
            if (x >= bx && x < bx + ButtonW && y >= by && y < by + ButtonH) return Buttons[i].Button;
        }
        return null;
    }

    /// <summary>The pads sit where the piano is, two rows of 8.</summary>
    private static (int X, int Y) PadPos(int pad) =>
        (PianoX + pad % PadColumns * (PadW + PadGap), PianoY + pad / PadColumns * (PadH + PadGap));

    public static int HitPad(float x, float y)
    {
        for (int i = 0; i < Panel.PadCount; i++)
        {
            var (px, py) = PadPos(i);
            if (x >= px && x < px + PadW && y >= py && y < py + PadH) return i;
        }
        return -1;
    }

    /// <summary>Screen rectangle of piano key <paramref name="index"/> (see <see cref="PianoLayout.Keys"/>).</summary>
    private static (int X, int Y, int W, int H) KeyRect(int index)
    {
        int whitesBefore = 0;
        for (int i = 0; i < index; i++) if (!PianoLayout.Keys[i].Black) whitesBefore++;
        return PianoLayout.Keys[index].Black
            ? (PianoX + whitesBefore * WhiteKeyW - BlackKeyW / 2, PianoY, BlackKeyW, BlackKeyH)
            : (PianoX + whitesBefore * WhiteKeyW, PianoY, WhiteKeyW, PianoH);
    }

    public static int HitPianoKey(float x, float y)
    {
        // Black keys sit on top, so test them first.
        foreach (bool black in (ReadOnlySpan<bool>)[true, false])
            for (int i = 0; i < PianoLayout.Keys.Length; i++)
            {
                if (PianoLayout.Keys[i].Black != black) continue;
                var (kx, ky, kw, kh) = KeyRect(i);
                if (x >= kx && x < kx + kw && y >= ky && y < ky + kh) return i;
            }
        return -1;
    }

    public void Draw(Canvas c, Framebuffer fb, Framebuffer side, DesktopPanel panel, bool shiftActive, ReadOnlySpan<bool> keysDown)
    {
        c.Clear(Body);
        DrawScreen(c, fb, ScreenLeft(0));
        DrawScreen(c, side, ScreenLeft(1));
        for (int i = 0; i < Panel.EncoderCount; i++) DrawKnob(c, i, panel.Rings[i], panel.Labels[i]);
        for (int i = 0; i < Buttons.Length; i++)
        {
            var (lit, label) = panel.Buttons.TryGetValue(Buttons[i].Button, out var shown) ? shown : (false, Buttons[i].Label);
            if (label.Length > 0) DrawButton(c, i, label, lit || (Buttons[i].Button == PanelButton.Shift && shiftActive));
        }
        if (panel.PadsActive)
        {
            for (int i = 0; i < Panel.PadCount; i++) DrawPad(c, i, panel.Pads[i].Level, panel.Pads[i].Label);
            DrawText(c, ScreenX, LegendY,
                "PADS 1-8 Q-I  KNOBS A/S D/F G/H J/K, PUSH Z C B M (CTRL 5-8)  PAGE L/; .  ENTER REC (SHIFT LIVE)  X TRACK  V PATTERN  N KEYS  UP/DN BAR  SPACE PLAY",
                2, Legend);
            return;
        }
        DrawPiano(c, keysDown);
        DrawText(c, ScreenX, LegendY,
            "PIANO Q-] 2-=   KNOBS 1-4 A/S D/F G/H J/K, 5-8 SAME WITH CTRL   PAGE L/;   PUSH Z C B M . (CTRL 5-8)   SHIFT FINE   OCT UP/DN   TAB MENU   SPACE PLAY",
            2, Legend);
    }

    private void DrawScreen(Canvas c, Framebuffer fb, int screenX)
    {
        UsePalette(fb.Theme);
        c.FillRect(screenX - 10, ScreenY - 10, ScreenW + 20, ScreenH + 20, Bezel);
        uint[] px = c.Pixels;
        for (int sy = 0; sy < fb.Height; sy++)
        {
            for (int sx = 0; sx < fb.Width; sx++)
            {
                byte level = fb.Pixels[sy * fb.Width + sx];
                uint dot = _dotPalette[level], gap = _gapPalette[level];
                int o = (ScreenY + sy * DotScale) * c.Width + screenX + sx * DotScale;
                // 2x2 dot + 1px gap to the right and below: the dot-matrix grid.
                px[o] = dot; px[o + 1] = dot; px[o + 2] = gap;
                o += c.Width;
                px[o] = dot; px[o + 1] = dot; px[o + 2] = gap;
                o += c.Width;
                px[o] = gap; px[o + 1] = gap; px[o + 2] = gap;
            }
        }
    }

    private static void DrawKnob(Canvas c, int index, float position, string label)
    {
        var (cx, cy) = KnobCenter(index);
        DrawTextCentered(c, (int)cx, LabelY, label, 2, Legend);

        int lit = position < 0 ? -1 : (int)MathF.Round(position * (RingDots - 1));
        for (int d = 0; d < RingDots; d++)
        {
            // Sweep from 7 o'clock to 5 o'clock, clockwise.
            float a = MathF.PI / 2 + (MathF.PI * 2 - RingSweep) / 2 + RingSweep * d / (RingDots - 1);
            float x = cx + MathF.Cos(a) * RingRadius, y = cy + MathF.Sin(a) * RingRadius;
            c.FillCircle(x, y, 3.2f, d <= lit ? LedOn : LedOff);
        }
        c.FillCircle(cx, cy, KnobRadius, KnobOuter);
        c.FillCircle(cx, cy, KnobRadius - 7, KnobInner);
        c.FillCircle(cx, cy, KnobRadius - 20, Canvas.Lerp(KnobInner, Canvas.Rgb(255, 255, 255), 0.25f));
    }

    private void DrawPiano(Canvas c, ReadOnlySpan<bool> keysDown)
    {
        foreach (bool black in (ReadOnlySpan<bool>)[false, true])
            for (int i = 0; i < PianoLayout.Keys.Length; i++)
            {
                var (_, label, isBlack) = PianoLayout.Keys[i];
                if (isBlack != black) continue;
                var (x, y, w, h) = KeyRect(i);
                bool down = i < keysDown.Length && keysDown[i];
                uint fill = down ? _dotOn : black ? BlackKey : WhiteKey;
                c.FillRect(x, y, w, h, KeyEdge);
                c.FillRect(x + 2, y, w - 4, h - 2, fill);
                uint ink = down ? KeyEdge : black ? Legend : Canvas.Rgb(70, 70, 76);
                DrawTextCentered(c, x + w / 2, y + h - 26, label, 2, ink);
            }
    }

    private void DrawPad(Canvas c, int pad, byte level, string label)
    {
        var (x, y) = PadPos(pad);
        float t = level / (float)(Panel.Levels - 1);
        c.FillRect(x, y, PadW, PadH, KeyEdge);
        c.FillRect(x + 3, y + 3, PadW - 6, PadH - 6, label.Length == 0 ? Canvas.Rgb(20, 20, 22) : Canvas.Lerp(Canvas.Rgb(44, 44, 50), _dotOn, t * t));
        // The computer key in the corner, as on the piano keys.
        uint ink = t > 0.6f ? KeyEdge : Legend;
        DrawText(c, x + 10, y + 10, pad < PadColumns ? $"{pad + 1}" : "QWERTYUI"[pad - PadColumns].ToString(), 1, ink);
        DrawTextCentered(c, x + PadW / 2, y + PadH / 2 - 7, label, 2, ink);
    }

    private static void DrawButton(Canvas c, int index, string label, bool lit)
    {
        var (x, y) = ButtonPos(index);
        c.FillRect(x, y, ButtonW, ButtonH, lit ? Accent : Canvas.Rgb(38, 38, 42));
        c.StrokeRect(x, y, ButtonW, ButtonH, Canvas.Rgb(70, 70, 76));
        DrawTextCentered(c, x + ButtonW / 2, y + ButtonH / 2 - 7, label, 2, lit ? Canvas.Rgb(255, 255, 255) : Legend);
    }

    private static void DrawText(Canvas c, int x, int y, string text, int scale, uint color) =>
        DotFont.Rasterize(text, scale, (dx, dy) => c.FillRect(x + dx, y + dy, 1, 1, color));

    private static void DrawTextCentered(Canvas c, int cx, int y, string text, int scale, uint color) =>
        DrawText(c, cx - DotFont.Measure(text, scale) / 2, y, text, scale, color);
}
