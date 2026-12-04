using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Params;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Engine.Tests;

public class ClockAndArpTests
{
    private const int Rate = 48000;

    private static float[] Render(SynthEngine e, double seconds)
    {
        int frames = (int)Math.Round(seconds * Rate);
        var stereo = new float[32 * 2];
        var mono = new float[frames];
        for (int done = 0; done < frames; done += 32) // small blocks: fine-grained timing for the tests
        {
            int n = Math.Min(32, frames - done);
            e.Render(stereo.AsSpan(0, n * 2), 2);
            for (int i = 0; i < n; i++) mono[done + i] = stereo[i * 2];
        }
        return mono;
    }

    private static SynthEngine Engine(params (ParamId Id, float Value)[] settings)
    {
        var e = new SynthEngine(Rate);
        e.Send(EngineCommand.Set(ParamId.AmpAttack, 0.001f));
        e.Send(EngineCommand.Set(ParamId.AmpSustain, 1f));
        e.Send(EngineCommand.Set(ParamId.AmpRelease, 0.005f));
        foreach (var (id, v) in settings) e.Send(EngineCommand.Set(id, v));
        return e;
    }

    private static double Rms(ReadOnlySpan<float> s)
    {
        double sum = 0;
        foreach (float v in s) sum += v * v;
        return Math.Sqrt(sum / Math.Max(1, s.Length));
    }

    private const int Quarter = 6, Eighth = 9, DottedEighth = 8, Sixteenth = 12;

    [Fact]
    public void SyncedLfo_LocksToTheBeat()
    {
        foreach (var (bpm, expected) in new[] { (120f, 0.5f), (60f, 0.25f) })
        {
            var e = Engine((ParamId.Tempo, bpm), (ParamId.Lfo1Sync, 1), (ParamId.Lfo1Division, Quarter));
            Render(e, 0.25); // 1/2 beat at 120, 1/4 beat at 60
            Assert.InRange(e.Lfos.Read(0).Phase, expected - 0.01f, expected + 0.01f);
        }
    }

    [Fact]
    public void SyncedDelay_EchoesOnTheNoteValue()
    {
        var e = Engine((ParamId.Tempo, 120), (ParamId.DelayMix, 1), (ParamId.DelayFeedback, 0), (ParamId.DelayMode, (int)DelayMode.Stereo),
            (ParamId.DelaySync, 1), (ParamId.DelayDivision, DottedEighth)); // 0.375 s at 120 BPM
        e.Send(EngineCommand.NoteOn(60));
        float[] start = Render(e, 0.02);
        e.Send(EngineCommand.NoteOff(60));
        float[] s = [.. start, .. Render(e, 0.6)];
        Assert.True(Rms(s.AsSpan(4800, 9600)) < 0.01);          // 0.1–0.3 s: quiet
        Assert.True(Rms(s.AsSpan(18000, 960)) > 0.05);           // 0.375 s: the echo
    }

    [Fact]
    public void Arp_StepsThroughTheChordInTime()
    {
        var e = Engine((ParamId.Tempo, 120), (ParamId.ArpMode, (int)ArpMode.Up), (ParamId.ArpDivision, Sixteenth));
        foreach (int n in new[] { 67, 60, 64 }) e.Send(EngineCommand.NoteOn(n));
        var heard = new List<int?>();
        for (int step = 0; step < 4; step++)
        {
            Render(e, step == 0 ? 0.06 : 0.125); // the middle of each 0.125 s step
            heard.Add(e.Arp.Current);
        }
        Assert.Equal([60, 64, 67, 60], heard);
    }

    [Fact]
    public void Arp_PatternsAndOctaves()
    {
        static int[] Pattern(ArpMode mode, int octaves)
        {
            var e = Engine((ParamId.ArpMode, (int)mode), (ParamId.ArpOctaves, octaves));
            foreach (int n in new[] { 64, 60, 67 }) e.Send(EngineCommand.NoteOn(n));
            Render(e, 0.01);
            var p = new int[ArpMonitor.MaxSteps];
            int count = e.Arp.Read(p, out _, out _);
            return p[..count];
        }
        Assert.Equal([67, 64, 60], Pattern(ArpMode.Down, 1));
        Assert.Equal([64, 60, 67], Pattern(ArpMode.Played, 1));
        Assert.Equal([60, 64, 67, 72, 76, 79, 76, 72, 67, 64], Pattern(ArpMode.UpDown, 2));
    }

    [Fact]
    public void Arp_LatchKeepsPlaying_AndANewChordReplacesIt()
    {
        var e = Engine((ParamId.ArpMode, (int)ArpMode.Up), (ParamId.ArpLatch, 1));
        e.Send(EngineCommand.NoteOn(60));
        e.Send(EngineCommand.NoteOn(64));
        Render(e, 0.05);
        e.Send(EngineCommand.NoteOff(60));
        e.Send(EngineCommand.NoteOff(64));
        Render(e, 0.5);
        Assert.NotNull(e.Arp.Current); // still going

        e.Send(EngineCommand.NoteOn(72)); // all keys were up: a new chord
        Render(e, 0.3);
        Assert.Equal(72, e.Arp.Current);
    }

    [Fact]
    public void Arp_GateShortensNotes_AndOffStops()
    {
        var e = Engine((ParamId.Tempo, 120), (ParamId.ArpMode, (int)ArpMode.Up), (ParamId.ArpDivision, Eighth), (ParamId.ArpGate, 0.25f));
        e.Send(EngineCommand.NoteOn(60));
        Render(e, 0.05);
        Assert.Equal(1, e.ActiveVoices);
        Render(e, 0.15);                           // 0.2 s into a 0.25 s step, gate ended at 0.0625 s
        Assert.Equal(0, e.ActiveVoices);

        e.Send(EngineCommand.Set(ParamId.ArpMode, (int)ArpMode.Off));
        Render(e, 0.3);
        Assert.Null(e.Arp.Current);
        Assert.Equal(0, e.ActiveVoices);
    }

    [Fact]
    public void Swing_DelaysEveryOtherStep()
    {
        var e = Engine((ParamId.Tempo, 120), (ParamId.ArpMode, (int)ArpMode.Up), (ParamId.ArpDivision, Sixteenth), (ParamId.Swing, 0.5f));
        e.Send(EngineCommand.NoteOn(60));
        long Steps() { e.Arp.Read(new int[ArpMonitor.MaxSteps], out _, out long total); return total; }
        Render(e, 0.18);
        Assert.Equal(1, Steps());   // the first (long) step lasts 0.1875 s
        Render(e, 0.02);
        Assert.Equal(2, Steps());   // second started at 0.1875 s…
        Render(e, 0.04);
        Assert.Equal(2, Steps());   // …and is short: ends at 0.25 s
        Render(e, 0.02);
        Assert.Equal(3, Steps());
    }

    [Fact]
    public void ArpAndSync_DoNotAllocate()
    {
        var e = Engine((ParamId.ArpMode, (int)ArpMode.Random), (ParamId.ArpOctaves, 3), (ParamId.Lfo1Sync, 1), (ParamId.Lfo2Sync, 1),
            (ParamId.Lfo2Mode, (int)LfoMode.Retrig), (ParamId.DelaySync, 1), (ParamId.DelayMix, 0.5f), (ParamId.Swing, 0.3f));
        var buffer = new float[256];
        void Play(int n)
        {
            for (int i = 0; i < n; i++)
            {
                if (i % 40 == 0) e.Send(EngineCommand.NoteOn(48 + i % 24));
                if (i % 40 == 30) e.Send(EngineCommand.NoteOff(48 + (i - 30) % 24));
                e.Render(buffer, 2);
            }
        }
        Play(600);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Play(600);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

public sealed class ClockUiAndMacroTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-macro-").FullName;
    private readonly FakeEngine _engine = new();
    private readonly FakePanel _panel = new();
    private readonly UiRoot _ui;

    public ClockUiAndMacroTests() => _ui = new UiRoot(_engine, _panel, ContentLibrary.Load(_root));

    public void Dispose() => TempDirs.Delete(_root);

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    private void Turn(int encoder, int delta) => _ui.HandleEvent(ControlEvent.Turn(encoder, delta));

    private ParamControl Control(ParamId id) => _ui.Session.Registry.Controls.Single(c => c.Param == id);

    [Fact]
    public void LfoRateClick_TogglesSync_AndTheKnobFollows()
    {
        _ui.GoTo(PageKeys.Lfos);
        Assert.Equal("RATE", _panel.Labels[2]);
        Click(2);
        Assert.Equal(1f, _engine.Last(ParamId.Lfo1Sync));
        Turn(2, 1);                                               // now picks a note length
        Assert.Equal(EngineDefaults.LfoDivision + 1, (int)_engine.Last(ParamId.Lfo1Division)!.Value);
        Click(2);
        Assert.Equal(0f, _engine.Last(ParamId.Lfo1Sync));
    }

    [Fact]
    public void DelayTimeClick_TogglesSync()
    {
        _ui.GoTo(PageKeys.Delay);
        Click(0);
        Assert.Equal(1f, _engine.Last(ParamId.DelaySync));
        Turn(0, -1);
        Assert.Equal(EngineDefaults.DelayDivision - 1, (int)_engine.Last(ParamId.DelayDivision)!.Value);
    }

    [Fact]
    public void ArpModeClick_TogglesLatch_TempoIsOnTheSecondBank()
    {
        _ui.GoTo(PageKeys.Arp);
        Turn(0, 1);
        Assert.Equal((int)ArpMode.Up, (int)_engine.Last(ParamId.ArpMode)!.Value);
        Click(0);
        Assert.Equal(1f, _engine.Last(ParamId.ArpLatch));
        float tempo = _engine.Last(ParamId.Tempo)!.Value;
        Turn(4, 1);                                 // knob 5: TEMPO
        Assert.True(_engine.Last(ParamId.Tempo) > tempo);
        Assert.Equal(PageKeys.Arp, _ui.CurrentPage.Title);
    }

    [Fact]
    public void Macro_PushesItsTargets_WithoutChangingTheirStoredValues()
    {
        ParamControl cutoff = Control(ParamId.FilterCutoff);
        cutoff.SetValue(1000f);
        float stored = cutoff.Value;

        _ui.GoTo(PageKeys.Macro);                                  // AMP / MACRO: macros on knobs 5–8
        Click(4);                                                  // MACRO 1 edit
        Assert.Equal(PageKeys.MacroEdit(0), _ui.CurrentPage.Title);
        int target = _ui.Macros.TargetIndex(nameof(ParamId.FilterCutoff));
        Turn(1, target);                                           // slot 1 → FILTER CUTOFF (depth +50%)
        Click(Panel.PageEncoder);

        Turn(4, 50);                                               // macro 1 to 100%
        float pushed = _engine.Last(ParamId.FilterCutoff)!.Value;
        Assert.True(pushed > stored * 4, $"{stored} → {pushed}");  // half the knob's (log) travel further
        Assert.Equal(stored, cutoff.Value);                        // the patch value itself is untouched

        Turn(4, -50);                                              // macro back to 0
        Assert.Equal(stored, _engine.Last(ParamId.FilterCutoff)!.Value, 1f);
    }

    [Fact]
    public void Macro_Learn_TakesTheNextKnobTurned()
    {
        _ui.GoTo(PageKeys.MacroEdit(1));
        Click(3);                                                  // LEARN (slot 1)
        _ui.GoTo(PageKeys.Filter);
        float resoBefore = Control(ParamId.FilterResonance).Value;
        Turn(2, 5);                                                // turn RESO
        Assert.Equal(PageKeys.MacroEdit(1), _ui.CurrentPage.Title);   // came back
        Assert.Same(Control(ParamId.FilterResonance), _ui.Macros.TargetOf(1, 0));
        Assert.Equal(resoBefore, Control(ParamId.FilterResonance).Value); // the turn was captured, not applied
        Assert.Null(_ui.Macros.Learning);
    }

    [Fact]
    public void Macro_Assignments_SurviveSaveAndLoad_ByName()
    {
        _ui.GoTo(PageKeys.MacroEdit(2));
        Turn(1, _ui.Macros.TargetIndex(nameof(ParamId.ReverbMix)));
        Turn(2, -20);                                              // depth 50% − 40% = 10%
        PatchEntry saved = _ui.Session.SaveAs("MACROS");
        Assert.Contains("\"Macro3Target1\": \"ReverbMix\"", File.ReadAllText(saved.Path!));

        _ui.Session.Load(_ui.Session.Library.Entries[0]);           // INIT
        Assert.Null(_ui.Macros.TargetOf(2, 0));
        _ui.Session.Load(saved);
        Assert.Same(Control(ParamId.ReverbMix), _ui.Macros.TargetOf(2, 0));
        Assert.Equal(0.1f, _ui.Macros.Depths[2, 0].Value, 3);
    }
}
