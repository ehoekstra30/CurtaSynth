using CurtaSynth.Hal;

namespace CurtaSynth.Ui;

/// <summary>
/// 5x7 dot-matrix font. Lowercase renders as uppercase, like most character LCDs.
/// Glyphs are written as row art ('#' = lit) so they are easy to edit.
/// </summary>
public static class DotFont
{
    public const int GlyphWidth = 5;
    public const int GlyphHeight = 7;
    public const int Advance = GlyphWidth + 1;

    private static readonly Dictionary<char, byte[]> Glyphs = Build(new()
    {
        [' '] = "..... ..... ..... ..... ..... ..... .....",
        ['A'] = ".###. #...# #...# ##### #...# #...# #...#",
        ['B'] = "####. #...# #...# ####. #...# #...# ####.",
        ['C'] = ".###. #...# #.... #.... #.... #...# .###.",
        ['D'] = "####. #...# #...# #...# #...# #...# ####.",
        ['E'] = "##### #.... #.... ####. #.... #.... #####",
        ['F'] = "##### #.... #.... ####. #.... #.... #....",
        ['G'] = ".###. #...# #.... #.### #...# #...# .####",
        ['H'] = "#...# #...# #...# ##### #...# #...# #...#",
        ['I'] = ".###. ..#.. ..#.. ..#.. ..#.. ..#.. .###.",
        ['J'] = "..### ...#. ...#. ...#. ...#. #..#. .##..",
        ['K'] = "#...# #..#. #.#.. ##... #.#.. #..#. #...#",
        ['L'] = "#.... #.... #.... #.... #.... #.... #####",
        ['M'] = "#...# ##.## #.#.# #.#.# #...# #...# #...#",
        ['N'] = "#...# #...# ##..# #.#.# #..## #...# #...#",
        ['O'] = ".###. #...# #...# #...# #...# #...# .###.",
        ['P'] = "####. #...# #...# ####. #.... #.... #....",
        ['Q'] = ".###. #...# #...# #...# #.#.# #..#. .##.#",
        ['R'] = "####. #...# #...# ####. #.#.. #..#. #...#",
        ['S'] = ".#### #.... #.... .###. ....# ....# ####.",
        ['T'] = "##### ..#.. ..#.. ..#.. ..#.. ..#.. ..#..",
        ['U'] = "#...# #...# #...# #...# #...# #...# .###.",
        ['V'] = "#...# #...# #...# #...# #...# .#.#. ..#..",
        ['W'] = "#...# #...# #...# #.#.# #.#.# #.#.# .#.#.",
        ['X'] = "#...# #...# .#.#. ..#.. .#.#. #...# #...#",
        ['Y'] = "#...# #...# .#.#. ..#.. ..#.. ..#.. ..#..",
        ['Z'] = "##### ....# ...#. ..#.. .#... #.... #####",
        ['0'] = ".###. #...# #..## #.#.# ##..# #...# .###.",
        ['1'] = "..#.. .##.. ..#.. ..#.. ..#.. ..#.. .###.",
        ['2'] = ".###. #...# ....# ...#. ..#.. .#... #####",
        ['3'] = "##### ...#. ..#.. ...#. ....# #...# .###.",
        ['4'] = "...#. ..##. .#.#. #..#. ##### ...#. ...#.",
        ['5'] = "##### #.... ####. ....# ....# #...# .###.",
        ['6'] = "..##. .#... #.... ####. #...# #...# .###.",
        ['7'] = "##### ....# ...#. ..#.. .#... .#... .#...",
        ['8'] = ".###. #...# #...# .###. #...# #...# .###.",
        ['9'] = ".###. #...# #...# .#### ....# ...#. .##..",
        ['.'] = "..... ..... ..... ..... ..... .##.. .##..",
        [';'] = "..... .##.. .##.. ..... .##.. ..#.. .#...",
        [','] = "..... ..... ..... ..... .##.. ..#.. .#...",
        ['-'] = "..... ..... ..... ##### ..... ..... .....",
        ['+'] = "..... ..#.. ..#.. ##### ..#.. ..#.. .....",
        [':'] = "..... .##.. .##.. ..... .##.. .##.. .....",
        ['/'] = "..... ....# ...#. ..#.. .#... #.... .....",
        ['#'] = ".#.#. .#.#. ##### .#.#. ##### .#.#. .#.#.",
        ['%'] = "##... ##..# ...#. ..#.. .#... #..## ...##",
        ['('] = "...#. ..#.. .#... .#... .#... ..#.. ...#.",
        ['['] = ".###. .#... .#... .#... .#... .#... .###.",
        [']'] = ".###. ...#. ...#. ...#. ...#. ...#. .###.",
        [')'] = ".#... ..#.. ...#. ...#. ...#. ..#.. .#...",
        ['<'] = "...#. ..#.. .#... #.... .#... ..#.. ...#.",
        ['>'] = ".#... ..#.. ...#. ....# ...#. ..#.. .#...",
        ['='] = "..... ..... ##### ..... ##### ..... .....",
        ['_'] = "..... ..... ..... ..... ..... ..... #####",
        ['!'] = "..#.. ..#.. ..#.. ..#.. ..#.. ..... ..#..",
        ['?'] = ".###. #...# ....# ...#. ..#.. ..... ..#..",
        ['*'] = "..... ..#.. #.#.# .###. #.#.# ..#.. .....",
        ['\''] = "..#.. ..#.. .#... ..... ..... ..... .....",
    });

    private static Dictionary<char, byte[]> Build(Dictionary<char, string> art)
    {
        var result = new Dictionary<char, byte[]>(art.Count);
        foreach (var (ch, pattern) in art)
        {
            string[] rows = pattern.Split(' ');
            if (rows.Length != GlyphHeight || rows.Any(r => r.Length != GlyphWidth))
                throw new InvalidOperationException($"Malformed glyph '{ch}'.");
            var bits = new byte[GlyphHeight];
            for (int y = 0; y < GlyphHeight; y++)
                for (int x = 0; x < GlyphWidth; x++)
                    if (rows[y][x] == '#') bits[y] |= (byte)(1 << (GlyphWidth - 1 - x));
            result[ch] = bits;
        }
        return result;
    }

    public static int Measure(string text, int scale = 1) =>
        text.Length == 0 ? 0 : (text.Length * Advance - 1) * scale;

    /// <summary>Visits every lit dot of <paramref name="text"/>; lets hosts draw text on surfaces other than the framebuffer.</summary>
    public static void Rasterize(string text, int scale, Action<int, int> dot)
    {
        int cx = 0;
        foreach (char raw in text)
        {
            char c = char.ToUpperInvariant(raw);
            if (!Glyphs.TryGetValue(c, out byte[]? bits)) bits = Glyphs['?'];
            for (int y = 0; y < GlyphHeight; y++)
                for (int x = 0; x < GlyphWidth; x++)
                    if ((bits[y] & (1 << (GlyphWidth - 1 - x))) != 0)
                        for (int sy = 0; sy < scale; sy++)
                            for (int sx = 0; sx < scale; sx++)
                                dot(cx + x * scale + sx, y * scale + sy);
            cx += Advance * scale;
        }
    }

    /// <summary>Draws text with its top-left at (x, y). Returns the width drawn.</summary>
    public static int Draw(Framebuffer fb, int x, int y, string text, byte level = Framebuffer.Max, int scale = 1)
    {
        Rasterize(text, scale, (dx, dy) => fb.Set(x + dx, y + dy, level));
        return Measure(text, scale);
    }

    public static void DrawCentered(Framebuffer fb, int centerX, int y, string text, byte level = Framebuffer.Max, int scale = 1)
        => Draw(fb, centerX - Measure(text, scale) / 2, y, text, level, scale);

    public static void DrawRight(Framebuffer fb, int rightX, int y, string text, byte level = Framebuffer.Max, int scale = 1)
        => Draw(fb, rightX - Measure(text, scale), y, text, level, scale);
}
