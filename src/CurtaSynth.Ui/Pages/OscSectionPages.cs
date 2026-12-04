using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// The oscillator section's hub: levels of OSC 1, OSC 2, OSC 3 and NOISE into the filter, and
/// the noise colour on the second bank. Click an OSC 2 / OSC 3 level to edit those oscillators
/// (OSC 2 + 3 is a detail page of this one). The body draws the section as a signal-flow
/// diagram, sync and ring links included; the second screen shows the noise spectrum.
/// </summary>
public sealed class MixerPage(IEngineLink engine, OscControls osc)
    : ParamPage(engine, osc.Osc1Mix, osc.OscLevel[0], osc.OscLevel[1], osc.NoiseLevel, osc.NoiseColor, null, null, null)
{
    private static readonly string[] ModelNames = ["ANALOG", "WAVETABLE", "FM", "GRANULAR", "SAMPLER"];

    public override string Title => PageKeys.Mixer;

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        const int boxW = 96, boxH = 26, gap = 10, x = 12;
        int top = BodyTop + 14;
        int mixX = 190, mixW = 60, mixY = top + 2 * (boxH + gap) - 22, mixH = 44;

        (string Name, string Detail, ParamControl Level)[] sources =
        [
            ("OSC 1", ModelNames[(int)osc.CurrentModel], osc.Osc1Mix),
            ("OSC 2", Describe(0), osc.OscLevel[0]),
            ("OSC 3", Describe(1), osc.OscLevel[1]),
            ("NOISE", osc.NoiseColor.Display.Unit, osc.NoiseLevel),
        ];

        for (int i = 0; i < sources.Length; i++)
        {
            var (name, detail, level) = sources[i];
            int y = top + i * (boxH + gap);
            float v = level.Value;
            byte ink = (byte)(v > 0 ? 14 : 5);
            fb.Rect(x, y, boxW, boxH, ink);
            DotFont.Draw(fb, x + 4, y + 4, name, ink);
            DotFont.DrawRight(fb, x + boxW - 4, y + 4, detail, (byte)(v > 0 ? 9 : 4));
            fb.FillRect(x + 3, y + boxH - 7, (int)((boxW - 6) * v), 3, (byte)(v > 0 ? 12 : 0));
            if (v > 0) fb.Line(x + boxW, y + boxH / 2, mixX, mixY + mixH / 2, 8);

            // Sync / ring: a dotted link from OSC 1 down to the modulated oscillator.
            if (i is 1 or 2 && (OscMod)(int)osc.OscMod[i - 1].Value != OscMod.Off && v > 0)
                for (int yy = top + boxH; yy < y; yy += 3) fb.Plot(x - 6 + 3 * (i - 1), yy, 10);
        }

        fb.Rect(mixX, mixY, mixW, mixH, Framebuffer.Max);
        DotFont.DrawCentered(fb, mixX + mixW / 2, mixY + mixH / 2 - 3, "MIX", Framebuffer.Max);
        fb.HLine(mixX + mixW, mixY + mixH / 2, 18, 8);
        DotFont.Draw(fb, mixX + mixW + 22, mixY + mixH / 2 - 3, "FILTER", 8);
    }

    /// <summary>The noise colour, drawn as its spectrum's tilt.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        fb.FillRect(0, SideBodyTop, fb.Width, SideBodyHeight, 0);
        int left = 12, width = fb.Width - 24, top = SideBodyTop + 14, bottom = SideBodyTop + SideBodyHeight - 4;
        float color = osc.NoiseColor.Value;
        var rng = new Random(11); // a fixed picture, not live data
        for (int i = 0; i < width; i++)
        {
            float f = i / (float)width;                          // log-frequency axis
            float db = -color * 48f * MathF.Max(0f, f - 0.15f);  // roll-off steepens with colour
            int h = (int)((1 + db / 48f) * (bottom - top));
            int y = bottom - h;
            fb.Plot(left + i, y, Framebuffer.Max);
            for (int yy = y + 2; yy < bottom; yy += 2)
                if (rng.NextDouble() < 0.35) fb.Plot(left + i, yy, 4);
        }
        DotFont.Draw(fb, 4, SideBodyTop + 3, "NOISE", 9);
        DotFont.DrawRight(fb, fb.Width - 4, SideBodyTop + 3, "LOW FREQ - HIGH FREQ", 6);
    }

    private string Describe(int o) => (OscMod)(int)osc.OscMod[o].Value switch
    {
        OscMod.Sync => "SYNC",
        OscMod.Ring => "RING",
        _ => $"{osc.OscWave[o].Display.Value} {osc.OscPitch[o].Display.Value}",
    };
}

/// <summary>
/// OSC 2 (main bank, main screen) and OSC 3 (second bank, second screen): wave, pitch, pulse
/// width and sync/ring to OSC 1 for each, with a picture of the wave.
/// </summary>
public sealed class OscPage(IEngineLink engine, OscControls osc)
    : ParamPage(engine, osc.OscWave[0], osc.OscPitch[0], osc.OscPulseWidth[0], osc.OscMod[0],
        osc.OscWave[1], osc.OscPitch[1], osc.OscPulseWidth[1], osc.OscMod[1])
{
    public override string Title => PageKeys.Osc23;
    public override string? Parent => PageKeys.Mixer;

    protected override void RenderBody(Framebuffer fb) => DrawWave(fb, 0, BodyTop, BodyHeight, 50);

    protected override void RenderSideBody(Framebuffer fb) => DrawWave(fb, 1, SideBodyTop, SideBodyHeight, 26);

    private void DrawWave(Framebuffer fb, int index, int top, int height, int amp)
    {
        fb.FillRect(0, top, fb.Width, height, 0);
        int left = 10, width = fb.Width - 20, mid = top + height / 2 + 6;
        var wave = (Waveform)(int)osc.OscWave[index].Value;
        float pw = osc.OscPulseWidth[index].Value;
        var mod = (OscMod)(int)osc.OscMod[index].Value;
        float ratio = MathF.Pow(2f, osc.OscPitch[index].Value / 1200f);

        for (int x = left; x < left + width; x += 4) fb.Plot(x, mid, 3);
        int prev = 0;
        for (int i = 0; i < width; i++)
        {
            float master = 2f * i / width;                       // two cycles of OSC 1
            float p = mod == OscMod.Sync ? (master % 1f) * ratio % 1f : master * ratio % 1f;
            float v = wave switch
            {
                Waveform.Sine => MathF.Sin(2 * MathF.PI * p),
                Waveform.Triangle => 1 - 4 * MathF.Abs(p - 0.5f),
                Waveform.Saw => 2 * p - 1,
                _ => (p < pw ? 1 : -1) - (2 * pw - 1),
            };
            if (mod == OscMod.Ring) v *= MathF.Sin(2 * MathF.PI * master);
            int y = mid - (int)(Math.Clamp(v, -1.2f, 1.2f) * amp);
            if (i > 0) fb.Line(left + i - 1, prev, left + i, y, Framebuffer.Max);
            prev = y;
        }
        if (mod == OscMod.Sync)
            for (int y = mid - amp - 6; y < mid + amp + 6; y += 3) fb.Plot(left + width / 2, y, 7);

        string what = mod switch { OscMod.Sync => "HARD SYNC TO OSC 1", OscMod.Ring => "RING MOD WITH OSC 1", _ => "FREE RUNNING" };
        DotFont.Draw(fb, 4, top + 3, $"OSC {index + 2}", 12);
        DotFont.Draw(fb, 46, top + 3, $"LEVEL {osc.OscLevel[index].Display.Value}%  {what}", 8);
    }
}
