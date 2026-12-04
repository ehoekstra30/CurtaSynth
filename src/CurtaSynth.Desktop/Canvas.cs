namespace CurtaSynth.Desktop;

/// <summary>CPU-side ARGB8888 surface the whole desktop panel is composed on.</summary>
internal sealed class Canvas(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public uint[] Pixels { get; } = new uint[width * height];

    public static uint Rgb(int r, int g, int b) => 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b;

    public static uint Lerp(uint a, uint b, float t)
    {
        int Ch(int shift) => (int)(((a >> shift) & 0xFF) + (((b >> shift) & 0xFF) - (float)((a >> shift) & 0xFF)) * t);
        return Rgb(Ch(16), Ch(8), Ch(0));
    }

    public void Clear(uint color) => Array.Fill(Pixels, color);

    public void FillRect(int x, int y, int w, int h, uint color)
    {
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
        int x1 = Math.Min(Width, x + w), y1 = Math.Min(Height, y + h);
        if (x1 <= x0) return;
        for (int yy = y0; yy < y1; yy++) Pixels.AsSpan(yy * Width + x0, x1 - x0).Fill(color);
    }

    public void FillCircle(float cx, float cy, float r, uint color)
    {
        int y0 = (int)(cy - r), y1 = (int)(cy + r);
        for (int y = y0; y <= y1; y++)
        {
            float dy = y + 0.5f - cy;
            float half = MathF.Sqrt(MathF.Max(0, r * r - dy * dy));
            int xa = (int)MathF.Round(cx - half), xb = (int)MathF.Round(cx + half);
            FillRect(xa, y, xb - xa, 1, color);
        }
    }

    public void StrokeRect(int x, int y, int w, int h, uint color)
    {
        FillRect(x, y, w, 1, color);
        FillRect(x, y + h - 1, w, 1, color);
        FillRect(x, y, 1, h, color);
        FillRect(x + w - 1, y, 1, h, color);
    }
}
