using CurtaSynth.Core;
using CurtaSynth.Engine.Dsp.Fx;

namespace CurtaSynth.Engine.Tests;

public class ModulationAndFxTests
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

    private static double Rms(ReadOnlySpan<float> s)
    {
        double sum = 0;
        foreach (float v in s) sum += v * v;
        return Math.Sqrt(sum / Math.Max(1, s.Length));
    }

    private static double Brightness(float[] s)
    {
        double e = 0, d = 0;
        for (int i = 1; i < s.Length; i++) { e += s[i] * s[i]; d += (s[i] - s[i - 1]) * (s[i] - s[i - 1]); }
        return d / e;
    }

    private static void Slot(SynthEngine e, int slot, ModSource source, ModDest dest, float amount)
    {
        e.Send(EngineCommand.Set(ModMatrix.SourceParam(slot), (int)source));
        e.Send(EngineCommand.Set(ModMatrix.DestParam(slot), (int)dest));
        e.Send(EngineCommand.Set(ModMatrix.AmountParam(slot), amount));
    }

    // ---- stereo -----------------------------------------------------------------------------

    [Fact]
    public void Pan_HardLeftSilencesRight()
    {
        var e = Engine((ParamId.Pan, -1f));
        e.Send(EngineCommand.NoteOn(60));
        var (l, r) = Render(e, Rate / 4);
        Assert.True(Rms(l) > 0.1);
        Assert.True(Rms(r) < 0.001);
    }

    [Fact]
    public void Center_IsIdenticalOnBothChannels()
    {
        var e = Engine();
        e.Send(EngineCommand.NoteOn(60));
        var (l, r) = Render(e, Rate / 4);
        Assert.Equal(l, r);
    }

    [Fact]
    public void Spread_PlacesChordNotesApart()
    {
        var e = Engine((ParamId.Spread, 1f));
        for (int n = 0; n < 6; n++) e.Send(EngineCommand.NoteOn(48 + n * 5));
        var (l, r) = Render(e, Rate / 4);
        double diff = 0;
        for (int i = 0; i < l.Length; i++) diff += Math.Abs(l[i] - r[i]);
        Assert.True(diff / l.Length > 0.01);
    }

    [Fact]
    public void Granular_SpreadScattersGrains()
    {
        var e = Engine((ParamId.OscModel, (int)OscModel.Granular), (ParamId.Spread, 1f), (ParamId.GrDensity, 80f));
        e.Send(EngineCommand.NoteOn(60));
        var (l, r) = Render(e, Rate / 2);
        double diff = 0;
        for (int i = 0; i < l.Length; i++) diff += Math.Abs(l[i] - r[i]);
        Assert.True(diff / l.Length > 0.01);
    }

    // ---- filter -----------------------------------------------------------------------------

    [Fact]
    public void LowPass_Darkens_HighPass_RemovesBass()
    {
        var open = Engine();
        var lp = Engine((ParamId.FilterCutoff, 300f));
        var hp = Engine((ParamId.FilterType, (int)FilterType.HighPass), (ParamId.FilterCutoff, 3000f));
        foreach (var e in new[] { open, lp, hp }) e.Send(EngineCommand.NoteOn(45)); // 110 Hz saw
        var o = Render(open, Rate / 2).L;
        var l = Render(lp, Rate / 2).L;
        var h = Render(hp, Rate / 2).L;
        Assert.True(Brightness(l) < Brightness(o) / 3);
        Assert.True(Brightness(h) > Brightness(o) * 3);
    }

    [Fact]
    public void Resonance_BoostsAroundCutoff()
    {
        var flat = Engine((ParamId.OscModel, (int)OscModel.Wavetable), (ParamId.WtTable, 2), (ParamId.WtPosition, 1f), (ParamId.FilterCutoff, 1500f));
        var reso = Engine((ParamId.OscModel, (int)OscModel.Wavetable), (ParamId.WtTable, 2), (ParamId.WtPosition, 1f), (ParamId.FilterCutoff, 1500f), (ParamId.FilterResonance, 0.9f));
        flat.Send(EngineCommand.NoteOn(45));
        reso.Send(EngineCommand.NoteOn(45));
        Assert.True(Brightness(Render(reso, Rate / 2).L) > Brightness(Render(flat, Rate / 2).L) * 1.3);
    }

    // ---- modulation -------------------------------------------------------------------------

    [Fact]
    public void ZeroAmountSlots_ChangeNothing()
    {
        var plain = Engine();
        var routed = Engine();
        Slot(routed, 0, ModSource.Lfo1, ModDest.Pitch, 0f);
        Slot(routed, 1, ModSource.Random, ModDest.Cutoff, 0f);
        plain.Send(EngineCommand.NoteOn(60));
        routed.Send(EngineCommand.NoteOn(60));
        Assert.Equal(Render(plain, 4800).L, Render(routed, 4800).L);
    }

    [Fact]
    public void Lfo_ToLevel_IsTremolo()
    {
        var e = Engine((ParamId.Lfo1Shape, (int)LfoShape.Sine), (ParamId.Lfo1Rate, 4f));
        Slot(e, 0, ModSource.Lfo1, ModDest.Level, 0.9f);
        e.Send(EngineCommand.NoteOn(60));
        float[] s = Render(e, Rate).L;
        var windows = Enumerable.Range(0, 40).Select(w => Rms(s.AsSpan(w * 1200, 1200))).ToArray();
        Assert.True(windows.Max() > 4 * windows.Min(), $"max {windows.Max()} min {windows.Min()}");
    }

    [Fact]
    public void Lfo_ToPitch_IsVibrato()
    {
        var steady = Engine((ParamId.Osc1Waveform, (int)Waveform.Sine));
        var vibrato = Engine((ParamId.Osc1Waveform, (int)Waveform.Sine), (ParamId.Lfo1Rate, 3f));
        Slot(vibrato, 0, ModSource.Lfo1, ModDest.Pitch, 0.1f); // ±2.4 semitones
        steady.Send(EngineCommand.NoteOn(69));
        vibrato.Send(EngineCommand.NoteOn(69));

        static double PeriodSpread(float[] s)
        {
            var crossings = new List<int>();
            for (int i = 1; i < s.Length; i++) if (s[i - 1] < 0 && s[i] >= 0) crossings.Add(i);
            var periods = crossings.Zip(crossings.Skip(1), (a, b) => b - a).ToArray();
            return periods.Max() - periods.Min();
        }
        Assert.True(PeriodSpread(Render(vibrato, Rate).L) > PeriodSpread(Render(steady, Rate).L) + 10);
    }

    [Fact]
    public void ModEnv_ToCutoff_SweepsDown()
    {
        var e = Engine((ParamId.FilterCutoff, 200f), (ParamId.ModEnvAttack, 0.001f), (ParamId.ModEnvDecay, 0.3f), (ParamId.ModEnvSustain, 0f));
        Slot(e, 0, ModSource.ModEnv, ModDest.Cutoff, 1f);
        e.Send(EngineCommand.NoteOn(45));
        float[] s = Render(e, Rate).L;
        Assert.True(Brightness(s[480..4800]) > 3 * Brightness(s[(Rate / 2)..]));
    }

    // ---- effects ----------------------------------------------------------------------------

    private static float[] Impulse(int length)
    {
        var x = new float[length];
        x[0] = 1f;
        return x;
    }

    [Fact]
    public void Delay_EchoesAtDelayTime()
    {
        var d = new StereoDelay(Rate) { Time = 0.1f, Feedback = 0f, Mix = 1f, Mode = DelayMode.Stereo, Tone = 20000f };
        float[] l = Impulse(Rate / 2), r = Impulse(Rate / 2);
        d.Process(l, r);
        int peak = Array.IndexOf(l, l.Skip(10).Max(), 10);
        Assert.InRange(peak, 4790, 4810);
    }

    [Fact]
    public void PingPong_AlternatesSides()
    {
        var d = new StereoDelay(Rate) { Time = 0.05f, Feedback = 0.8f, Mix = 1f, Mode = DelayMode.PingPong, Tone = 20000f };
        float[] l = Impulse(Rate / 4), r = Impulse(Rate / 4);
        d.Process(l, r);
        double firstL = Rms(l.AsSpan(2300, 200)), firstR = Rms(r.AsSpan(2300, 200));
        double secondL = Rms(l.AsSpan(4700, 200)), secondR = Rms(r.AsSpan(4700, 200));
        Assert.True(firstL > 10 * firstR, "first echo should be left");
        Assert.True(secondR > 10 * secondL, "second echo should be right");
    }

    [Fact]
    public void Reverb_LongerDecayLeavesMoreTail_AndStaysBounded()
    {
        double Tail(float decay)
        {
            var rv = new Reverb(Rate) { Decay = decay, Mix = 1f, Predelay = 0f };
            float[] l = Impulse(Rate * 2), r = Impulse(Rate * 2);
            rv.Process(l, r);
            Assert.All(l, v => Assert.True(float.IsFinite(v) && MathF.Abs(v) < 2f));
            return Rms(l.AsSpan(Rate, Rate / 2));
        }
        double shortTail = Tail(0.5f), longTail = Tail(8f);
        Assert.True(longTail > 20 * shortTail, $"short {shortTail} long {longTail}");

        // Very long decay, fed continuously: must not blow up.
        var big = new Reverb(Rate) { Decay = 60f, Mix = 1f, Size = 1f, Damp = 0f };
        var rng = new Random(1);
        for (int block = 0; block < 400; block++)
        {
            float[] l = Enumerable.Range(0, 256).Select(_ => (float)(rng.NextDouble() - 0.5)).ToArray(), r = (float[])l.Clone();
            big.Process(l, r);
            Assert.True(l.Max(MathF.Abs) < 20f);
        }
    }

    [Fact]
    public void Reverb_IsStereo()
    {
        var rv = new Reverb(Rate) { Mix = 1f };
        float[] l = Impulse(Rate), r = Impulse(Rate);
        rv.Process(l, r);
        double diff = 0;
        for (int i = Rate / 10; i < Rate; i++) diff += Math.Abs(l[i] - r[i]);
        Assert.True(diff > 1);
    }

    private static float[] Sine(float hz, int frames, float amp = 0.5f) =>
        Enumerable.Range(0, frames).Select(i => amp * MathF.Sin(2 * MathF.PI * hz * i / Rate)).ToArray();

    /// <summary>Gain in dB a sine of <paramref name="hz"/> gets through an effect (measured after it settles).</summary>
    private delegate void Effect(Span<float> left, Span<float> right);

    private static double GainDb(Effect process, float hz)
    {
        float[] l = Sine(hz, Rate / 2), r = Sine(hz, Rate / 2);
        double before = Rms(l.AsSpan(Rate / 4));
        process(l, r);
        return 20 * Math.Log10(Rms(l.AsSpan(Rate / 4)) / before);
    }

    [Fact]
    public void FxChain_EncodesEveryOrder_AndMigratesTheOldThreeEffectOrders()
    {
        Assert.Equal(FxChain.Default, FxChain.Decode(FxChain.Encode(FxChain.Default)));
        var seen = new HashSet<string>();
        for (int code = 0; code < FxChain.Orders; code += 997)
        {
            int[] order = FxChain.Decode(code);
            Assert.Equal(FxChain.Count, order.Distinct().Count());
            Assert.Equal(code, FxChain.Encode(order));
            Assert.True(seen.Add(string.Join(",", order)));
        }
        Assert.Equal(FxChain.Encode(FxChain.Default), FxChain.Parse(FxChain.Describe(FxChain.Encode(FxChain.Default))));
        Assert.Equal(-1, FxChain.Parse("REVERB, NOPE"));
        Assert.Equal(-1, FxChain.Parse("REVERB, REVERB"));
        // Old order 5 was REVERB, DELAY, CHORUS: those stay in order at the end, the new effects go in front.
        Assert.Equal([FxChain.Drive, FxChain.Crush, FxChain.Eq, FxChain.Tremolo, FxChain.Phaser, FxChain.Flanger, FxChain.Reverb, FxChain.Delay, FxChain.Chorus],
            FxChain.Decode(FxChain.FromLegacyOrder(5)));
        Assert.Equal(FxChain.Encode(FxChain.Default), FxChain.FromLegacyOrder(0)); // the old INIT order is the new INIT order
    }

    [Fact]
    public void FxChain_ReorderIsHeard()
    {
        // Drive before reverb (default) vs reverb before drive: the reverb tail gets distorted only in the second.
        double TailBrightness(int[] order)
        {
            var e = Engine((ParamId.DriveMix, 1f), (ParamId.DriveGain, 36f), (ParamId.DriveShape, (int)DriveShape.Hard),
                (ParamId.ReverbMix, 1f), (ParamId.ReverbDecay, 4f), (ParamId.AmpRelease, 0.01f), (ParamId.FxChain, FxChain.Encode(order)));
            e.Send(EngineCommand.NoteOn(57));
            Render(e, Rate / 10);
            e.Send(EngineCommand.NoteOff(57));
            var (l, _) = Render(e, Rate);
            return Brightness(l[(Rate / 2)..]);
        }
        int[] reverbFirst = [FxChain.Reverb, .. FxChain.Default.Where(f => f != FxChain.Reverb)];
        Assert.True(TailBrightness(reverbFirst) > 1.5 * TailBrightness(FxChain.Default));
    }

    [Fact]
    public void Tremolo_ModulatesLevel_AndWidthOneIsAutoPan()
    {
        var t = new Tremolo(Rate) { Rate = 4f, Mix = 1f, Shape = TremoloShape.Sine };
        float[] l = Enumerable.Repeat(0.5f, Rate).ToArray(), r = (float[])l.Clone();
        t.Process(l, r);
        Assert.InRange(l.Max(), 0.49f, 0.5f);
        Assert.InRange(l.Skip(100).Min(), 0f, 0.01f);
        Assert.Equal(l, r); // WIDTH 0: both sides together

        var pan = new Tremolo(Rate) { Rate = 4f, Mix = 1f, Width = 1f };
        l = Enumerable.Repeat(0.5f, Rate).ToArray(); r = (float[])l.Clone();
        pan.Process(l, r);
        for (int i = 1000; i < Rate; i += 997) Assert.InRange(l[i] + r[i], 0.48f, 0.52f); // opposite phases: L + R stays constant
    }

    [Fact]
    public void Drive_AddsHarmonics_WithoutGettingLouder()
    {
        float[] clean = Sine(220, Rate / 2, 0.25f);
        foreach (DriveShape shape in Enum.GetValues<DriveShape>())
        {
            var d = new Drive(Rate) { Gain = 30f, Tone = 20000f, Mix = 1f, Shape = shape };
            float[] l = (float[])clean.Clone(), r = (float[])clean.Clone();
            d.Process(l, r);
            Assert.True(Brightness(l[1000..]) > 2 * Brightness(clean[1000..]), $"{shape} should add harmonics");
            Assert.InRange(Rms(l.AsSpan(1000)) / Rms(clean.AsSpan(1000)), 0.5, 2.5);
            Assert.All(l, v => Assert.True(MathF.Abs(v) < 1.2f));
        }
    }

    [Fact]
    public void Phaser_And_Flanger_CarveNotches_AndStayBounded()
    {
        // Static settings (rate ~0): the response is a fixed filter with deep notches somewhere.
        var ph = new Phaser(Rate) { Rate = 0.01f, Depth = 0f, Feedback = 0f, Mix = 1f, Stages = 4 };
        double[] phaser = [.. new[] { 100f, 200f, 300f, 400f, 600f, 1000f, 3000f }.Select(hz => GainDb(ph.Process, hz))];
        Assert.True(phaser.Min() < -12, string.Join(", ", phaser));
        Assert.True(phaser.Max() > -1.5, string.Join(", ", phaser));

        var fl = new Flanger(Rate) { Rate = 0.01f, Depth = 0f, Delay = 1f, Feedback = 0f, Mix = 1f };
        Assert.True(GainDb(fl.Process, 500f) < -15); // first notch of a 1 ms comb at 500 Hz
        Assert.True(GainDb(fl.Process, 1000f) > -1);

        var hot = new Flanger(Rate) { Rate = 2f, Feedback = -0.95f, Mix = 1f };
        var hotPhaser = new Phaser(Rate) { Rate = 2f, Feedback = 0.9f, Stages = 12, Mix = 1f };
        var rng = new Random(2);
        for (int block = 0; block < 400; block++)
        {
            float[] l = Enumerable.Range(0, 256).Select(_ => (float)(rng.NextDouble() - 0.5)).ToArray(), r = (float[])l.Clone();
            hot.Process(l, r);
            hotPhaser.Process(l, r);
            Assert.True(l.Max(MathF.Abs) < 20f);
        }
    }

    [Fact]
    public void Crush_QuantisesToBits_AndHoldsAtRate()
    {
        var c = new Crush(Rate) { Bits = 3f, Rate = Rate / 4f, Mix = 1f };
        float[] l = Sine(100, 4800), r = Sine(100, 4800);
        c.Process(l, r);
        Assert.All(l, v => Assert.Equal(0f, v * 4 - MathF.Round(v * 4), 4)); // 3 bits: steps of 1/4
        int changes = Enumerable.Range(1, l.Length - 1).Count(i => l[i] != l[i - 1]);
        Assert.InRange(changes, 10, l.Length / 4 + 1); // a new value at most every 4th sample (12 kHz)

        var quiet = new Crush(Rate) { Bits = 16f, Rate = Rate, Noise = 1f, Mix = 1f };
        float[] silent = new float[Rate / 10], silentR = new float[Rate / 10];
        quiet.Process(silent, silentR);
        Assert.InRange(Rms(silent), 0.01, 0.05); // hiss
    }

    [Fact]
    public void Eq_BoostsAndCutsItsBands_AndAmountScalesIt()
    {
        Assert.InRange(GainDb(new Eq(Rate) { Low = 12f, Mix = 1f }.Process, 40f), 10.5, 12.5);
        Assert.InRange(GainDb(new Eq(Rate) { Low = 12f, Mix = 1f }.Process, 4000f), -0.5, 0.5);
        Assert.InRange(GainDb(new Eq(Rate) { Mid = -12f, MidFreq = 1000f, Mix = 1f }.Process, 1000f), -12.5, -11.5);
        Assert.InRange(GainDb(new Eq(Rate) { High = 9f, Mix = 1f }.Process, 15000f), 8f, 9.5);
        Assert.InRange(GainDb(new Eq(Rate) { High = 9f, Mix = 0.5f }.Process, 15000f), 3.8, 4.8);
    }

    [Fact]
    public void FullPatch_StaysInRange_AndDoesNotAllocate()
    {
        var e = Engine((ParamId.ChorusMix, 1f), (ParamId.DelayMix, 1f), (ParamId.DelayFeedback, 0.95f), (ParamId.ReverbMix, 1f),
            (ParamId.ReverbDecay, 20f), (ParamId.Spread, 1f), (ParamId.FilterResonance, 1f), (ParamId.FilterDrive, 1f),
            (ParamId.Lfo2Mode, (int)LfoMode.Retrig), (ParamId.TremoloMix, 0.5f), (ParamId.TremoloSync, 1), (ParamId.DriveMix, 1f),
            (ParamId.DriveGain, 36f), (ParamId.PhaserMix, 1f), (ParamId.PhaserStages, 12), (ParamId.PhaserFeedback, 0.9f),
            (ParamId.FlangerMix, 1f), (ParamId.FlangerFeedback, -0.95f), (ParamId.CrushMix, 1f), (ParamId.CrushNoise, 1f),
            (ParamId.EqMix, 1f), (ParamId.EqLow, 15f), (ParamId.EqMid, 15f), (ParamId.EqHigh, 15f));
        ModSource[] sources = [ModSource.Lfo1, ModSource.Lfo2, ModSource.Lfo3, ModSource.ModEnv, ModSource.AmpEnv, ModSource.Velocity, ModSource.Note, ModSource.Random];
        ModDest[] dests = [ModDest.Pitch, ModDest.Level, ModDest.Pan, ModDest.Cutoff, ModDest.Resonance, ModDest.WtPosition, ModDest.FmAmount, ModDest.GrSpray];
        for (int s = 0; s < ModMatrix.Slots; s++) Slot(e, s, sources[s], dests[s], 0.7f);

        var buffer = new float[512];
        foreach (OscModel model in Enum.GetValues<OscModel>())
        {
            e.Send(EngineCommand.Set(ParamId.OscModel, (int)model));
            for (int n = 0; n < SynthEngine.VoiceCount; n++) e.Send(EngineCommand.NoteOn(40 + n * 5));
            e.Render(buffer, 2);

            float peak = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 300; i++)
            {
                // A new order now and then. (Not every block: swapping two delay-based effects back and forth
                // each block feeds each one's stored output back into the other, a loop no real edit makes.)
                if (i % 50 == 0) e.Send(EngineCommand.Set(ParamId.FxChain, i * 7919 % FxChain.Orders));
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
