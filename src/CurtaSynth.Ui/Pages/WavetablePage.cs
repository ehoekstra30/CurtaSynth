using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Wavetable model (an OSC 1 page): TABLE and POSITION on the second bank. The body is a stacked
/// 3D waterfall of the table's frames, with the frame at the current position drawn bright in front.
/// </summary>
public sealed class WavetablePage(IEngineLink engine, OscControls osc)
    : OscModelPage(engine, osc, OscModel.Wavetable, null, osc.WtTable, osc.WtPosition)
{
    private const int Slices = 14;
    private const int WaveWidth = 210;
    private const int Amplitude = 28;
    private const int StepX = 6, StepY = 7;

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        Wavetable table = Osc.Content.Wavetables[(int)Osc.WtTable.Value];
        float position = Osc.WtPosition.Value;
        int last = table.FrameCount - 1;

        int x0 = 14, yFront = BodyTop + BodyHeight - Amplitude - 4;

        // Back to front, so nearer slices draw over farther ones.
        for (int s = Slices - 1; s >= 0; s--)
        {
            float t = Slices == 1 ? 0 : s / (float)(Slices - 1);
            int frame = (int)MathF.Round(t * last);
            byte level = (byte)(3 + 4 * (Slices - s) / Slices); // nearer = brighter
            DrawFrame(fb, table, frame, 0f, x0 + s * StepX, yFront - s * StepY, level, halo: false);
        }

        // The playing frame, at its depth in the stack.
        float depth = position * (Slices - 1);
        int px = x0 + (int)MathF.Round(depth * StepX), py = yFront - (int)MathF.Round(depth * StepY);
        float exact = position * last;
        DrawFrame(fb, table, (int)exact, exact - (int)exact, px, py, Framebuffer.Max, halo: true);

        DrawModelName(fb, table.Name);
        DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 3, $"FRAME {(int)MathF.Round(exact) + 1}/{table.FrameCount}", 7);
    }

    /// <summary>Draws one frame (crossfaded toward the next by <paramref name="morph"/>) as a waveform line.</summary>
    private static void DrawFrame(Framebuffer fb, Wavetable table, int frame, float morph, int x, int y, byte level, bool halo)
    {
        float[] a = table.Level(frame, 0);
        float[] b = table.Level(Math.Min(frame + 1, table.FrameCount - 1), 0);
        int size = Wavetable.LevelSize(0);
        int prevY = 0;
        for (int i = 0; i < WaveWidth; i++)
        {
            int idx = i * size / WaveWidth;
            float v = a[idx] + (b[idx] - a[idx]) * morph;
            int yy = y - (int)MathF.Round(v * Amplitude);
            if (i > 0) fb.Line(x + i - 1, prevY, x + i, yy, level);
            if (halo) { fb.Plot(x + i, yy - 1, 6); fb.Plot(x + i, yy + 1, 6); }
            prevY = yy;
        }
    }
}
