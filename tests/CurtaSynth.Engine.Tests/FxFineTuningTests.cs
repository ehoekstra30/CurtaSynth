using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Engine.Dsp.Fx;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Pages;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Engine.Tests;

/// <summary>The effects' second-bank and MORE settings: what each one does, and that extremes stay stable.</summary>
public class FxFineTuningTests
{
    private const int Rate = 48000;

    private delegate void Effect(Span<float> left, Span<float> right);

    private static double Rms(ReadOnlySpan<float> s)
    {
        double sum = 0;
        foreach (float v in s) sum += v * v;
        return Math.Sqrt(sum / Math.Max(1, s.Length));
    }

    private static double Db(double ratio) => 20 * Math.Log10(Math.Max(ratio, 1e-12));

    /// <summary>Level of one frequency (Goertzel, Hann window), as a sine amplitude.</summary>
    private static double Level(ReadOnlySpan<float> s, double hz)
    {
        double re = 0, im = 0;
        for (int i = 0; i < s.Length; i++)
        {
            double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / s.Length), p = 2 * Math.PI * hz * i / Rate;
            re += w * s[i] * Math.Cos(p);
            im += w * s[i] * Math.Sin(p);
        }
        return 4 * Math.Sqrt(re * re + im * im) / s.Length;
    }

    private static float[] Sine(float hz, float seconds, float amp = 0.3f, float total = 0)
    {
        var s = new float[(int)(Math.Max(seconds, total) * Rate)];
        for (int i = 0; i < (int)(seconds * Rate); i++) s[i] = amp * MathF.Sin(2 * MathF.PI * hz * i / Rate);
        return s;
    }

    private static float[] Noise(float seconds, float total, float amp = 0.3f)
    {
        var rng = new Random(5);
        var s = new float[(int)(total * Rate)];
        for (int i = 0; i < (int)(seconds * Rate); i++) s[i] = amp * (float)(rng.NextDouble() * 2 - 1);
        return s;
    }

    private static (float[] L, float[] R) Run(Effect effect, float[] input)
    {
        float[] l = (float[])input.Clone(), r = (float[])input.Clone();
        for (int at = 0; at < l.Length; at += 256)
        {
            int n = Math.Min(256, l.Length - at);
            effect(l.AsSpan(at, n), r.AsSpan(at, n));
        }
        return (l, r);
    }

    private static Reverb Wet(float decay = 2f) => new(Rate) { Mix = 1f, WetOnly = true, Decay = decay, Damp = 0.2f, Predelay = 0f };

    // ---- reverb -----------------------------------------------------------------------------

    [Fact]
    public void Reverb_Freeze_HoldsTheTail_IgnoresInput_AndReleases()
    {
        var rv = Wet();
        Run(rv.Process, Noise(1f, 1f));
        rv.Freeze = true;
        var held = Run(rv.Process, new float[Rate * 20]).L;
        double early = Rms(held.AsSpan(Rate, Rate)), late = Rms(held.AsSpan(19 * Rate, Rate));
        Assert.InRange(Db(late / early), -0.5, 0.5);

        var played = Run(rv.Process, Noise(1f, 2f, 0.9f)).L; // loud input changes nothing
        Assert.InRange(Db(Rms(played.AsSpan(Rate)) / late), -0.5, 0.5);

        rv.Freeze = false;
        var released = Run(rv.Process, new float[Rate * 4]).L;
        Assert.True(Db(Rms(released.AsSpan(3 * Rate)) / late) < -50);
    }

    [Fact]
    public void Reverb_Freeze_DoesNotClick()
    {
        var rv = Wet(6f);
        float[] input = Sine(200, 3f);
        var l = Run(rv.Process, input[..Rate]).L;
        double steady = MaxStep(l.AsSpan(Rate / 2));
        rv.Freeze = true;
        var after = Run(rv.Process, input[..Rate]).L;
        Assert.True(MaxStep(after) < 2 * steady, $"{MaxStep(after)} against {steady}");

        static double MaxStep(ReadOnlySpan<float> s)
        {
            double max = 0;
            for (int i = 1; i < s.Length; i++) max = Math.Max(max, Math.Abs(s[i] - s[i - 1]));
            return max;
        }
    }

    [Fact]
    public void Reverb_BassScalesOnlyTheLowDecay()
    {
        double Tail(float bass, float hz)
        {
            var rv = Wet();
            rv.Bass = bass;
            return Rms(Run(rv.Process, Sine(hz, 1f, total: 2.5f)).L.AsSpan(2 * Rate, Rate / 2));
        }
        Assert.True(Db(Tail(2f, 80) / Tail(1f, 80)) > 8);
        Assert.True(Db(Tail(0.4f, 80) / Tail(1f, 80)) < -15);
        Assert.InRange(Db(Tail(2f, 4000) / Tail(1f, 4000)), -3, 3);
    }

    [Fact]
    public void Reverb_CutsFilterWhatGoesIn()
    {
        double Out(float lowCut, float highCut, float hz)
        {
            var rv = Wet();
            (rv.LowCut, rv.HighCut) = (lowCut, highCut);
            return Rms(Run(rv.Process, Sine(hz, 2f)).L.AsSpan(Rate));
        }
        Assert.True(Db(Out(500, 20000, 60) / Out(0, 20000, 60)) < -14);
        Assert.True(Db(Out(0, 1000, 8000) / Out(0, 20000, 8000)) < -14);
        Assert.InRange(Db(Out(20, 20000, 1000) / Out(0, 20000, 1000)), -1, 1);
    }

    [Fact]
    public void Reverb_ShimmerAddsTheOctave_AndAlwaysDiesAway()
    {
        double Octave(float shimmer)
        {
            var rv = Wet(4f);
            rv.Shimmer = shimmer;
            float[] tail = Run(rv.Process, Sine(440, 2f)).L[Rate..];
            return Db(Level(tail, 880) / Level(tail, 440)); // the shifter's splices spread it a little; this is the peak
        }
        Assert.True(Octave(0f) < -50, $"{Octave(0f)}");
        Assert.True(Octave(1f) > -30, $"{Octave(1f)}");

        foreach (float decay in new[] { 0.5f, 5f, 20f })
        {
            var rv = Wet(decay);
            (rv.Shimmer, rv.Damp, rv.Bass, rv.Size) = (1f, 0f, 2f, 1f);
            var l = Run(rv.Process, Noise(4f, 4f + decay * 4)).L;
            Assert.All(l, v => Assert.True(MathF.Abs(v) < 8f));
            double playing = Rms(l.AsSpan(3 * Rate, Rate)), end = Rms(l.AsSpan(l.Length - Rate / 2));
            Assert.True(Db(end / playing) < -25, $"decay {decay}: {Db(end / playing)} dB");
        }
    }

    [Fact]
    public void Reverb_EarlyReflectionsArriveBeforeTheTail_AndWidthZeroIsMono()
    {
        float[] click = new float[Rate / 2];
        click[0] = 1f;
        double First(float early)
        {
            var rv = Wet();
            rv.Early = early;
            return Rms(Run(rv.Process, click).L.AsSpan(200, 700));
        }
        Assert.True(First(1f) > 3 * First(0f) + 0.001);

        var mono = Wet();
        (mono.Width, mono.Early) = (0f, 1f);
        var (l, r) = Run(mono.Process, click);
        for (int i = 0; i < l.Length; i++) Assert.Equal(l[i], r[i], 5);
    }

    [Fact]
    public void Duck_LowersTheWetSoundOnlyWhileTheInputPlays()
    {
        (double Playing, double After) Levels(Effect fx)
        {
            var l = Run(fx, Sine(300, 2f, 0.4f, total: 5f)).L;
            return (Rms(l.AsSpan(Rate, Rate)), Rms(l.AsSpan(4 * Rate, Rate / 2)));
        }
        var open = Levels(Wet(5f).Process);
        var rv = Wet(5f);
        rv.Duck = 1f;
        var ducked = Levels(rv.Process);
        Assert.True(Db(ducked.Playing / open.Playing) < -8);
        Assert.InRange(Db(ducked.After / open.After), -1, 0.1);

        StereoDelay Echo(float duck) => new(Rate) { Mix = 1f, WetOnly = true, Time = 0.5f, Feedback = 0.9f, Duck = duck };
        var plain = Levels(Echo(0f).Process);
        var duckedEcho = Levels(Echo(1f).Process);
        Assert.True(Db(duckedEcho.Playing / plain.Playing) < -8);
        Assert.InRange(Db(duckedEcho.After / plain.After), -1, 0.1);
    }

    // ---- delay ------------------------------------------------------------------------------

    [Fact]
    public void Delay_OffsetMovesOnlyTheRightSide()
    {
        var d = new StereoDelay(Rate) { Time = 0.1f, Offset = 0.5f, Feedback = 0f, Mix = 1f, WetOnly = true, Mode = DelayMode.Stereo };
        float[] click = new float[Rate / 2];
        click[0] = 1f;
        var (l, r) = Run(d.Process, click);
        Assert.InRange(Array.IndexOf(l, l.Max()), 4790, 4810);
        Assert.InRange(Array.IndexOf(r, r.Max()), 7190, 7210);
    }

    [Fact]
    public void Delay_LowCutThinsRepeats_DiffusionSpreadsThem_AndExtremesStayBounded()
    {
        double Repeats(float cut, float hz)
        {
            var d = new StereoDelay(Rate) { Time = 0.2f, Feedback = 0.8f, Mix = 1f, WetOnly = true, Tone = 20000f, LowCut = cut };
            return Rms(Run(d.Process, Sine(hz, 0.2f, total: 1.6f)).L.AsSpan((int)(1.2 * Rate)));
        }
        Assert.True(Db(Repeats(400, 80) / Repeats(0, 80)) < -20);

        float Peak(float diffusion)
        {
            var d = new StereoDelay(Rate) { Time = 0.1f, Feedback = 0f, Mix = 1f, WetOnly = true, Diffusion = diffusion };
            float[] click = new float[Rate / 2];
            click[0] = 1f;
            return Run(d.Process, click).L.Max(MathF.Abs);
        }
        Assert.True(Peak(1f) < 0.5f * Peak(0f));

        foreach (DelayMode mode in Enum.GetValues<DelayMode>())
        {
            var hot = new StereoDelay(Rate)
            {
                Mode = mode, Time = 0.05f, Feedback = 0.95f, Tone = 20000f, Mix = 1f, WetOnly = true,
                Diffusion = 1f, Drive = 1f, Mod = 1f, ModRate = 5f, Offset = -0.5f, LowCut = 20f,
            };
            var l = Run(hot.Process, Noise(5f, 12f)).L;
            Assert.All(l, v => Assert.True(MathF.Abs(v) < 8f));
            Assert.True(Rms(l.AsSpan(11 * Rate)) < 0.05 * Rms(l.AsSpan(4 * Rate, Rate)));
        }
    }

    // ---- the rest ---------------------------------------------------------------------------

    [Fact]
    public void Chorus_StaysAtASimilarLevel_AndBounded_WithMoreVoicesAndFeedback()
    {
        double Out(int voices, float feedback)
        {
            var c = new Chorus(Rate) { Mix = 1f, Voices = voices, Feedback = feedback, Rate = 0.8f };
            var l = Run(c.Process, Noise(3f, 3f)).L;
            Assert.All(l, v => Assert.True(MathF.Abs(v) < 6f));
            return Rms(l.AsSpan(Rate));
        }
        double one = Out(1, 0f);
        Assert.InRange(Db(Out(2, 0f) / one), -2, 2);
        Assert.InRange(Db(Out(3, 0f) / one), -2, 2);
        Out(3, 0.9f);
        Out(1, 0.9f);
    }

    [Fact]
    public void Tremolo_SkewSetsTheLoudShare()
    {
        double Loud(float skew)
        {
            var t = new Tremolo(Rate) { Rate = 4f, Mix = 1f, Shape = TremoloShape.Square, Skew = skew };
            var l = Run(t.Process, Enumerable.Repeat(0.5f, Rate).ToArray()).L;
            return l.Count(v => v > 0.25f) / (double)l.Length;
        }
        Assert.InRange(Loud(0.5f), 0.48, 0.52);
        Assert.InRange(Loud(0.2f), 0.18, 0.22);
    }

    [Fact]
    public void Drive_BiasAddsEvenHarmonics_LowCutKeepsBassOut_AndOutputIsDecibels()
    {
        float[] Out(float hz, float bias = 0, float lowCut = 0, float output = 0)
        {
            var d = new Drive(Rate) { Gain = 18f, Tone = 20000f, Mix = 1f, Bias = bias, LowCut = lowCut, Output = output };
            return Run(d.Process, Sine(hz, 1f, 0.25f)).L[(Rate / 2)..];
        }
        double Even(float[] s) => Db(Level(s, 440) / Level(s, 220));
        Assert.True(Even(Out(220)) < -60);
        Assert.True(Even(Out(220, bias: 0.6f)) > -25);
        Assert.True(Db(Rms(Out(50, lowCut: 1000f)) / Rms(Out(50))) < -4);
        Assert.InRange(Db(Rms(Out(220, output: 6f)) / Rms(Out(220))), 5.9, 6.1);
        Assert.InRange(Out(220, bias: 1f).Average(), -0.01, 0.01); // no DC
    }

    [Fact]
    public void Eq_FrequenciesAndWidthMoveTheBands()
    {
        double Gain(Eq eq, float hz) => Db(Rms(Run(eq.Process, Sine(hz, 0.5f)).L.AsSpan(Rate / 4)) / Rms(Sine(hz, 0.5f).AsSpan(Rate / 4)));
        Eq Mid(float q) => new(Rate) { Mid = 12f, MidFreq = 1000f, MidQ = q, Mix = 1f };
        Assert.InRange(Gain(Mid(8f), 1000), 11.5, 12.5);
        Assert.True(Gain(Mid(8f), 1500) < 1.5);
        Assert.True(Gain(Mid(0.3f), 1500) > 9);
        Assert.True(Gain(new Eq(Rate) { Low = 12f, LowFreq = 450f, Mix = 1f }, 300) > Gain(new Eq(Rate) { Low = 12f, LowFreq = 50f, Mix = 1f }, 300) + 6);
        Assert.True(Gain(new Eq(Rate) { High = 12f, HighFreq = 1600f, Mix = 1f }, 3000) > Gain(new Eq(Rate) { High = 12f, HighFreq = 15000f, Mix = 1f }, 3000) + 6);
    }

    [Fact]
    public void Crush_JitterMakesHoldsUneven_AndToneDarkens()
    {
        int[] Holds(float jitter)
        {
            var c = new Crush(Rate) { Bits = 16f, Rate = 4000f, Mix = 1f, Jitter = jitter };
            var l = Run(c.Process, Sine(50, 1f)).L;
            var at = Enumerable.Range(1, l.Length - 1).Where(i => l[i] != l[i - 1]).ToArray();
            return [.. at.Zip(at.Skip(1), (a, b) => b - a)];
        }
        int[] steady = Holds(0f), uneven = Holds(1f);
        Assert.Equal(12, steady.Order().ElementAt(steady.Length / 2));
        Assert.True(uneven.Distinct().Count() > 10);
        Assert.InRange(uneven.Average(), 10, 15); // the same rate on average

        double High(float tone)
        {
            var c = new Crush(Rate) { Bits = 4f, Rate = 6000f, Mix = 1f, Tone = tone };
            return Level(Run(c.Process, Sine(500, 1f)).L, 5500); // the first alias image
        }
        Assert.True(Db(High(1000f) / High(20000f)) < -12);
    }

    [Fact]
    public void Flanger_And_Phaser_ExtremesStayBounded()
    {
        var fl = new Flanger(Rate) { Feedback = 0.95f, Rate = 2f, Mix = 1f, Tone = 800f, LowCut = 300f, Width = 1f };
        var ph = new Phaser(Rate) { Feedback = 0.9f, Stages = 12, Rate = 2f, Mix = 1f, Freq = 3200f, Depth = 1f, Width = 1f };
        Assert.All(Run(fl.Process, Noise(3f, 3f)).L, v => Assert.True(MathF.Abs(v) < 10f));
        Assert.All(Run(ph.Process, Noise(3f, 3f)).L, v => Assert.True(MathF.Abs(v) < 10f));
    }

    [Fact]
    public void EveryFineTuningSettingAtItsExtreme_DoesNotAllocate()
    {
        var e = new SynthEngine(Rate);
        foreach (ParamId mix in new[] { ParamId.ChorusMix, ParamId.DelayMix, ParamId.ReverbMix, ParamId.TremoloMix, ParamId.DriveMix, ParamId.PhaserMix, ParamId.FlangerMix, ParamId.CrushMix, ParamId.EqMix })
            e.Send(EngineCommand.Set(mix, 1f));
        for (ParamId id = ParamId.ReverbDiffusion; id <= ParamId.EqHighFreq; id++)
            if (id != ParamId.ReverbFreeze) e.Send(EngineCommand.Set(id, 1f));
        foreach (ParamId cut in new[] { ParamId.ReverbLowCut, ParamId.DelayLowCut, ParamId.ChorusLowCut, ParamId.DriveLowCut, ParamId.FlangerLowCut })
            e.Send(EngineCommand.Set(cut, 200f));
        e.Send(EngineCommand.NoteOn(50));
        var buffer = new float[512];
        for (int i = 0; i < 50; i++) e.Render(buffer, 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++)
        {
            if (i % 60 == 0) e.Send(EngineCommand.Set(ParamId.ReverbFreeze, i / 60 % 2));
            e.Render(buffer, 2);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.All(buffer, v => Assert.InRange(v, -1f, 1f));
    }

    // ---- pages and presets ------------------------------------------------------------------

    private readonly FakeEngine _engine = new();
    private readonly FakePanel _panel = new();

    private static void Click(UiRoot ui, int encoder)
    {
        ui.HandleEvent(ControlEvent.Push(encoder, true));
        ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    [Fact]
    public void Defaults_AreExactlyNeutral()
    {
        var output = new OutputControls();
        foreach (ParamControl c in output.All)
        {
            float? neutral = c.Param switch
            {
                ParamId.ReverbDiffusion => EngineDefaults.ReverbDiffusion, ParamId.ReverbWidth => 1f, ParamId.ReverbBass => 1f,
                ParamId.ReverbHighCut or ParamId.FlangerTone or ParamId.CrushTone => 20000f,
                ParamId.ReverbMod => EngineDefaults.ReverbMod, ParamId.ReverbModRate => EngineDefaults.ReverbModRate,
                ParamId.DelayWidth => 1f, ParamId.DelayOffset => 0f, ParamId.ChorusDelay => EngineDefaults.ChorusDelay,
                ParamId.ChorusWidth or ParamId.PhaserWidth or ParamId.FlangerWidth or ParamId.TremoloSkew => 0.5f,
                ParamId.TremoloSmooth => EngineDefaults.TremoloSmooth, ParamId.PhaserFreq => EngineDefaults.PhaserFreq,
                ParamId.EqLowFreq => EngineDefaults.EqLowFreq, ParamId.EqMidQ => EngineDefaults.EqMidQ, ParamId.EqHighFreq => EngineDefaults.EqHighFreq,
                ParamId.ReverbLowCut or ParamId.DelayLowCut or ParamId.ChorusLowCut or ParamId.DriveLowCut or ParamId.FlangerLowCut => 0f,
                ParamId.DriveBias or ParamId.DriveOutput or ParamId.CrushJitter => 0f,
                _ => null,
            };
            if (neutral is { } n) Assert.True(MathF.Abs(c.Value - n) <= 1e-4f * MathF.Max(1e-3f, MathF.Abs(n)), $"{c.Param}: {c.Value} is not {n}");
        }
    }

    [Fact]
    public void MorePages_OpenFromTheirEffect_AndDecayClickFreezes()
    {
        var ui = new UiRoot(_engine, _panel, ContentLibrary.BuiltIn);
        ui.GoTo("REVERB");
        Assert.Equal(["DIFFUSE", "WIDTH", "MORE", "MIX"], _panel.Labels[4..8]);
        Click(ui, 7); // MIX has nowhere to lead from here
        Assert.Equal("REVERB", ui.CurrentPage.Title);
        Click(ui, 6);
        Assert.Equal("REVERB MORE", ui.CurrentPage.Title);
        ui.HandleEvent(ControlEvent.Turn(6, 10));
        Assert.Equal(0.2f, _engine.Last(ParamId.ReverbShimmer)!.Value, 3);
        Click(ui, Panel.PageEncoder);
        Assert.Equal("REVERB", ui.CurrentPage.Title);

        Click(ui, 0);
        Assert.Equal(1f, _engine.Last(ParamId.ReverbFreeze));
        Assert.Equal("FROZEN", _panel.Labels[0]);
        Click(ui, 0);
        Assert.Equal(0f, _engine.Last(ParamId.ReverbFreeze));
        Assert.Equal("DECAY", _panel.Labels[0]);

        ui.GoTo("DELAY");
        Click(ui, 6);
        Assert.Equal("DELAY MORE", ui.CurrentPage.Title);
        ui.GoTo("PHASER");
        Click(ui, 0);
        Assert.Equal(1f, _engine.Last(ParamId.PhaserSync));
    }

    [Fact]
    public void Presets_EachMatchThemselves_AndLeaveNothingBehind()
    {
        var ui = new UiRoot(_engine, _panel, ContentLibrary.BuiltIn);
        ui.GoTo(PageKeys.Fx);
        var page = (FxPage)ui.CurrentPage;
        var controls = ui.Session.Registry.Controls;
        for (int at = 0; at < FxChain.Count; at++)
        {
            int fx = page.Selected;
            for (int p = 0; p < FxPresets.For(fx).Count; p++)
            {
                page.ApplyPreset(fx, FxPresets.For(fx)[p]);
                Assert.True(page.Preset == p, $"{FxChain.Names[fx]} {FxPresets.For(fx)[p].Name} shows as {page.Preset}");
                foreach (var (param, value) in FxPresets.For(fx)[p].Settings) // in range, not clipped by its knob
                {
                    float got = controls.Single(c => c.Param == param).Value;
                    Assert.True(MathF.Abs(got - value) <= 0.06f * MathF.Abs(value) + 0.011f, $"{FxPresets.For(fx)[p].Name} {param}: {got} for {value}");
                }
            }
            ui.HandleEvent(ControlEvent.Turn(0, 1));
        }

        // SHIMMER then ROOM: the shimmer is gone, and touching a setting ROOM doesn't list makes it CUSTOM.
        while (page.Selected != FxChain.Reverb) ui.HandleEvent(ControlEvent.Turn(0, 1));
        page.ApplyPreset(FxChain.Reverb, FxPresets.For(FxChain.Reverb).Single(p => p.Name == "SHIMMER"));
        page.ApplyPreset(FxChain.Reverb, FxPresets.For(FxChain.Reverb).Single(p => p.Name == "ROOM"));
        Assert.Equal(0f, controls.Single(c => c.Param == ParamId.ReverbShimmer).Value);
        controls.Single(c => c.Param == ParamId.ReverbShimmer).SetValue(0.5f);
        Assert.Equal(-1, page.Preset);
    }
}
