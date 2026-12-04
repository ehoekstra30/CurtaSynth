using CurtaSynth.Core;
using CurtaSynth.Hal;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Draws an AHDSR shape with a live playhead. Segment widths follow each time knob's position
/// (so they're log-scaled like the knob), which keeps 1 ms and 10 s segments both readable,
/// then the whole shape is zoomed to fill the screen width.
/// </summary>
internal static class EnvelopeGraph
{
    private const int MarginX = 10;
    private const int MinSegment = 6, MaxExtra = 54;
    private const int SustainWidth = 60;
    private const int Samples = 48;

    public static void Draw(Framebuffer fb, int top, int height, EnvelopeControls env, EnvelopeMonitor monitor)
    {
        int yTop = top + 16, yBottom = top + height - 14;
        int Y(float level) => yBottom - (int)MathF.Round(level * (yBottom - yTop));

        float Raw(Params.ParamControl? c) => c is null || c.Value <= 0 ? 0 : MinSegment + MaxExtra * c.Position;
        float[] raw = [Raw(env.Attack), Raw(env.Hold), Raw(env.Decay), SustainWidth, Raw(env.Release)];
        float zoom = (fb.Width - 2 * MarginX) / raw.Sum();
        int[] w = raw.Select(r => (int)MathF.Round(r * zoom)).ToArray();
        float sustain = env.Sustain.Value;
        var segments = new (EnvelopeStage Stage, string Label, int Width, float From, float To, float Curve)[]
        {
            (EnvelopeStage.Attack, "A", w[0], 0f, 1f, env.AttackCurveValue),
            (EnvelopeStage.Hold, "H", w[1], 1f, 1f, 0f),
            (EnvelopeStage.Decay, "D", w[2], 1f, sustain, env.DecayCurveValue),
            (EnvelopeStage.Sustain, "S", w[3], sustain, sustain, 0f),
            (EnvelopeStage.Release, "R", w[4], sustain, 0f, env.ReleaseCurveValue),
        };

        // Baseline and 100% guide.
        for (int x = MarginX; x < fb.Width - MarginX; x += 2) fb.Plot(x, yBottom + 1, 4);
        for (int x = MarginX; x < fb.Width - MarginX; x += 6) fb.Plot(x, yTop, 2);

        int x0 = MarginX;
        int prevX = x0, prevY = Y(0);
        var (liveStage, liveProgress, liveLevel) = monitor.Read();
        int playheadX = -1;

        foreach (var seg in segments)
        {
            if (seg.Width == 0) continue;

            // Segment boundary + label.
            for (int y = yTop; y <= yBottom; y += 3) fb.Plot(x0, y, 3);
            if (seg.Width >= 8) DotFont.DrawCentered(fb, x0 + seg.Width / 2, yBottom + 4, seg.Label, 6);

            for (int i = 1; i <= Samples; i++)
            {
                float p = i / (float)Samples;
                float level = seg.From + (seg.To - seg.From) * EnvelopeCurve.Shape(p, seg.Curve);
                int x = x0 + (int)MathF.Round(p * seg.Width), y = Y(level);
                fb.Line(prevX, prevY, x, y, 13);
                // Dotted fill under the curve, dot-matrix style.
                if (x % 2 == 0) for (int fy = y + 2; fy <= yBottom; fy += 2) fb.Plot(x, fy, 2);
                prevX = x; prevY = y;
            }

            if (seg.Stage == liveStage)
            {
                float p = liveStage == EnvelopeStage.Sustain ? 0.5f : Math.Clamp(liveProgress, 0f, 1f);
                playheadX = x0 + (int)MathF.Round(p * seg.Width);
            }
            x0 += seg.Width;
        }
        for (int y = yTop; y <= yBottom; y += 3) fb.Plot(x0, y, 3);

        if (playheadX >= 0)
        {
            int py = Y(liveLevel);
            for (int y = py + 3; y <= yBottom; y += 2) fb.Plot(playheadX, y, 9);
            fb.FillRect(playheadX - 1, py - 1, 3, 3, Framebuffer.Max);
        }
    }
}
