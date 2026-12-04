using CurtaSynth.Core;

namespace CurtaSynth.Engine.Tests;

public class OscSectionTests
{
    private const int Rate = 48000;

    private static (float[] L, float[] R) Render(SynthEngine engine, int frames)
    {
        var stereo = new float[256 * 2];
        var l = new float[frames];
        var r = new float[frames];
        for (int done = 0; done < frames; done += 256)
        {
            int n = Math.Min(256, frames - done);
            engine.Render(stereo.AsSpan(0, n * 2), 2);
            for (int i = 0; i < n; i++) { l[done + i] = stereo[i * 2]; r[done + i] = stereo[i * 2 + 1]; }
        }
        return (l, r);
    }

    private static SynthEngine Engine(params (ParamId Id, float Value)[] settings)
    {
        var e = new SynthEngine(Rate);
        e.Send(EngineCommand.Set(ParamId.Osc1Level, 1f));
        e.Send(EngineCommand.Set(ParamId.AmpSustain, 1f));
        foreach (var (id, v) in settings) e.Send(EngineCommand.Set(id, v));
        return e;
    }

    private static float[] Steady(SynthEngine e, int note = 69)
    {
        e.Send(EngineCommand.NoteOn(note));
        Render(e, Rate / 5);
        return Render(e, Rate).L;
    }

    /// <summary>Magnitude of one frequency (Goertzel), normalised to the signal's RMS.</summary>
    private static double Energy(float[] s, double hz)
    {
        double w = 2 * Math.PI * hz / Rate, k = 2 * Math.Cos(w), s1 = 0, s2 = 0, rms = 0;
        foreach (float v in s) { double s0 = v + k * s1 - s2; s2 = s1; s1 = s0; rms += v * v; }
        double power = s1 * s1 + s2 * s2 - k * s1 * s2;
        return Math.Sqrt(power) / s.Length / Math.Sqrt(rms / s.Length);
    }

    private static double Brightness(float[] s)
    {
        double e = 0, d = 0;
        for (int i = 1; i < s.Length; i++) { e += s[i] * s[i]; d += (s[i] - s[i - 1]) * (s[i] - s[i - 1]); }
        return d / e;
    }

    private static double Rms(float[] s) => Math.Sqrt(s.Average(v => (double)v * v));

    private static readonly (ParamId, float)[] SinesOnly =
        [(ParamId.Osc1Waveform, (int)Waveform.Sine), (ParamId.Osc2Wave, (int)Waveform.Sine)];

    [Fact]
    public void Osc2_IsTunedInSemitones()
    {
        float[] s = Steady(Engine([.. SinesOnly, (ParamId.Osc1Mix, 0f), (ParamId.Osc2Level, 1f), (ParamId.Osc2Pitch, 1200f)]));
        Assert.True(Energy(s, 880) > 0.5);
        Assert.True(Energy(s, 440) < 0.02);
    }

    [Fact]
    public void Ring_GivesSumAndDifference_NotTheInputs()
    {
        // 440 Hz × 659.3 Hz (7 semitones up) → 219 Hz and 1099 Hz.
        float[] s = Steady(Engine([.. SinesOnly, (ParamId.Osc1Mix, 0f), (ParamId.Osc2Level, 1f),
            (ParamId.Osc2Pitch, 700f), (ParamId.Osc2Mod, (int)OscMod.Ring)]));
        double diff = Energy(s, 659.255 - 440), sum = Energy(s, 659.255 + 440);
        Assert.True(diff > 0.3 && sum > 0.3, $"diff {diff} sum {sum}");
        Assert.True(Energy(s, 440) < 0.03 && Energy(s, 659.255) < 0.03);
    }

    [Fact]
    public void Sync_LocksOsc2ToOsc1sPitch()
    {
        (ParamId, float)[] osc2Only = [(ParamId.Osc1Mix, 0f), (ParamId.Osc2Level, 1f), (ParamId.Osc2Pitch, 700f)];
        float[] free = Steady(Engine(osc2Only));
        float[] synced = Steady(Engine([.. osc2Only, (ParamId.Osc2Mod, (int)OscMod.Sync)]));
        Assert.True(Energy(free, 440) < 0.05);   // free-running: nothing at OSC 1's pitch
        Assert.True(Energy(synced, 440) > 0.2);  // synced: the waveform repeats at OSC 1's pitch
    }

    [Fact]
    public void PulseWidth_ChangesTimbre_WithoutDc()
    {
        // At a moderate level, so the output soft-clipper doesn't squash the pulse's tall side.
        float[] square = Steady(Engine((ParamId.Osc1Waveform, (int)Waveform.Square), (ParamId.Osc1Level, 0.3f)));
        float[] narrow = Steady(Engine((ParamId.Osc1Waveform, (int)Waveform.Square), (ParamId.Osc1PulseWidth, 0.1f), (ParamId.Osc1Level, 0.3f)));
        Assert.True(Energy(square, 880) < 0.03);         // a square has no even harmonics
        Assert.True(Energy(narrow, 880) > 0.1);          // a narrow pulse does
        Assert.InRange(narrow.Average(), -0.02, 0.02);   // and stays centred
    }

    [Fact]
    public void Noise_ColourDarkens()
    {
        float[] white = Steady(Engine((ParamId.Osc1Mix, 0f), (ParamId.NoiseLevel, 1f)));
        float[] dark = Steady(Engine((ParamId.Osc1Mix, 0f), (ParamId.NoiseLevel, 1f), (ParamId.NoiseColor, 1f)));
        Assert.True(Rms(white) > 0.05 && Rms(dark) > 0.05);
        Assert.True(Brightness(white) > 10 * Brightness(dark));
    }

    [Fact]
    public void Unison_StacksVoices_KeepsLevel_AndSpreads()
    {
        var single = Engine();
        var stack = Engine((ParamId.Unison, 4f), (ParamId.Spread, 1f));
        single.Send(EngineCommand.NoteOn(57));
        stack.Send(EngineCommand.NoteOn(57));
        Render(single, Rate / 5);
        var (l, r) = Render(stack, Rate / 2);
        Assert.Equal(4, stack.ActiveVoices);

        double one = Rms(Render(single, Rate / 2).L), many = Rms(l.Zip(r, (a, b) => (a + b) / 2).ToArray());
        Assert.InRange(many / one, 0.5, 1.6);                 // not 4× louder
        Assert.True(l.Zip(r, (a, b) => Math.Abs(a - b)).Average() > 0.01); // and wide

        stack.Send(EngineCommand.NoteOff(57));
        Render(stack, Rate);
        Assert.Equal(0, stack.ActiveVoices);                  // the whole stack releases
    }

    [Fact]
    public void Poly1_IsMonophonic()
    {
        var e = Engine((ParamId.Polyphony, 1f));
        e.Send(EngineCommand.NoteOn(60));
        Render(e, 1024);
        e.Send(EngineCommand.NoteOn(64));
        Render(e, 1024);
        Assert.Equal(1, e.ActiveVoices);
    }

    [Fact]
    public void Drift_MakesPitchWander()
    {
        static double PeriodSpread(float[] s)
        {
            var crossings = new List<int>();
            for (int i = 1; i < s.Length; i++) if (s[i - 1] < 0 && s[i] >= 0) crossings.Add(i);
            var periods = crossings.Zip(crossings.Skip(1), (a, b) => b - a).ToArray();
            return periods.Max() - periods.Min();
        }
        // Drift is slow (a cycle every few seconds), so listen for a while.
        static float[] Long(SynthEngine e)
        {
            e.Send(EngineCommand.NoteOn(45));
            return Render(e, Rate * 4).L;
        }
        float[] steady = Long(Engine((ParamId.Osc1Waveform, (int)Waveform.Sine)));
        float[] drifting = Long(Engine((ParamId.Osc1Waveform, (int)Waveform.Sine), (ParamId.Drift, 1f)));
        Assert.True(PeriodSpread(drifting) > PeriodSpread(steady));
    }

    [Fact]
    public void EverythingOn_StaysInRange_AndDoesNotAllocate()
    {
        var e = Engine((ParamId.Osc2Level, 1f), (ParamId.Osc3Level, 1f), (ParamId.NoiseLevel, 0.5f),
            (ParamId.Osc2Mod, (int)OscMod.Sync), (ParamId.Osc3Mod, (int)OscMod.Ring), (ParamId.Unison, 8f),
            (ParamId.Polyphony, 16f), (ParamId.Drift, 1f), (ParamId.Spread, 1f), (ParamId.ReverbMix, 0.5f));
        var buffer = new float[512];
        foreach (OscModel model in Enum.GetValues<OscModel>())
        {
            e.Send(EngineCommand.Set(ParamId.OscModel, (int)model));
            e.Send(EngineCommand.NoteOn(48));
            e.Send(EngineCommand.NoteOn(55));
            e.Render(buffer, 2);

            float peak = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++)
            {
                e.Send(EngineCommand.NoteOn(40 + i % 30));
                e.Render(buffer, 2);
                foreach (float v in buffer) peak = MathF.Max(peak, float.IsFinite(v) ? MathF.Abs(v) : float.MaxValue);
                e.Send(EngineCommand.NoteOff(40 + i % 30));
            }
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.InRange(peak, 0.01f, 1f);
            e.Send(EngineCommand.AllNotesOff());
        }
    }
}
