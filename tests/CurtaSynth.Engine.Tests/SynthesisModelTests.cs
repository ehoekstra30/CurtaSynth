using CurtaSynth.Content;
using CurtaSynth.Core;

namespace CurtaSynth.Engine.Tests;

public class SynthesisModelTests
{
    private const int Rate = 48000;

    private static float[] Render(SynthEngine engine, int frames)
    {
        var stereo = new float[256 * 2];
        var mono = new float[frames];
        for (int done = 0; done < frames; done += 256)
        {
            int n = Math.Min(256, frames - done);
            engine.Render(stereo.AsSpan(0, n * 2), 2);
            for (int i = 0; i < n; i++) mono[done + i] = stereo[i * 2];
        }
        return mono;
    }

    private static SynthEngine Engine(OscModel model, ContentLibrary? content = null, params (ParamId Id, float Value)[] extra)
    {
        var e = new SynthEngine(Rate, content);
        e.Send(EngineCommand.Set(ParamId.OscModel, (int)model));
        e.Send(EngineCommand.Set(ParamId.Osc1Level, 1f));
        e.Send(EngineCommand.Set(ParamId.AmpSustain, 1f));
        foreach (var (id, v) in extra) e.Send(EngineCommand.Set(id, v));
        return e;
    }

    private static int RisingCrossings(float[] s)
    {
        float mean = s.Average();
        int n = 0;
        for (int i = 1; i < s.Length; i++) if (s[i - 1] < mean && s[i] >= mean) n++;
        return n;
    }

    /// <summary>Energy of the first difference relative to the signal: a crude brightness measure.</summary>
    private static double Brightness(float[] s)
    {
        double e = 0, d = 0;
        for (int i = 1; i < s.Length; i++) { e += s[i] * s[i]; d += (s[i] - s[i - 1]) * (s[i] - s[i - 1]); }
        return d / e;
    }

    [Fact]
    public void Wavetable_PlaysTheNote()
    {
        // CLASSIC table at position 0 is a sine.
        var e = Engine(OscModel.Wavetable, null, (ParamId.WtTable, 0), (ParamId.WtPosition, 0));
        e.Send(EngineCommand.NoteOn(69));
        Render(e, Rate / 10);
        Assert.InRange(RisingCrossings(Render(e, Rate)), 438, 442);
    }

    [Fact]
    public void Wavetable_PositionChangesTimbre()
    {
        var dark = Engine(OscModel.Wavetable, null, (ParamId.WtTable, 0), (ParamId.WtPosition, 0));
        var bright = Engine(OscModel.Wavetable, null, (ParamId.WtTable, 0), (ParamId.WtPosition, 1)); // square end
        dark.Send(EngineCommand.NoteOn(57));
        bright.Send(EngineCommand.NoteOn(57));
        Render(dark, Rate / 5); Render(bright, Rate / 5);
        Assert.True(Brightness(Render(bright, Rate / 2)) > 5 * Brightness(Render(dark, Rate / 2)));
    }

    [Fact]
    public void Fm_AdditiveAlgorithmPlaysTheNote()
    {
        var e = Engine(OscModel.Fm, null, (ParamId.FmAlgorithm, 7),
            (ParamId.FmRatio2, 1), (ParamId.FmLevel2, 0), (ParamId.FmSustain1, 1));
        e.Send(EngineCommand.NoteOn(69));
        Render(e, Rate / 10);
        Assert.InRange(RisingCrossings(Render(e, Rate)), 438, 442);
    }

    [Fact]
    public void Fm_ModulatorLevelAddsBrightness()
    {
        (ParamId, float)[] common = [(ParamId.FmAlgorithm, 0), (ParamId.FmSustain1, 1), (ParamId.FmSustain2, 1), (ParamId.FmRatio2, 1)];
        var pure = Engine(OscModel.Fm, null, [.. common, (ParamId.FmLevel2, 0f)]);
        var modulated = Engine(OscModel.Fm, null, [.. common, (ParamId.FmLevel2, 0.8f)]);
        pure.Send(EngineCommand.NoteOn(57));
        modulated.Send(EngineCommand.NoteOn(57));
        Render(pure, Rate / 5); Render(modulated, Rate / 5);
        Assert.True(Brightness(Render(modulated, Rate / 2)) > 4 * Brightness(Render(pure, Rate / 2)));
    }

    [Fact]
    public void Granular_FollowsTheKeyboard()
    {
        // Source: a 2 s sine at the root (C4). Play C5: grains should come out an octave up.
        var sine = new float[Rate * 2];
        for (int i = 0; i < sine.Length; i++) sine[i] = MathF.Sin(2 * MathF.PI * 261.6256f * i / Rate);
        var content = ContentLibrary.Create(BuiltInContent.Wavetables().Take(1), [new SampleSource("SINE", sine, Rate)]);

        var e = Engine(OscModel.Granular, content, (ParamId.GrSource, 0), (ParamId.GrSpray, 0), (ParamId.GrSize, 0.2f),
            (ParamId.GrDensity, 10f), (ParamId.GrPitchRandom, 0), (ParamId.GrShape, 1));
        e.Send(EngineCommand.NoteOn(72));
        Render(e, Rate / 5);
        float[] s = Render(e, Rate);
        Assert.True(s.Max(MathF.Abs) > 0.1f);
        Assert.InRange(RisingCrossings(s), 523 * 0.95, 523 * 1.05);
    }

    [Fact]
    public void Granular_MissingSourceIsSilentNotBroken()
    {
        var e = Engine(OscModel.Granular, null, (ParamId.GrSource, 999));
        e.Send(EngineCommand.NoteOn(60));
        Assert.All(Render(e, Rate / 4), v => Assert.Equal(0f, v));
    }

    [Fact]
    public void Granular_PublishesGrainsForTheDisplay()
    {
        var e = Engine(OscModel.Granular, null, (ParamId.GrDensity, 100f), (ParamId.GrSize, 0.2f));
        e.Send(EngineCommand.NoteOn(60));
        Render(e, Rate / 5);
        var pos = new float[GrainMonitor.MaxGrains];
        var amp = new float[GrainMonitor.MaxGrains];
        int n = e.Grains.Read(pos, amp);
        Assert.InRange(n, 5, GrainMonitor.MaxGrains);
        Assert.All(pos[..n], p => Assert.InRange(p, 0f, 1f));
    }

    [Theory]
    [InlineData(OscModel.Analog)]
    [InlineData(OscModel.Wavetable)]
    [InlineData(OscModel.Fm)]
    [InlineData(OscModel.Granular)]
    public void EveryModel_ChordStaysInRange(OscModel model)
    {
        var e = Engine(model, null, (ParamId.FmFeedback, 1f), (ParamId.FmLevel2, 1f), (ParamId.WtPosition, 1f), (ParamId.GrDensity, 200f));
        for (int n = 0; n < SynthEngine.VoiceCount; n++) e.Send(EngineCommand.NoteOn(36 + n * 7));
        float[] s = Render(e, Rate / 2);
        Assert.All(s, v => Assert.InRange(v, -1f, 1f));
        Assert.Contains(s, v => MathF.Abs(v) > 0.05f);
    }

    [Theory]
    [InlineData(OscModel.Analog)]
    [InlineData(OscModel.Wavetable)]
    [InlineData(OscModel.Fm)]
    [InlineData(OscModel.Granular)]
    public void EveryModel_RenderDoesNotAllocate(OscModel model)
    {
        var e = Engine(model, null, (ParamId.GrDensity, 200f));
        var buffer = new float[512];
        for (int n = 0; n < SynthEngine.VoiceCount; n++) e.Send(EngineCommand.NoteOn(48 + n));

        void Play(int iterations)
        {
            for (int i = 0; i < iterations; i++)
            {
                e.Send(EngineCommand.Set(ParamId.WtPosition, i % 100 / 100f));
                e.Send(EngineCommand.Set(ParamId.GrPosition, i % 100 / 100f));
                e.Send(EngineCommand.NoteOn(40 + i % 30));
                e.Render(buffer, 2);
                e.Send(EngineCommand.NoteOff(40 + i % 30));
            }
        }

        // Warm up with the same workload, so first-call JIT work isn't counted as engine allocation.
        Play(500);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Play(500);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
