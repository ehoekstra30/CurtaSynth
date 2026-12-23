using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Engine.Groove;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Groove;

namespace CurtaSynth.Engine.Tests;

/// <summary>GROOVE as it's played: pads, buttons and knobs in, what the engine gets and plays out.</summary>
public sealed class GrooveUiTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-groove-").FullName;
    private readonly FakePanel _panel = new();
    private readonly GrooveHost _host;
    private readonly UiRoot _ui;

    public GrooveUiTests()
    {
        FactoryContent.Install(_root, FactoryContentTests.Shipped());
        var content = ContentLibrary.Load(_root);
        _host = new GrooveHost(48000, content);
        _ui = new UiRoot(new FakeEngine(), _panel, content, groove: _host);
        _ui.Enter(Workflow.Groove);
        _ui.Update(0.01);
    }

    public void Dispose() => TempDirs.Delete(_root);

    private GrooveSession G => _ui.Groove;
    private GrooveStep Step(int i) => G.Lane.Steps[i];

    private void Down(int pad, bool shift = false) => _ui.HandleEvent(ControlEvent.PadEvent(pad, true, shift ? ControlModifiers.Shift : ControlModifiers.None));
    private void Up(int pad) => _ui.HandleEvent(ControlEvent.PadEvent(pad, false));
    private void Tap(int pad, bool shift = false) { Down(pad, shift); Up(pad); }
    private void Turn(int encoder, int delta) => _ui.HandleEvent(ControlEvent.Turn(encoder, delta));
    private void Press(PanelButton b, bool shift = false) => _ui.HandleEvent(ControlEvent.ButtonEvent(b, true, shift ? ControlModifiers.Shift : ControlModifiers.None));

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    /// <summary>Lets the groove run, with the UI following as it would.</summary>
    private void Run(double steps)
    {
        for (int left = (int)(steps * 60 / G.Groove.Tempo / 4 * 48000); left > 0; left -= 256)
        {
            int n = Math.Min(256, left);
            _host.MixIn.MixInto(new float[n], new float[n]);
            _ui.Update(n / 48000.0);
        }
    }

    [Fact]
    public void Pads_ToggleSteps_AndLightThem()
    {
        Tap(0);
        Tap(5);
        Assert.True(Step(0).On && Step(5).On && !Step(1).On);
        _ui.Update(0.01);
        Assert.True(_panel.PadsActive);
        Assert.True(_panel.Pads[5].Level > _panel.Pads[1].Level);
        Tap(5);
        Assert.False(Step(5).On);
    }

    [Fact]
    public void HoldingAStep_AndTurningAKnob_LocksIt_AndClickingUnlocks()
    {
        _ui.GoTo(GrooveKeys.Filter);
        float before = G.Track.Values[(int)GrooveParam.Cutoff];
        Tap(4);
        Down(4);
        Turn(1, -10);
        float locked = Step(4).Locks[GrooveParam.Cutoff];
        Assert.True(locked < before);
        Assert.Equal(before, G.Track.Values[(int)GrooveParam.Cutoff]);
        Assert.True(G.IsLocked(GrooveParam.Cutoff));
        Up(4);
        Assert.True(Step(4).On);                       // it was edited, so letting go doesn't toggle it
        Assert.False(G.IsLocked(GrooveParam.Cutoff));

        Turn(1, -1);                                   // nothing held: the track's own value moves
        Assert.NotEqual(before, G.Track.Values[(int)GrooveParam.Cutoff]);
        Assert.Equal(locked, Step(4).Locks[GrooveParam.Cutoff]);

        Down(4);
        Click(1);
        Up(4);
        Assert.Empty(Step(4).Locks);
        Assert.True(Step(4).On);
    }

    [Fact]
    public void SeveralHeldSteps_AreLockedTogether()
    {
        _ui.GoTo(GrooveKeys.Trig);
        Down(0); Down(3); Down(8);
        Turn(0, 5);
        Up(0); Up(3); Up(8);
        Assert.All([0, 3, 8], i => Assert.True(Step(i).On && Step(i).Locks.ContainsKey(GrooveParam.Note)));
    }

    /// <summary>The hardware without pads, and a mouse (one hand): LOCK holds the step.</summary>
    [Fact]
    public void KnobsAlone_CanWriteAndLockSteps()
    {
        Turn(1, 6);                                    // STEP 7
        Click(1);                                      // trig on
        Assert.True(Step(6).On);
        Click(7);                                      // LOCK
        Turn(2, -10);                                  // LEVEL
        Assert.True(Step(6).Locks.ContainsKey(GrooveParam.Level));
        _ui.GoTo(GrooveKeys.Amp);                      // the hold outlasts the page
        Turn(3, 10);
        Assert.True(Step(6).Locks.ContainsKey(GrooveParam.Drive));
        _ui.GoTo(GrooveKeys.Groove);
        Click(7);
        Assert.Equal(-1, G.HeldStep);
        Tap(2, shift: true);                           // Shift + pad does the same
        Assert.Equal(2, G.HeldStep);
        Assert.False(Step(2).On);
    }

    [Fact]
    public void TrackAndPatternButtons_PickWithTheNextPad()
    {
        Press(PanelButton.Track);
        _ui.Update(0.01);
        Assert.True(_panel.Buttons[PanelButton.Track].Lit);
        Tap(3);
        Assert.Equal(3, G.TrackIndex);
        Assert.False(Step(3).On);
        Press(PanelButton.Track);
        Tap(8 + 2);
        Assert.True(G.Groove.Tracks[2].Mute);
        Press(PanelButton.Pattern);
        Tap(6);
        Assert.Equal(6, G.PatternIndex);
        Press(PanelButton.Pattern);
        Tap(6, shift: true);
        Press(PanelButton.Pattern);
        Tap(1, shift: true);
        Assert.Equal([6, 1], G.Groove.Chain);
        Assert.True(G.Groove.ChainOn);
    }

    [Fact]
    public void PickingAPattern_WhilePlaying_WaitsForTheEnd()
    {
        Press(PanelButton.Play);
        Run(4);
        Press(PanelButton.Pattern);
        Tap(2);
        Assert.Equal(0, G.PatternIndex);
        Assert.Equal(2, G.ChosenPattern);
        Run(13);
        Assert.Equal(2, G.PatternIndex);
        Press(PanelButton.Play);
        Run(1);
        Assert.False(G.IsPlaying);
        Assert.Equal(2, G.PatternIndex);
    }

    [Fact]
    public void LiveRecording_WritesPads_Keys_AndKnobTurns()
    {
        Press(PanelButton.Record, shift: true);
        Press(PanelButton.Play);
        Run(4.1);
        Tap(1);                                        // plays (and selects) track 2
        Run(0.5);
        Assert.Equal(1, G.TrackIndex);
        Assert.True(G.Pattern.Lanes[1].Steps[4].On);
        Run(3.5);                                      // 8.1
        _ui.HandleEvent(ControlEvent.NoteEvent(60, true));
        Run(2);
        _ui.HandleEvent(ControlEvent.NoteEvent(60, false));
        GrooveStep s = G.Pattern.Lanes[1].Steps[8];
        Assert.True(s.On);
        Assert.Equal(2f, s.Locks[GrooveParam.Gate], 1);
        _ui.GoTo(GrooveKeys.Filter);
        int at = G.Monitor!.Step(1);
        Turn(1, -5);
        Assert.True(G.Pattern.Lanes[1].Steps[at].Locks.ContainsKey(GrooveParam.Cutoff));
    }

    [Fact]
    public void MidiNotes_PlayTheTrack_AndAreRecorded()
    {
        Press(PanelButton.Record, shift: true);
        Press(PanelButton.Play);
        Run(2.05);
        G.MidiNote(EngineCommand.NoteOn(50, 0.5f));
        Run(1);
        G.MidiNote(EngineCommand.NoteOff(50));
        Run(0.5);
        Assert.Equal(50, Step(2).Locks[GrooveParam.Note]);
        Assert.Equal(0.5f, Step(2).Locks[GrooveParam.Velocity]);
    }

    [Fact]
    public void Keys_BringThePianoBack_AndOctaveButtonsMoveTheBar()
    {
        G.Pattern.Length = 64;
        G.LengthChanged();
        Press(PanelButton.OctaveUp);
        Tap(0);
        Assert.True(Step(16).On);
        Press(PanelButton.Keys);
        _ui.Update(0.01);
        Assert.False(_panel.PadsActive);
        Assert.Equal("OCT +", _panel.Buttons[PanelButton.OctaveUp].Label);
        Press(PanelButton.OctaveUp);
        Assert.Equal(1, G.Bar);
    }

    [Fact]
    public void OtherWorkflows_GetThePianoAndTheirButtonsBack()
    {
        _ui.Enter(Workflow.Synth);
        _ui.Update(0.01);
        Assert.False(_panel.PadsActive);
        Assert.Equal("", _panel.Buttons[PanelButton.Record].Label);
        Assert.Equal("OCT +", _panel.Buttons[PanelButton.OctaveUp].Label);
        Tap(0);
        Assert.False(Step(0).On);
    }

    [Fact]
    public void Play_StopsTheGroove_FromAnywhere_AndStartsItAgain()
    {
        Press(PanelButton.Play);
        Run(1);
        _ui.Enter(Workflow.Synth);
        Press(PanelButton.Play);
        Assert.False(G.IsPlaying);
        Press(PanelButton.Play);
        Assert.True(G.IsPlaying);
    }

    [Fact]
    public void PatternPage_Doubles_Copies_Clears_AndUndoes()
    {
        Tap(0); Tap(3);
        _ui.GoTo(GrooveKeys.Pattern);
        Click(1);
        Assert.Equal(32, G.Pattern.Length);
        Assert.True(Step(16).On && Step(19).On);
        Click(4);                                      // COPY PATTERN
        Turn(0, 1);                                    // P2
        Click(5);                                      // PASTE
        Assert.Equal(1, G.PatternIndex);
        Assert.True(Step(19).On);
        Step(19).Locks[GrooveParam.Tune] = 3;          // a copy, not the same steps
        Assert.Empty(G.Groove.Patterns[0].Lanes[0].Steps[19].Locks);
        Click(6);
        Assert.True(G.Pattern.IsEmpty);
        Click(7);
        Assert.False(G.Pattern.IsEmpty);
    }

    [Fact]
    public void ChainPage_BuildsAChain()
    {
        _ui.GoTo(GrooveKeys.Chain);
        Turn(1, 1);                                    // slot 1 = P1
        Turn(0, 1);
        Turn(1, 3);                                    // slot 2 = P3
        Assert.Equal([0, 2], G.Groove.Chain);
        Turn(3, 1);
        Assert.True(G.Groove.ChainOn);
        Assert.Equal(8, G.LoopBeats);
        Click(2);
        Assert.Equal([0], G.Groove.Chain);
    }

    [Fact]
    public void AGroove_SavesAndLoads_Whole()
    {
        G.LoadDemo();
        string json = G.Groove.ToJson();
        Assert.True(G.Save("MY BEAT"));
        Assert.False(G.IsModified);
        json = G.Groove.ToJson();
        G.New();
        Assert.NotEqual(json, G.Groove.ToJson());
        Assert.True(G.Load("MY BEAT"));
        Assert.Equal(json, G.Groove.ToJson());
        File.WriteAllText(Path.Combine(_root, "Grooves", "BAD.json"), "{ \"tempo\": ");
        Assert.False(G.Load("BAD"));
        Assert.Equal(json, G.Groove.ToJson());         // what was open stays
    }

    [Fact]
    public void FilePage_AsksBeforeDiscardingChanges()
    {
        Tap(0);
        _ui.GoTo(GrooveKeys.File);
        Click(0);
        Assert.True(Step(0).On);
        Click(0);
        Assert.False(Step(0).On);
    }

    [Fact]
    public void Demo_AndEveryKit_PlayAtAHealthyLevel()
    {
        for (int kit = -1; kit < GrooveKits.Names.Length; kit++)
        {
            G.LoadDemo();
            if (kit >= 0) G.ApplyKit(kit);
            for (int i = 0; i < 500 && G.IsLoading; i++) { Thread.Sleep(10); _ui.Update(0.01); }
            Assert.False(G.IsLoading);
            Assert.All(G.Groove.Tracks.Where(t => t is { Machine: GrooveMachine.Sample, Sample: not null }), t => Assert.NotNull(G.SampleOf(t)));
            float[] a = _host.Render(G.BuildSnapshot(), 0, 16, 48000);
            float peak = a.Max(MathF.Abs), rms = MathF.Sqrt(a.Average(v => v * v));
            string name = kit < 0 ? "DEMO" : GrooveKits.Names[kit];
            Console.WriteLine($"{name}: peak {peak:0.00}, rms {20 * MathF.Log10(rms):0.0} dB");
            Assert.True(peak is > 0.3f and < 0.97f && rms > 0.03f, $"{name}: peak {peak}, rms {rms}"); // tanh on export: 0.97 is 2.1 in
        }
    }

    [Fact]
    public void Export_WritesALoop()
    {
        G.LoadDemo();
        G.Groove.ChainOn = false;
        _ui.GoTo(GrooveKeys.File);
        Click(3);
        Assert.NotNull(G.ExportJob);
        for (int i = 0; i < 3000 && G.ExportJob is not null; i++) { Thread.Sleep(10); _ui.Update(0.01); }
        Assert.StartsWith("EXPORTED", G.Notice);
        Assert.True(File.Exists(G.ExportPath));
    }
}
