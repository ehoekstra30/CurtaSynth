using CurtaSynth.Core;
using CurtaSynth.Hal;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Triggered oscilloscope of the engine output: one beam drawing the summed mono signal, like a
/// real scope. Each frame is drawn fresh (no stacked afterglow), and the trigger picks the rising
/// zero crossing whose trace best matches the previous frame, so chords and rich waveforms with
/// several crossings per cycle hold still instead of jumping between them. The timebase shows
/// about three cycles of the lowest held note (or the last played one).
/// </summary>
internal sealed class ScopeView(Func<SampleRing> source, int sampleRate, NoteInput notes, Func<float> fineCents)
{
    private const float GainPerPixel = 0.69f; // full scale (±1) spans most of the height
    private const int CyclesShown = 3;
    private const int MatchStride = 4; // compare every 4th column when matching the last frame

    private readonly float[] _scope = new float[8192];
    private float[] _last = [];
    private int _lastWindow;

    private float Frequency => Tuning.NoteToHz((notes.LastNote ?? Tuning.A4) + fineCents() / 100f);

    /// <summary>Set for audio that isn't one note (GROOVE): a fixed timebase in Hz, and no note readout.</summary>
    public float? FixedTimebase { get; set; }

    private float TimebaseFrequency => FixedTimebase ??
        Tuning.NoteToHz((notes.LowestHeld ?? notes.LastNote ?? Tuning.A4) + fineCents() / 100f);

    public void Render(Framebuffer fb, int top, int height)
    {
        fb.FillRect(0, top, fb.Width, height, 0);
        DrawGraticule(fb, top, height);
        DrawTrace(fb, top, height);

        if (FixedTimebase is not null) return;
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
        source().ReadLatest(_scope);
        int window = Math.Clamp((int)(CyclesShown * sampleRate / TimebaseFrequency), 32, _scope.Length / 2);
        if (_last.Length != fb.Width) { _last = new float[fb.Width]; _lastWindow = 0; }
        int start = FindTrigger(window, fb.Width);
        int mid = top + height / 2;

        int prevY = 0;
        for (int x = 0; x < fb.Width; x++)
        {
            float s = Sample(start, window, x, fb.Width);
            _last[x] = s;
            int y = Math.Clamp(mid - (int)MathF.Round(s * GainPerPixel * height), top, top + height - 1);

            if (x > 0) fb.Line(x - 1, prevY, x, y, Framebuffer.Max);
            fb.Plot(x, y - 1, 7); // soft halo for a phosphor-ish beam
            fb.Plot(x, y + 1, 7);
            prevY = y;
        }
        _lastWindow = window;
    }

    /// <summary>The signal at screen column <paramref name="x"/> for a trace starting at <paramref name="start"/>.</summary>
    private float Sample(int start, int window, int x, int width)
    {
        double pos = start + (double)x * window / width;
        int i = (int)pos;
        float frac = (float)(pos - i);
        return _scope[i] + (_scope[Math.Min(i + 1, _scope.Length - 1)] - _scope[i]) * frac;
    }

    /// <summary>
    /// A rising zero crossing that leaves a full window after it. Among the crossings in the last
    /// window's worth of signal, the one whose trace is closest to the previous frame wins (the
    /// latest one when the timebase just changed), which keeps the picture locked.
    /// </summary>
    private int FindTrigger(int window, int width)
    {
        int latest = _scope.Length - window - 1;
        int searchFrom = Math.Max(1, latest - window);
        bool match = _lastWindow == window;

        int best = -1;
        float bestError = float.MaxValue;
        for (int i = latest; i > searchFrom; i--)
        {
            if (!(_scope[i - 1] < 0f && _scope[i] >= 0f)) continue;
            if (!match) return i;

            float error = 0f;
            for (int x = 0; x < width && error < bestError; x += MatchStride)
            {
                float d = Sample(i, window, x, width) - _last[x];
                error += d * d;
            }
            if (error < bestError) { bestError = error; best = i; }
        }
        return best >= 0 ? best : latest;
    }
}
