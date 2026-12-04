using CurtaSynth.Core;

namespace CurtaSynth.Engine.Tests;

public class SynthEngineTests
{
    private const int Rate = 48000;

    private static float[] RenderMono(SynthEngine engine, int frames, int block = 256)
    {
        var stereo = new float[block * 2];
        var mono = new float[frames];
        for (int done = 0; done < frames; done += block)
        {
            int n = Math.Min(block, frames - done);
            engine.Render(stereo.AsSpan(0, n * 2), 2);
            for (int i = 0; i < n; i++) mono[done + i] = stereo[i * 2];
        }
        return mono;
    }

    private static SynthEngine Engine(Waveform wave = Waveform.Saw, float release = 0.05f)
    {
        var engine = new SynthEngine(Rate);
        engine.Send(EngineCommand.Set(ParamId.Osc1Waveform, (int)wave));
        engine.Send(EngineCommand.Set(ParamId.Osc1Level, 1f));
        engine.Send(EngineCommand.Set(ParamId.AmpRelease, release));
        return engine;
    }

    private static float Peak(float[] s) => s.Max(MathF.Abs);

    [Fact]
    public void IsSilent_WithNoNotes()
    {
        float[] s = RenderMono(Engine(), Rate / 4);
        Assert.All(s, v => Assert.Equal(0f, v));
    }

    [Theory]
    [InlineData(Waveform.Sine, 69, 440.0)]  // A key = A4 = 440 Hz
    [InlineData(Waveform.Saw, 45, 110.0)]
    [InlineData(Waveform.Square, 81, 880.0)]
    public void Note_PlaysEqualTemperedFrequency(Waveform wave, int note, double expectedHz)
    {
        var engine = Engine(wave);
        engine.Send(EngineCommand.NoteOn(note));
        RenderMono(engine, Rate / 10); // past the attack
        float[] s = RenderMono(engine, Rate);

        float mean = s.Average();
        int crossings = 0;
        for (int i = 1; i < s.Length; i++)
            if (s[i - 1] < mean && s[i] >= mean) crossings++;
        Assert.InRange(crossings, expectedHz - 2, expectedHz + 2);
    }

    [Fact]
    public void NoteOff_ReleasesToSilence()
    {
        var engine = Engine(release: 0.05f);
        engine.Send(EngineCommand.NoteOn(69));
        Assert.True(Peak(RenderMono(engine, Rate / 10)) > 0.3f);

        engine.Send(EngineCommand.NoteOff(69));
        RenderMono(engine, Rate / 5); // 4x the release time
        Assert.Equal(0, engine.ActiveVoices);
        Assert.All(RenderMono(engine, 1024), v => Assert.Equal(0f, v));
    }

    [Fact]
    public void Chord_StaysInRange_AndStealsBeyondVoiceCount()
    {
        var engine = Engine(Waveform.Square);
        for (int n = 0; n < SynthEngine.VoiceCount + 4; n++) engine.Send(EngineCommand.NoteOn(60 + n));
        float[] s = RenderMono(engine, Rate / 4);

        Assert.Equal(EngineDefaults.Polyphony, engine.ActiveVoices); // POLY limits how many notes sound
        Assert.All(s, v => Assert.InRange(v, -1f, 1f));
    }

    [Fact]
    public void AllNotesOff_SilencesEverything()
    {
        var engine = Engine();
        for (int n = 60; n < 64; n++) engine.Send(EngineCommand.NoteOn(n));
        RenderMono(engine, 4800);
        engine.Send(EngineCommand.AllNotesOff());
        RenderMono(engine, Rate / 2);
        Assert.Equal(0, engine.ActiveVoices);
    }

    [Fact]
    public void Render_DoesNotAllocate()
    {
        var engine = Engine();
        var buffer = new float[512];
        engine.Send(EngineCommand.NoteOn(60));
        engine.Render(buffer, 2); // warm up

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            engine.Send(EngineCommand.NoteOn(48 + i % 24));
            engine.Send(EngineCommand.Set(ParamId.Osc1Pitch, i % 50));
            engine.Click((PanelSound)(i % 3)); // panel sounds start on the audio thread too
            engine.Render(buffer, 2);
            engine.Send(EngineCommand.NoteOff(48 + i % 24));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }
}

public class EnvelopeTelemetryTests
{
    [Fact]
    public void Monitor_FollowsNewestVoice()
    {
        var engine = new SynthEngine(48000);
        var buf = new float[128]; // 64 frames: well inside the default 5 ms attack
        engine.Render(buf, 2);
        Assert.Equal(EnvelopeStage.Idle, engine.AmpEnvelope.Read().Stage);

        engine.Send(EngineCommand.NoteOn(60));
        engine.Render(buf, 2);
        Assert.Equal(EnvelopeStage.Attack, engine.AmpEnvelope.Read().Stage);

        engine.Send(EngineCommand.NoteOff(60));
        engine.Render(buf, 2);
        Assert.Equal(EnvelopeStage.Release, engine.AmpEnvelope.Read().Stage);
    }
}
