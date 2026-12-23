using CurtaSynth.Core;
using CurtaSynth.Hal;

namespace CurtaSynth.Ui.Groove;

/// <summary>Drawings of sounds for the GROOVE pages. Sketches of what the engine makes, not its output.</summary>
internal static class GroovePictures
{
    /// <summary>A sample's overview; outside START..END it's dim.</summary>
    public static void Wave(Framebuffer fb, float[] overview, int x, int y, int w, int h, byte dim, float start = 0, float end = 1)
    {
        float scale = 1f / MathF.Max(0.02f, overview.Max());
        int mid = y + h / 2;
        float from = MathF.Min(start, end), to = MathF.Max(start, end);
        for (int i = 0; i < w; i++)
        {
            float at = i / (float)w;
            int half = Math.Max(1, (int)(overview[i * overview.Length / w] * scale * (h / 2 - 1)));
            fb.VLine(x + i, mid - half, half * 2, at >= from && at <= to ? (byte)11 : (byte)Math.Min((int)dim, 3));
        }
        if (start == 0 && end == 1) return;
        fb.VLine(x + (int)(start * (w - 1)), y, h, Framebuffer.Max);
        fb.VLine(x + (int)(end * (w - 1)), y, h, Framebuffer.Max);
        DotFont.Draw(fb, Math.Min(x + (int)(start * (w - 1)) + 3, x + w - 12), y, end < start ? "<" : ">", Framebuffer.Max);
    }

    /// <summary>The first 400 ms of a drum machine's hit (TONE: three cycles of its wave).</summary>
    public static void Machine(Framebuffer fb, GrooveMachine machine, Func<GrooveParam, float> value, int x, int y, int w, int h)
    {
        int mid = y + h / 2, previous = mid;
        float S(int i) => value(GrooveParam.Src1 + i - 1);
        float ratio = MathF.Pow(2, value(GrooveParam.Tune) / 12), phase = 0, phase2 = 0;
        uint noise = 0x1234567;
        for (int i = 0; i < w; i += 4) fb.Set(x + i, mid, 3);
        const int Sub = 4;                                       // points per column, so fast waves fill in
        float dt = 0.4f / (w * Sub);
        for (int i = 0; i < w * Sub; i++)
        {
            noise = noise * 1664525 + 1013904223;
            float n = (noise >> 16) / 32768f - 1, t = i * dt, v;
            switch (machine)
            {
                case GrooveMachine.Kick:
                    phase += 50 * ratio * (1 + 14 * S(2) * S(2) * MathF.Exp(-t / (0.004f + 0.06f * S(3) * S(3)))) * dt;
                    float shape = 1 + 7 * S(5);
                    v = MathF.Tanh(MathF.Sin(phase * MathF.Tau) * shape) / MathF.Tanh(shape) * MathF.Exp(-t / (0.035f * MathF.Pow(16, S(1)))) + n * S(4) * 0.6f * MathF.Exp(-t / 0.0015f);
                    break;
                case GrooveMachine.Snare:
                    phase += 60 * ratio * (1 + S(5) * MathF.Exp(-t / 0.012f)) * dt;
                    v = MathF.Sin(phase * MathF.Tau) * (1 - 0.6f * S(2)) * MathF.Exp(-t / (0.02f + 0.12f * S(4))) + n * S(2) * MathF.Exp(-t / (0.025f * MathF.Pow(12, S(1))));
                    break;
                case GrooveMachine.Clap:
                    float gap = 0.005f + 0.015f * S(3);
                    int burst = Math.Min(3, (int)(t / gap));
                    v = n * MathF.Exp(-(t - burst * gap) / (burst < 3 ? gap * 0.35f : 0.025f * MathF.Pow(12, S(1))));
                    break;
                case GrooveMachine.Hat:
                    phase += 300 * ratio * dt;
                    v = (n * (1 - S(3)) + (phase % 1 < 0.5f ? 0.8f : -0.8f) * S(3)) * MathF.Exp(-t / (0.008f * MathF.Pow(70, S(1))));
                    break;
                case GrooveMachine.Perc:
                    phase += 70 * ratio * dt;
                    phase2 += 35 * ratio * MathF.Pow(16, S(2)) * dt;
                    v = MathF.Sin((phase + MathF.Sin(phase2 * MathF.Tau) * S(3) * S(3) * 1.6f * MathF.Exp(-t / (0.004f * MathF.Pow(120, S(4))))) * MathF.Tau)
                        * MathF.Exp(-t / (0.02f * MathF.Pow(40, S(1)))) + n * S(5) * 0.6f * MathF.Exp(-t / 0.012f);
                    break;
                default:
                    float p = i * 3f / (w * Sub) % 1, wave = S(1) * 2, tri = MathF.Max(0, 1 - wave), pulse = MathF.Max(0, wave - 1);
                    v = (1 - 4 * MathF.Abs(p - 0.5f)) * tri + (2 * p - 1) * (1 - tri - pulse) + (p < 0.5f + 0.9f * (S(4) - 0.5f) ? 1 : -1) * pulse;
                    v += (i * 1.5f / (w * Sub) % 1 < 0.5f ? 1 : -1) * S(2) * 0.5f + n * S(6) * 0.5f;
                    v *= 0.6f;
                    break;
            }
            int yy = mid - (int)(Math.Clamp(v, -1.1f, 1.1f) * (h / 2 - 5));
            if (i > 0) fb.Line(x + (i - 1) / Sub, previous, x + i / Sub, yy, 11);
            previous = yy;
        }
    }

    public static float Lfo(LfoShape shape, float cycles)
    {
        int n = (int)MathF.Floor(cycles);
        float p = cycles - n;
        static float Random(int i) => ((i * 2654435761L + 12345) >> 7 & 0xFFFF) / 32767.5f - 1;
        return shape switch
        {
            LfoShape.Sine => MathF.Sin(p * MathF.Tau),
            LfoShape.Triangle => p < 0.25f ? 4 * p : p < 0.75f ? 2 - 4 * p : 4 * p - 4,
            LfoShape.RampUp => 2 * p - 1,
            LfoShape.RampDown => 1 - 2 * p,
            LfoShape.Square => p < 0.5f ? 1 : -1,
            LfoShape.SampleHold => Random(n),
            _ => Random(n) + (Random(n + 1) - Random(n)) * (0.5f - 0.5f * MathF.Cos(MathF.PI * p)),
        };
    }
}
