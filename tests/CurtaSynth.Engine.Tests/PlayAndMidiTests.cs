using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Midi;
using CurtaSynth.Ui;

namespace CurtaSynth.Engine.Tests;

public class PlayTests
{
    private const int Rate = 48000;

    private static float[] Render(SynthEngine engine, double seconds)
    {
        int frames = (int)(seconds * Rate);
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

    private static SynthEngine Engine(params (ParamId Id, float Value)[] settings)
    {
        var e = new SynthEngine(Rate);
        e.Send(EngineCommand.Set(ParamId.Osc1Waveform, (int)Waveform.Sine));
        e.Send(EngineCommand.Set(ParamId.Osc1Level, 0.3f));
        e.Send(EngineCommand.Set(ParamId.AmpSustain, 1f));
        e.Send(EngineCommand.Set(ParamId.AmpAttack, 0.001f));
        foreach (var (id, v) in settings) e.Send(EngineCommand.Set(id, v));
        return e;
    }

    /// <summary>Frequency from rising zero crossings.</summary>
    private static double Hz(float[] s)
    {
        int first = -1, last = -1, count = 0;
        for (int i = 1; i < s.Length; i++)
            if (s[i - 1] < 0 && s[i] >= 0) { if (first < 0) first = i; last = i; count++; }
        return count < 2 ? 0 : (count - 1) * (double)Rate / (last - first);
    }

    private static double Rms(float[] s) => Math.Sqrt(s.Average(v => (double)v * v));

    [Fact]
    public void Glide_SlidesFromThePreviousNote()
    {
        foreach (var (glide, expectSlide) in new[] { (0f, false), (0.3f, true) })
        {
            var e = Engine((ParamId.Glide, glide));
            e.Send(EngineCommand.NoteOn(57)); // 220 Hz
            Render(e, 0.2);
            e.Send(EngineCommand.NoteOff(57));
            e.Send(EngineCommand.NoteOn(69)); // 440 Hz
            double early = Hz(Render(e, 0.04)), late = Hz(Render(e, 0.6)[^4800..]);
            Assert.InRange(late, 435, 445);
            if (expectSlide) Assert.True(early < 380, $"glide {glide}: started at {early} Hz");
            else Assert.InRange(early, 420, 460);
        }
    }

    [Fact]
    public void MonoLegato_ChangesPitchWithoutRetriggering_AndFallsBack()
    {
        var e = Engine((ParamId.Polyphony, 1), (ParamId.Legato, 1), (ParamId.AmpAttack, 0.2f));
        e.Send(EngineCommand.NoteOn(57));
        Render(e, 0.8); // past the 0.2 s attack and the default 0.3 s decay
        Assert.Equal(EnvelopeStage.Sustain, e.AmpEnvelope.Read().Stage);

        e.Send(EngineCommand.NoteOn(69));                 // overlapping
        Assert.InRange(Hz(Render(e, 0.2)), 435, 445);
        Assert.Equal(EnvelopeStage.Sustain, e.AmpEnvelope.Read().Stage); // no new attack

        e.Send(EngineCommand.NoteOff(69));                // back to the note still held
        Assert.InRange(Hz(Render(e, 0.2)), 217, 223);
        Assert.Equal(EnvelopeStage.Sustain, e.AmpEnvelope.Read().Stage);

        e.Send(EngineCommand.NoteOff(57));
        Render(e, 0.01);
        Assert.Equal(EnvelopeStage.Release, e.AmpEnvelope.Read().Stage);
    }

    [Fact]
    public void MonoWithoutLegato_Retriggers()
    {
        var e = Engine((ParamId.Polyphony, 1), (ParamId.AmpAttack, 0.2f));
        e.Send(EngineCommand.NoteOn(57));
        Render(e, 0.5);
        e.Send(EngineCommand.NoteOn(69));
        Render(e, 0.01);
        Assert.Equal(EnvelopeStage.Attack, e.AmpEnvelope.Read().Stage);
        Assert.Equal(1, e.ActiveVoices);
    }

    [Fact]
    public void Velocity_ScalesLevelBySensitivity()
    {
        double Level(float sens, float velocity)
        {
            var e = Engine((ParamId.VelocitySens, sens));
            e.Send(EngineCommand.NoteOn(60, velocity));
            return Rms(Render(e, 0.3)[4800..]);
        }
        Assert.InRange(Level(1, 0.25f) / Level(1, 1f), 0.22, 0.28);
        Assert.InRange(Level(0, 0.25f) / Level(0, 1f), 0.98, 1.02);
    }

    [Fact]
    public void PitchBend_FromTheRealtimeQueue()
    {
        var e = Engine((ParamId.BendRange, 12));
        e.Send(EngineCommand.NoteOn(57));
        e.SendRealtime(EngineCommand.Controller(EngineCommandType.PitchBend, 1f));
        Render(e, 0.1);
        Assert.InRange(Hz(Render(e, 0.3)), 435, 445); // up an octave
    }

    [Fact]
    public void ModWheel_IsAMatrixSource()
    {
        var e = Engine((ParamId.Mod1Source, (int)ModSource.ModWheel), (ParamId.Mod1Dest, (int)ModDest.Pitch), (ParamId.Mod1Amount, 0.5f));
        e.Send(EngineCommand.NoteOn(57));
        Assert.InRange(Hz(Render(e, 0.2)), 217, 223);
        e.SendRealtime(EngineCommand.Controller(EngineCommandType.ModWheel, 1f));
        Render(e, 0.05);
        Assert.InRange(Hz(Render(e, 0.3)), 435, 445); // +12 semitones at full wheel
    }

    [Fact]
    public void Sustain_HoldsReleasedNotes()
    {
        var e = Engine((ParamId.AmpRelease, 0.05f));
        e.SendRealtime(EngineCommand.Controller(EngineCommandType.Sustain, 1f));
        e.Send(EngineCommand.NoteOn(60));
        Render(e, 0.1);
        e.Send(EngineCommand.NoteOff(60));
        Render(e, 0.5);
        Assert.Equal(1, e.ActiveVoices);
        e.SendRealtime(EngineCommand.Controller(EngineCommandType.Sustain, 0f));
        Render(e, 0.3);
        Assert.Equal(0, e.ActiveVoices);
    }

    [Fact]
    public void PlayingFeatures_DoNotAllocate()
    {
        var e = Engine((ParamId.Polyphony, 1), (ParamId.Legato, 1), (ParamId.Glide, 0.1f), (ParamId.Unison, 4));
        var buffer = new float[512];
        void Play(int n)
        {
            for (int i = 0; i < n; i++)
            {
                e.Send(EngineCommand.NoteOn(50 + i % 12, 0.7f));
                e.SendRealtime(EngineCommand.Controller(EngineCommandType.PitchBend, (i % 20 - 10) / 10f));
                e.SendRealtime(EngineCommand.Controller(EngineCommandType.Sustain, i % 7 == 0 ? 1 : 0));
                e.Render(buffer, 2);
                e.Send(EngineCommand.NoteOff(50 + (i + 5) % 12));
            }
        }
        Play(300);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Play(300);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

public class MidiTests
{
    private static List<MidiMessage> Parse(params byte[] bytes)
    {
        var list = new List<MidiMessage>();
        new MidiParser().Feed(bytes, list.Add);
        return list;
    }

    [Fact]
    public void Parser_HandlesRunningStatus_RealtimeBytes_AndSysEx()
    {
        var m = Parse(
            0x90, 60, 100,            // note on
            64, 90,                   // running status: another note on
            0xF8,                     // clock in between messages
            0xF0, 1, 2, 3, 0xF7,      // sysex: skipped
            0xB1, 1, 0xF8, 127,       // CC with a clock byte in the middle
            0xC0, 5,                  // program change: one data byte
            0xE0, 0, 64);             // pitch bend centre
        Assert.Equal(5, m.Count);
        Assert.Equal(new MidiMessage(0x90, 64, 90), m[1]);
        Assert.Equal(new MidiMessage(0xB1, 1, 127), m[2]);
        Assert.Equal(2, m[2].Channel);
        Assert.Equal(new MidiMessage(0xC0, 5, 0), m[3]);
        Assert.Equal(0f, m[4].BendValue);
    }

    [Fact]
    public void Router_PlaysNotes_FiltersChannel_TracksControllers()
    {
        var engine = new FakeEngine();
        var router = new MidiRouter(engine) { Channel = 2 };
        router.Handle(new MidiMessage(0x90, 60, 100));          // channel 1: ignored
        Assert.Empty(engine.SentRealtime);

        router.Handle(new MidiMessage(0x91, 60, 127));          // channel 2
        Assert.True(router.IsHeld(60));
        Assert.Equal(60, router.LastNote);
        router.Handle(new MidiMessage(0x91, 60, 0));            // velocity 0 = off
        Assert.False(router.IsHeld(60));
        router.Handle(new MidiMessage(0xB1, 64, 127));          // sustain
        router.Handle(new MidiMessage(0xB1, 1, 64));            // wheel
        router.Handle(new MidiMessage(0xE1, 127, 127));         // bend fully up

        Assert.Equal(
            [EngineCommandType.NoteOn, EngineCommandType.NoteOff, EngineCommandType.Sustain, EngineCommandType.ModWheel, EngineCommandType.PitchBend],
            engine.SentRealtime.Select(c => c.Type));
        Assert.Equal(1f, engine.SentRealtime[0].Value);
        Assert.True(router.Sustain);
        Assert.InRange(router.ModWheel, 0.50f, 0.51f);
        Assert.InRange(router.PitchBend, 0.99f, 1f);
        Assert.Empty(engine.Sent); // MIDI never goes through the UI queue
    }

    [Fact]
    public void RawInput_FindsDevices_AndReadsThem()
    {
        string dir = Directory.CreateTempSubdirectory("curtasynth-midi-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "midiC9D0"), [0x90, 60, 100, 0x80, 60, 0]);
            File.WriteAllBytes(Path.Combine(dir, "pcmC0D0p"), [0x90, 1, 1]); // not a MIDI node: ignored
            var received = new List<MidiMessage>();
            var devices = new List<IReadOnlyList<string>>();
            using var input = new RawMidiInput(m => { lock (received) received.Add(m); }, dir, rescan: TimeSpan.FromMilliseconds(50));
            input.DevicesChanged += d => { lock (devices) devices.Add(d); };

            SpinWait.SpinUntil(() => { lock (received) return received.Count >= 2; }, TimeSpan.FromSeconds(5));
            Thread.Sleep(300); // a few more rescans: a finished file must not be read again
            lock (received)
            {
                Assert.Equal([new MidiMessage(0x90, 60, 100), new MidiMessage(0x80, 60, 0)], received);
            }
        }
        finally
        {
            TempDirs.Delete(dir);
        }
    }
}

public sealed class SystemPageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-system-").FullName;

    public void Dispose() => TempDirs.Delete(_root);

    [Fact]
    public void MidiChannel_AppliesAndPersists()
    {
        var engine = new FakeEngine();
        var router = new MidiRouter(engine);
        var content = ContentLibrary.Load(_root);
        var ui = new UiRoot(engine, new FakePanel(), content, midi: router);
        Assert.True(ui.GoTo(PageKeys.System));
        ui.HandleEvent(ControlEvent.Turn(0, 3));
        Assert.Equal(3, router.Channel);

        var router2 = new MidiRouter(engine);
        _ = new UiRoot(engine, new FakePanel(), content, midi: router2);
        Assert.Equal(3, router2.Channel); // restored from settings.json
    }

    [Fact]
    public void Voice_SecondBankPlays_FxSecondBankIsTheOutput()
    {
        var engine = new FakeEngine();
        var ui = new UiRoot(engine, new FakePanel(), ContentLibrary.BuiltIn);
        ui.GoTo(PageKeys.Voice);
        ui.HandleEvent(ControlEvent.Turn(4, 5));                 // knob 5: GLIDE
        Assert.True(engine.Last(ParamId.Glide) > 0);
        ui.GoTo(PageKeys.Fx);
        ui.HandleEvent(ControlEvent.Turn(5, 10));                // knob 6: PAN
        Assert.True(engine.Last(ParamId.Pan) > 0);
        Assert.Equal(PageKeys.Fx, ui.CurrentPage.Title);
    }
}
