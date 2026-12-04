using CurtaSynth.Core;
using CurtaSynth.Hal;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Triggered, phosphor-style oscilloscope of the engine output. The timebase follows the last
/// played note so about three cycles are always on screen.
/// </summary>
internal sealed class ScopeView(IEngineLink engine, NoteInput notes, Func<float> fineCents)
{
    private const float GainPerPixel = 0.69f; // full scale (±1) spans most of the height
    private const int CyclesShown = 3;
    private const double FadeLevelsPerSecond = 150;

    private readonly float[] _scope = new float[8192];
    private double _fadeDebt;

    private float Frequency => Tuning.NoteToHz((notes.LastNote ?? Tuning.A4) + fineCents() / 100f);

    public void Update(double dt) => _fadeDebt += dt * FadeLevelsPerSecond;

    public void Render(Framebuffer fb, int top, int height)
    {
        int fade = (int)_fadeDebt;
        _fadeDebt -= fade;
        fb.Fade(0, top, fb.Width, height, fade);

        DrawGraticule(fb, top, height);
        DrawTrace(fb, top, height);

        fb.FillRect(2, top + 2, 110, 10, 0);
        string text = notes.LastNote is int note ? $"{Tuning.NoteName(note)}  {Frequency:0.0} HZ" : "PLAY Q 2 W 3 E ...";
        DotFont.Draw(fb, 4, top + 3, text, (byte)(notes.HeldCount > 0 ? Framebuffer.Max : 6));
    }

    private static void DrawGraticule(Framebuffer fb, int top, int height)
    {
        int mid = top + height / 2;
        for (int x = 0; x < fb.Width; x += 4) fb.Plot(x, mid, 3);
        for (int div = 1; div < 8; div++)
        {
            int x = div * fb.Width / 8;
            for (int y = top; y < top + height; y += 4) fb.Plot(x, y, 2);
        }
        for (int y = top + 10; y < top + height; y += 20) // faint horizontal rules
            for (int x = 0; x < fb.Width; x += 8) fb.Plot(x, y, 1);
    }

    private void DrawTrace(Framebuffer fb, int top, int height)
    {
        engine.Scope.ReadLatest(_scope);
        int window = Math.Clamp((int)(CyclesShown * engine.SampleRate / Frequency), 32, _scope.Length / 2);
        int start = FindTrigger(window);
        int mid = top + height / 2;

        int prevY = 0;
        for (int x = 0; x < fb.Width; x++)
        {
            double pos = start + (double)x * window / fb.Width;
            int i = (int)pos;
            float frac = (float)(pos - i);
            float s = _scope[i] + (_scope[Math.Min(i + 1, _scope.Length - 1)] - _scope[i]) * frac;
            int y = Math.Clamp(mid - (int)MathF.Round(s * GainPerPixel * height), top, top + height - 1);

            if (x > 0) fb.Line(x - 1, prevY, x, y, Framebuffer.Max);
            fb.Plot(x, y - 1, 7); // soft halo for a phosphor-ish beam
            fb.Plot(x, y + 1, 7);
            prevY = y;
        }
    }

    /// <summary>Latest rising zero crossing that still leaves a full window after it.</summary>
    private int FindTrigger(int window)
    {
        int latest = _scope.Length - window - 1;
        int searchFrom = Math.Max(1, latest - 4 * window);
        for (int i = latest; i > searchFrom; i--)
            if (_scope[i - 1] < 0f && _scope[i] >= 0f) return i;
        return latest;
    }
}
