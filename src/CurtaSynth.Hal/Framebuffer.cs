namespace CurtaSynth.Hal;

/// <summary>
/// The logical screen: one byte per pixel, 0..<see cref="Panel.Levels"/>-1 brightness.
/// Hosts turn this into dots on a window or bytes on an SPI LCD.
/// </summary>
public sealed class Framebuffer
{
    public const byte Max = Panel.Levels - 1;

    public Framebuffer(int width = Panel.ScreenWidth, int height = Panel.ScreenHeight)
    {
        Width = width;
        Height = height;
        Pixels = new byte[width * height];
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    /// <summary>The colours the host shows this screen's levels in (SETTINGS COLOUR).</summary>
    public ScreenTheme Theme { get; set; } = ScreenThemes.Amber;

    public void Clear() => Array.Clear(Pixels);

    public void Set(int x, int y, byte level)
    {
        if ((uint)x < (uint)Width && (uint)y < (uint)Height) Pixels[y * Width + x] = level;
    }

    /// <summary>Brighten only: keeps the brightest of existing and new value.</summary>
    public void Plot(int x, int y, byte level)
    {
        if ((uint)x < (uint)Width && (uint)y < (uint)Height)
        {
            ref byte p = ref Pixels[y * Width + x];
            if (level > p) p = level;
        }
    }

    public void FillRect(int x, int y, int w, int h, byte level)
    {
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
        int x1 = Math.Min(Width, x + w), y1 = Math.Min(Height, y + h);
        for (int yy = y0; yy < y1; yy++)
            Pixels.AsSpan(yy * Width + x0, Math.Max(0, x1 - x0)).Fill(level);
    }

    /// <summary>Dim a region by <paramref name="amount"/> levels: phosphor decay.</summary>
    public void Fade(int x, int y, int w, int h, int amount)
    {
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
        int x1 = Math.Min(Width, x + w), y1 = Math.Min(Height, y + h);
        for (int yy = y0; yy < y1; yy++)
        {
            Span<byte> row = Pixels.AsSpan(yy * Width + x0, Math.Max(0, x1 - x0));
            for (int i = 0; i < row.Length; i++)
                row[i] = (byte)Math.Max(0, row[i] - amount);
        }
    }

    public void HLine(int x, int y, int w, byte level) => FillRect(x, y, w, 1, level);
    public void VLine(int x, int y, int h, byte level) => FillRect(x, y, 1, h, level);

    public void Rect(int x, int y, int w, int h, byte level)
    {
        HLine(x, y, w, level);
        HLine(x, y + h - 1, w, level);
        VLine(x, y, h, level);
        VLine(x + w - 1, y, h, level);
    }

    /// <summary>Bresenham line, brighten-only.</summary>
    public void Line(int x0, int y0, int x1, int y1, byte level)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        while (true)
        {
            Plot(x0, y0, level);
            if (x0 == x1 && y0 == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }
}
