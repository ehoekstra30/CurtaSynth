using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Main menu, kept as a calm splash so a fresh start isn't overwhelming:
/// - the main screen shows the CURTASYNTH logo in a chunky 3D videocassette style (solid faces,
///   striped extrusion falling down-right) over the first four workflows on its
///   knobs: LIBRARY, SYNTH, CREATE, AMP;
/// - the second screen shows a slowly turning wireframe cube with squares orbiting it (leaving
///   phosphor trails), over GROOVE and SETTINGS on knobs 5 and 6.
/// The workflows fill the knobs from the left; SETTINGS always comes last, so a new workflow
/// goes in just before it and SETTINGS moves one knob right.
/// Click a knob to enter its workflow.
/// </summary>
public sealed class MenuPage : ParamPage
{
    private const double FadeLevelsPerSecond = 45;
    private static readonly Workflow[] Targets = [Workflow.Library, Workflow.Synth, Workflow.Create, Workflow.Amp, Workflow.Groove, Workflow.Settings];

    private readonly IMidiStatus? _midi;
    private readonly string? _audioProblem;
    private double _time, _fadeDebt;

    private MenuPage(IEngineLink engine, IMidiStatus? midi, string? audioProblem, params ParamControl?[] controls) : base(engine, controls)
    {
        _midi = midi;
        _audioProblem = audioProblem;
    }

    public static MenuPage Create(IEngineLink engine, IMidiStatus? midi, string? audioProblem = null) => new(engine, midi, audioProblem,
        ParamControl.Button("LIBRARY", () => ("LIB", "SAMPLES")),
        ParamControl.Button("SYNTH", () => ("SYNTH", "SOUNDS")),
        ParamControl.Button("CREATE", () => ("CREATE", "TRACKS")),
        ParamControl.Button("AMP", () => ("AMP", "GUITAR")),
        ParamControl.Button("GROOVE", () => ("GROOVE", "BEATS")),
        ParamControl.Button("SETTINGS", () => ("SET", "SYSTEM")),
        null, null);

    public override string Title => PageKeys.Menu;

    protected override bool HasClickAction(int encoder) => encoder < Targets.Length;

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder < Targets.Length) Navigator?.Enter(Targets[encoder]);
    }

    public override void Update(double dt)
    {
        _time += dt;
        _fadeDebt += dt * FadeLevelsPerSecond;
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        if (_audioProblem is not null) DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 3, "NO AUDIO - SEE SETTINGS", Framebuffer.Max);
        else if (_midi is { Devices.Count: > 0 }) DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 3, "MIDI", 6);

        VhsLogo.Draw(fb, fb.Width / 2, BodyTop + 12);

        // The tagline on a bar, like the label strip on a tape sleeve.
        int barY = BodyTop + BodyHeight - 22;
        fb.FillRect(14, barY, fb.Width - 28, 13, 12);
        DotFont.DrawCentered(fb, fb.Width / 2, barY + 3, "SYNTH   SEQUENCER   SOUNDSCAPES", 0);
    }

    /// <summary>Second screen: the turning cube and its orbiters, with phosphor trails.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        int fade = (int)_fadeDebt;
        _fadeDebt -= fade;
        fb.Fade(0, SideBodyTop, fb.Width, SideBodyHeight, fade);
        float cx = fb.Width / 2f, cy = SideBodyTop + SideBodyHeight / 2f;
        DrawCube(fb, cx, cy);
        DrawOrbiters(fb, cx, cy);
        // Keep the trails inside the area (the cube may lean past it).
        fb.FillRect(0, SideBodyTop - 1, fb.Width, 1, 0);
        fb.FillRect(0, SideBodyTop + SideBodyHeight, fb.Width, 2, 0);
    }

    /// <summary>A unit cube turning slowly about two axes, in perspective, as dot-matrix lines.</summary>
    private void DrawCube(Framebuffer fb, float cx, float cy)
    {
        float ay = (float)(_time * 0.45), ax = (float)(_time * 0.29 + 0.5);
        Span<(int X, int Y)> p = stackalloc (int, int)[8];
        for (int i = 0; i < 8; i++)
        {
            float x = (i & 1) == 0 ? -1 : 1, y = (i & 2) == 0 ? -1 : 1, z = (i & 4) == 0 ? -1 : 1;
            float x1 = x * MathF.Cos(ay) + z * MathF.Sin(ay), z1 = -x * MathF.Sin(ay) + z * MathF.Cos(ay);
            float y2 = y * MathF.Cos(ax) - z1 * MathF.Sin(ax), z2 = y * MathF.Sin(ax) + z1 * MathF.Cos(ax);
            float scale = 78f / (z2 + 4.2f);
            p[i] = ((int)(cx + x1 * scale), (int)(cy + y2 * scale));
        }
        for (int i = 0; i < 8; i++)
            for (int bit = 1; bit < 8; bit <<= 1)
                if ((i & bit) == 0) fb.Line(p[i].X, p[i].Y, p[i | bit].X, p[i | bit].Y, 12);
    }

    /// <summary>Little squares on tilted orbits around the cube, each at its own speed.</summary>
    private void DrawOrbiters(Framebuffer fb, float cx, float cy)
    {
        for (int k = 0; k < 6; k++)
        {
            float speed = 0.35f + 0.17f * k, radius = 44 + 8 * k, tilt = 0.18f + 0.07f * (k % 3);
            float a = (float)(_time * speed * (k % 2 == 0 ? 1 : -1)) + k * 1.1f;
            int x = (int)(cx + MathF.Cos(a) * radius * 1.6f);
            int y = (int)(cy + MathF.Sin(a) * radius * tilt + (k - 2.5f) * 3);
            int size = 2 + k % 3;
            fb.FillRect(x - size / 2, y - size / 2, size, size, Framebuffer.Max);
        }
    }
}

/// <summary>
/// The CURTASYNTH logo in a chunky retro videocassette style, for the dot-matrix: two lines of
/// heavy letters, each a solid bright face with a black outline, over a deep striped extrusion
/// falling down and to the right (the stripes alternate in brightness, standing in for the
/// coloured bands of the real thing). Built once into a small bitmap.
/// </summary>
internal static class VhsLogo
{
    private const int Scale = 4, Depth = 7, LineGap = 12;

    // 8 x 11 cells per letter, 2-cell strokes: heavy enough to carry an extrusion.
    private static readonly Dictionary<char, string[]> Letters = new()
    {
        ['C'] = [".######.", "########", "###...##", "##......", "##......", "##......", "##......", "##......", "###...##", "########", ".######."],
        ['U'] = ["##....##", "##....##", "##....##", "##....##", "##....##", "##....##", "##....##", "##....##", "###..###", "########", ".######."],
        ['R'] = ["#######.", "########", "##....##", "##....##", "##...###", "#######.", "######..", "##..###.", "##...###", "##....##", "##....##"],
        ['T'] = ["########", "########", "...##...", "...##...", "...##...", "...##...", "...##...", "...##...", "...##...", "...##...", "...##..."],
        ['A'] = ["..####..", ".######.", "###..###", "##....##", "##....##", "########", "########", "##....##", "##....##", "##....##", "##....##"],
        ['S'] = [".######.", "########", "##....##", "##......", "#######.", ".#######", "......##", "......##", "##....##", "########", ".######."],
        ['Y'] = ["##....##", "##....##", "###..###", ".######.", "..####..", "...##...", "...##...", "...##...", "...##...", "...##...", "...##..."],
        ['N'] = ["##....##", "###...##", "####..##", "#####.##", "##.##.##", "##.##.##", "##..####", "##..####", "##...###", "##...###", "##....##"],
        ['H'] = ["##....##", "##....##", "##....##", "##....##", "########", "########", "##....##", "##....##", "##....##", "##....##", "##....##"],
    };

    private const int CellW = 8, CellH = 11, LetterGap = 2;
    private static readonly string[] Lines = ["CURTA", "SYNTH"];
    private static readonly byte[] Stripes = [9, 9, 4, 4, 7, 7, 3]; // extrusion bands, nearest the face first

    private static byte[]? _image;
    private static int _width, _height;

    /// <summary>Draws the logo centred on <paramref name="centerX"/>, top at <paramref name="top"/>. Brighten-only, so it sits on anything.</summary>
    public static void Draw(Framebuffer fb, int centerX, int top)
    {
        byte[] image = Build();
        int left = centerX - (_width - Depth) / 2;
        for (int y = 0; y < _height; y++)
            for (int x = 0; x < _width; x++)
            {
                byte v = image[y * _width + x];
                if (v != Empty) fb.Set(left + x, top + y, v);
            }
    }

    private const byte Empty = 255;

    private static byte[] Build()
    {
        if (_image is not null) return _image;
        int lineW = Lines.Max(l => l.Length) * (CellW + LetterGap) * Scale - LetterGap * Scale;
        int faceW = lineW, faceH = (CellH * Scale) * Lines.Length + LineGap * (Lines.Length - 1);
        int pad = 1; // room for the outline
        _width = faceW + Depth + 2 * pad;
        _height = faceH + Depth + 2 * pad;
        var face = new bool[_width * _height];
        for (int line = 0; line < Lines.Length; line++)
        {
            string text = Lines[line];
            int width = text.Length * (CellW + LetterGap) * Scale - LetterGap * Scale;
            int x0 = pad + (faceW - width) / 2, y0 = pad + line * (CellH * Scale + LineGap);
            for (int i = 0; i < text.Length; i++)
            {
                string[] rows = Letters[text[i]];
                for (int r = 0; r < CellH; r++)
                    for (int c = 0; c < CellW; c++)
                        if (rows[r][c] == '#')
                            for (int sy = 0; sy < Scale; sy++)
                                for (int sx = 0; sx < Scale; sx++)
                                    face[(y0 + r * Scale + sy) * _width + x0 + (i * (CellW + LetterGap) + c) * Scale + sx] = true;
            }
        }

        bool Face(int x, int y) => (uint)x < (uint)_width && (uint)y < (uint)_height && face[y * _width + x];
        var image = new byte[_width * _height];
        Array.Fill(image, Empty);
        // Extrusion, far bands first so the near ones cover them.
        for (int k = Depth; k >= 1; k--)
            for (int y = 0; y < _height; y++)
                for (int x = 0; x < _width; x++)
                    if (Face(x - k, y - k)) image[y * _width + x] = Stripes[k - 1];
        for (int y = 0; y < _height; y++)
            for (int x = 0; x < _width; x++)
            {
                if (Face(x, y))
                {
                    image[y * _width + x] = Framebuffer.Max; // solid bright face
                }
                else if (Face(x - 1, y) || Face(x + 1, y) || Face(x, y - 1) || Face(x, y + 1) ||
                         Face(x - 1, y - 1) || Face(x + 1, y + 1) || Face(x - 1, y + 1) || Face(x + 1, y - 1))
                {
                    image[y * _width + x] = 0; // black outline between face and stripes
                }
            }
        return _image = image;
    }
}

/// <summary>A workflow that's on the way: says so instead of showing nothing.</summary>
public sealed class ComingSoonPage(IEngineLink engine, string title, string message) : ParamPage(engine, null, null, null, null)
{
    public override string Title => title;

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 60, title, Framebuffer.Max, 3);
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 96, message, 7);
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 140, "MENU OR PAGE CLICK: BACK TO THE MENU", 5);
    }
}
