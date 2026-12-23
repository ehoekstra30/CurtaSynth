using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Engine.Create;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Create;
using CurtaSynth.Ui.Pages;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Engine.Tests;

public sealed class CreateUiTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-create-").FullName;
    private readonly FakeEngine _engine = new();
    private readonly ProjectHost _host;
    private readonly UiRoot _ui;

    public CreateUiTests()
    {
        foreach (string rel in new[] { "Field/cicadas.wav", "Field/frogs.wav", "Keys/TONE C3.wav", "Keys/TONE C4.wav", "Keys/TONE C5.wav",
                     "Keys/Bells/BELL C5.wav", "Keys/Bells/BELL C6.wav" })
        {
            string path = Path.Combine(_root, "Samples", rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WavFile.WriteFloat(path, SampleLibraryTests.Sine(440, 0.5), 1, 48000);
        }
        ContentLibrary content = ContentLibrary.Load(_root);
        _host = new ProjectHost(48000, content);
        _ui = new UiRoot(_engine, new FakePanel(), content, startInMenu: true, project: _host);
        Click(2); // MENU → CREATE
    }

    public void Dispose() => TempDirs.Delete(_root);

    private ProjectSession P => _ui.Project;

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    private void Turn(int encoder, int delta) => _ui.HandleEvent(ControlEvent.Turn(encoder, delta));

    private string[] SourceList() => [.. ((LayerPage)_ui.CurrentPage).PickerLabels];

    /// <summary>On LAYER as a SAMPLE layer: open Field and land on cicadas (selects it).</summary>
    private void PickCicadas()
    {
        Click(0);                                         // LAYER
        Turn(0, 1);                                       // TYPE: SAMPLE → the Samples folder
        Assert.Equal(["FIELD/", "KEYS/"], SourceList());
        Click(1);                                         // open FIELD
        Turn(1, 1);                                       // frogs
        Turn(1, -1);                                      // cicadas
        Assert.Equal("Field/cicadas.wav", P.Layer.Sample);
    }

    private void Settle()
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (P.Layers().Any(P.IsLoading) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(10);
            _ui.Update(0.01);
        }
        _ui.Update(0.01);
    }

    private float[] Listen(double seconds)
    {
        int n = (int)(seconds * 48000);
        var l = new float[n];
        var r = new float[n];
        _host.MixIn.MixInto(l, r);
        return l;
    }

    [Fact]
    public void Track_IsTheFirstPage_AndLayerClickOpensTheLayer()
    {
        Assert.Equal(CreateKeys.Track, _ui.CurrentPage.Title);
        Turn(0, 2);                                       // LAYER 3
        Assert.Equal(2, P.Selected);
        Click(0);
        Assert.Equal(CreateKeys.Layer, _ui.CurrentPage.Title);
    }

    [Fact]
    public void SampleLayer_PicksAFile_AndPlaysWhenPLAYIsPressed()
    {
        PickCicadas();
        Turn(1, 1);                                       // SOURCE: next file
        Assert.Equal("Field/frogs.wav", P.Layer.Sample);
        Settle();
        Assert.NotNull(P.SampleOf(P.Layer));

        Assert.All(Listen(0.1), v => Assert.Equal(0f, v));
        _ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Play, true));
        Assert.True(P.IsPlaying);
        Assert.Contains(Listen(0.5), v => MathF.Abs(v) > 0.05f);
        _ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Play, true));
        Assert.False(P.IsPlaying);
    }

    [Fact]
    public void SynthLayer_KeepsItsSynth_WhenOtherThingsChange()
    {
        Click(0);
        Turn(0, 2);                                       // TYPE: SYNTH → the list of banks
        Assert.Equal([.. FactoryPatches.Banks.Select(b => b + "/"), "USER/"], SourceList());
        Click(1);                                         // open STOCK
        Assert.Equal("..", SourceList()[0]);
        Turn(1, 2);                                       // a factory patch
        Assert.StartsWith("STOCK/", P.Layer.PatchName);
        EngineCommand[]? first = P.BuildSnapshot().Layer[0]!.Patch;
        P.Layer.Level = 0.3f;
        P.Changed();
        Assert.Same(first, P.BuildSnapshot().Layer[0]!.Patch); // no rebuild for a level change
        Turn(1, 1);                                       // SOURCE: another patch
        Assert.NotSame(first, P.BuildSnapshot().Layer[0]!.Patch);
    }

    [Fact]
    public void Keyboard_PlaysTheSelectedSynthLayer_NotTheLiveSynth()
    {
        Click(0);
        Turn(0, 2);                                       // L1: SYNTH
        Assert.False(P.IsPlaying);
        int liveBefore = _engine.Sent.Count(c => c.Type == EngineCommandType.NoteOn);
        _ui.HandleEvent(ControlEvent.NoteEvent(69, true));
        Assert.Contains(Listen(0.3), v => MathF.Abs(v) > 0.02f);    // heard through the layer, scene stopped
        Assert.Equal(liveBefore, _engine.Sent.Count(c => c.Type == EngineCommandType.NoteOn));

        Turn(0, -1);                                      // switch the layer to SAMPLE while the key is held…
        _ui.HandleEvent(ControlEvent.NoteEvent(69, false)); // …the release still reaches the synth that started it
        Listen(13);                                       // release, then the SPACE reverb tail (6 s) dies away
        Assert.True(Listen(0.2).Max(MathF.Abs) < 1e-3f);

        _ui.HandleEvent(ControlEvent.NoteEvent(60, true));   // a SAMPLE layer: still the layer, not the live synth
        _ui.HandleEvent(ControlEvent.NoteEvent(60, false));
        Assert.Equal(liveBefore, _engine.Sent.Count(c => c.Type == EngineCommandType.NoteOn));

        Turn(0, -1);                                      // OFF: the keys go back to the live synth
        _ui.HandleEvent(ControlEvent.NoteEvent(62, true));
        Assert.Equal(liveBefore + 1, _engine.Sent.Count(c => c.Type == EngineCommandType.NoteOn));
    }

    [Fact]
    public void Keyboard_PlaysTheSelectedSampleLayer_WhileStopped()
    {
        PickCicadas();
        Settle();
        Assert.False(P.IsPlaying);
        int liveBefore = _engine.Sent.Count(c => c.Type == EngineCommandType.NoteOn);
        _ui.HandleEvent(ControlEvent.NoteEvent(60, true));
        Assert.Contains(Listen(0.3), v => MathF.Abs(v) > 0.02f);
        Assert.Equal(liveBefore, _engine.Sent.Count(c => c.Type == EngineCommandType.NoteOn));
        _ui.HandleEvent(ControlEvent.NoteEvent(60, false));
    }

    [Fact]
    public void Seq_KeyboardEntersNotesStepByStep_AndChordsTurnStepsOn()
    {
        Click(0);
        Turn(0, 2);                                       // SYNTH (SEQ mode)
        Assert.True(_ui.GoTo(CreateKeys.Seq));
        foreach (int note in new[] { 57, 60, 64 }) _ui.HandleEvent(ControlEvent.NoteEvent(note, true));
        Assert.Equal([57, 60, 64], P.Layer.Steps.Take(3).Select(s => s.Note));
        Assert.All(P.Layer.Steps.Take(3), s => Assert.True(s.On));
        Assert.False(P.Layer.Steps[3].On);

        Turn(2, 2);                                       // CHORD: MIN on step 4
        Assert.True(P.Layer.Steps[3].On);
        Assert.Equal(ChordType.Minor, P.Layer.Steps[3].Chord);
        Click(0);                                         // click STEP: off again
        Assert.False(P.Layer.Steps[3].On);
        Turn(1, 200);                                     // NOTE past the top: RND
        Assert.True(P.Layer.Steps[3].RandomNote);
    }

    [Fact]
    public void Seq_GoesTo16Bars_DoublesItsPattern_AndHasPerStepGateAndVelocity()
    {
        Click(0);
        Turn(0, 2);                                       // SYNTH (SEQ mode)
        Assert.True(_ui.GoTo(CreateKeys.Seq));
        foreach (int note in new[] { 57, 60 }) _ui.HandleEvent(ControlEvent.NoteEvent(note, true));

        Turn(6, 40);                                      // GATE of step 3 (the next to enter): 50% → 100%, then a tie per detent
        Assert.Equal(1f, P.Layer.Steps[2].Gate, 3);
        Turn(6, 3);
        Assert.Equal(4f, P.Layer.Steps[2].Gate, 3);       // tied over 4 steps
        Assert.Equal(0.5f, P.Layer.Steps[1].Gate, 3);     // only the selected step
        Turn(7, -10);                                     // VEL of step 3
        Assert.Equal(0.3f, P.Layer.Steps[2].Velocity, 3);
        Assert.Equal(0.8f, P.Layer.Steps[0].Velocity, 3);
        Click(7);                                         // click VEL: every step
        Assert.All(P.Layer.Steps, st => Assert.Equal(0.3f, st.Velocity, 3));

        Click(4);                                         // LENGTH click: DOUBLE, 16 → 32, copying the pattern
        Assert.Equal(32, P.Layer.Length);
        Assert.Equal(57, P.Layer.Steps[16].Note);
        Assert.True(P.Layer.Steps[17].On);
        Assert.Equal(4f, P.Layer.Steps[18].Gate, 3);
        P.Layer.Steps[16].Note = 50;                      // a copy, not the same step
        Assert.Equal(57, P.Layer.Steps[0].Note);
        Click(4); Click(4); Click(4);                     // 64, 128, 256
        Assert.Equal(LayerSnapshot.MaxSteps, P.Layer.Length);
        Click(4);                                         // full: stays
        Assert.Equal(LayerSnapshot.MaxSteps, P.Layer.Length);
        Turn(0, 200);                                     // STEP reaches past the first four bars
        Assert.Equal(202, ((SeqPage)_ui.CurrentPage).Selected);

        ProjectSnapshot snap = P.BuildSnapshot();
        Assert.Equal(4f, snap.Layer[0]!.Steps[18].Gate, 3);
        Assert.Equal(57, snap.Layer[0]!.Steps[224].Note);           // 224 = 7 × 32: a copy of step 1

        // Saved files leave out blank steps; loading pads them back.
        P.Layer.Length = 16;
        for (int i = 16; i < LayerSnapshot.MaxSteps; i++) P.Layer.Steps[i] = new StepFile { Velocity = 0.8f, Gate = P.Layer.Gate };
        string json = P.Project.ToJson();
        Assert.Equal(LayerSnapshot.MaxSteps, P.Layer.Steps.Count); // still whole in memory
        ProjectFile back = ProjectFile.FromJson(json);
        Assert.Equal(LayerSnapshot.MaxSteps, back.Layers[0].Steps.Count);
        Assert.Equal(4f, back.Layers[0].Steps[2].Gate, 3);
        Assert.True(json.Length < 40_000, $"{json.Length} chars");
    }

    [Fact]
    public void OlderProjects_GiveEveryStepTheLayersGate()
    {
        ProjectFile old = ProjectFile.FromJson("""{ "format": 1, "layers": [ { "type": "Synth", "gate": 0.3, "steps": [ { "on": true, "note": 60 } ] } ] }""");
        Assert.All(old.Layers[0].Steps, st => Assert.Equal(0.3f, st.Gate, 3));
    }

    [Fact]
    public void PagesFollowTheLayerType()
    {
        Assert.False(_ui.GoTo(CreateKeys.Seq));           // layer is OFF
        Click(0);
        Turn(0, 1);                                       // SAMPLE (BED)
        Assert.False(_ui.GoTo(CreateKeys.Scatter));
        Turn(2, 1);                                       // MODE: SCATTER
        Assert.True(_ui.GoTo(CreateKeys.Scatter));
    }

    [Fact]
    public void Scatter_PickFolder_LoadsTheFolder_AndIsSaved()
    {
        PickCicadas();
        Turn(2, 1);                                       // MODE: SCATTER
        Assert.True(_ui.GoTo(CreateKeys.Scatter));
        Settle();
        Assert.Empty(P.BuildSnapshot().Layer[0]!.Variants); // ONE: just its own file

        Turn(4, 1);                                       // PICK: FOLDER
        Assert.Equal(ScatterPick.Folder, P.Layer.Pick);
        Settle();
        LayerSnapshot snap = P.BuildSnapshot().Layer[0]!;
        Assert.Equal(ScatterPick.Folder, snap.Pick);
        Assert.Equal(2, snap.Variants.Length);            // cicadas and frogs (Field/, not its subfolders)
        Assert.Equal(["Field/cicadas.wav", "Field/frogs.wav"], P.VariantFiles(P.Layer));

        Assert.Equal(ScatterPick.Folder, ProjectFile.FromJson(P.Project.ToJson()).Layers[0].Pick);
    }

    [Fact]
    public void SynthModes_WanderAndLive_HaveTheirPages()
    {
        Click(0);
        Turn(0, 2);                                       // SYNTH (SEQ)
        Assert.False(_ui.GoTo(CreateKeys.Wander));
        Assert.True(_ui.GoTo(CreateKeys.Layer));
        Turn(2, 2);                                       // MODE: WANDER
        Assert.Equal(SynthMode.Wander, P.Layer.SynthMode);
        Assert.True(_ui.GoTo(CreateKeys.Seq));            // its notes are set on SEQ
        Assert.True(_ui.GoTo(CreateKeys.Wander));
        Turn(2, 3);                                       // HOLD 2 → 5 steps
        Assert.Equal(5, P.Layer.WanderHold);

        Assert.True(_ui.GoTo(CreateKeys.Layer));
        Turn(2, 1);                                       // MODE: LIVE
        Assert.Equal(SynthMode.Live, P.Layer.SynthMode);
        Assert.False(_ui.GoTo(CreateKeys.Seq));
        Assert.False(_ui.GoTo(CreateKeys.Wander));
        Assert.True(_ui.GoTo(CreateKeys.Live));
    }

    [Fact]
    public void Live_RecordsTheKeys_QuantizedIntoTheLoop_AndClearNeedsTwoClicks()
    {
        Click(0);
        Turn(0, 2);                                       // SYNTH
        Turn(2, 3);                                       // MODE: LIVE
        Assert.True(_ui.GoTo(CreateKeys.Live));
        Click(0);                                         // REC: starts the scene too
        Assert.True(P.Recording);
        Assert.True(P.IsPlaying);

        Listen(0.5);                                      // 90 BPM: 0.75 beats in
        _ui.HandleEvent(ControlEvent.NoteEvent(69, true));
        Listen(0.3);
        _ui.HandleEvent(ControlEvent.NoteEvent(69, false));
        LiveNoteFile note = Assert.Single(P.Layer.LiveNotes);
        Assert.Equal(69, note.Note);
        Assert.Equal(0.75f, note.Start, 3);               // on the 1/16 grid
        Assert.InRange(note.Length, 0.35f, 0.55f);        // 0.3 s ≈ 0.45 beats

        Click(0);                                         // REC off
        Assert.False(P.Recording);
        _ui.HandleEvent(ControlEvent.NoteEvent(72, true));
        _ui.HandleEvent(ControlEvent.NoteEvent(72, false));
        Assert.Single(P.Layer.LiveNotes);                 // not recording: just played

        Click(3);                                         // CLEAR: asks first
        Assert.Single(P.Layer.LiveNotes);
        Click(3);
        Assert.Empty(P.Layer.LiveNotes);
    }

    [Fact]
    public void Live_NotesWrapIntoTheLoop()
    {
        Click(0);
        Turn(0, 2);
        P.Layer.LiveBars = 1;                             // a 4-beat loop
        P.Layer.LiveQuantize = 0;
        P.AddLiveNote(P.Selected, 9.3, 0.5, 60, 1f);      // played in the third pass
        Assert.Equal(1.3f, P.Layer.LiveNotes[0].Start, 3);
    }

    [Fact]
    public void Motion_DepthTurnsAMoverOn_AndClickingPeriodChangesShape()
    {
        Assert.True(_ui.GoTo(CreateKeys.Motion));
        Turn(1, 3);                                       // TARGET: CUTOFF
        Turn(3, 10);                                      // DEPTH
        MoverFile m = P.Layer.Movers[0];
        Assert.Equal(MotionTarget.Cutoff, m.Target);
        Assert.True(m.Depth > 0);
        MotionShape before = m.Shape;
        Click(2);
        Assert.NotEqual(before, m.Shape);
        Turn(0, 1);                                       // MOVER 2 is still off
        Assert.Equal(0, P.Layer.Movers[1].Depth);
    }

    [Fact]
    public void SaveAndLoad_RoundTrips_AndUnsavedChangesNeedASecondClick()
    {
        PickCicadas();
        Settle();
        Assert.True(_ui.GoTo(CreateKeys.Project));
        Turn(2, 10);                                      // TEMPO
        float tempo = P.Project.Tempo;
        Click(1);                                         // SAVE → name page
        Assert.Equal(CreateKeys.ProjectName, _ui.CurrentPage.Title);
        foreach (char c in "\b\b\b\b\b\b\b\b\b\b\b\bRAIN" + TextKeys.Enter) _ui.HandleEvent(ControlEvent.TextChar(c == '\b' ? TextKeys.Backspace : c));
        Assert.True(File.Exists(Path.Combine(_root, "Projects", "RAIN.json")));
        Assert.False(P.IsModified);

        Click(0);                                         // FILE: NEW (nothing unsaved: one click)
        Assert.Equal(LayerType.Off, P.Project.Layers[0].Type);
        P.Project.Tempo = 150; P.Changed();               // now there are unsaved changes
        Turn(0, 1);                                       // FILE: RAIN
        Click(0);
        Assert.Equal(150, P.Project.Tempo);               // armed, not loaded
        Click(0);
        Assert.Equal(tempo, P.Project.Tempo);
        Assert.Equal("Field/cicadas.wav", P.Project.Layers[0].Sample);
    }

    [Fact]
    public void SampleSets_ShowOnce_AndUpLeadsBackToTheFolder()
    {
        Click(0);
        Turn(0, 1);
        Turn(1, 1);                                       // KEYS/
        Click(1);
        Assert.Equal(["..", "BELL  (2)", "TONE  (3)"], SourceList()); // three notes, one entry; Bells/ is one instrument
        Turn(1, 1);                                       // BELL → TONE
        Assert.Equal("Keys/TONE C4.wav", P.Layer.Sample);  // the one nearest middle C
        Turn(1, -1);
        Assert.Equal("Keys/Bells/BELL C5.wav", P.Layer.Sample);
        Turn(1, -1);
        Click(1);                                         // ".." back up, landing on KEYS/
        Assert.Equal(["FIELD/", "KEYS/"], SourceList());
        Assert.Equal("KEYS/", SourceList()[((LayerPage)_ui.CurrentPage).SourceIndex]);
    }

    [Fact]
    public void OpeningAFolder_SelectsItsFirstItem_SoTheOldSourceStops()
    {
        Click(0);
        Turn(0, 1);
        Turn(1, 1);                                       // KEYS/
        Click(1);
        Assert.Equal("Keys/Bells/BELL C5.wav", P.Layer.Sample); // landed on BELL and selected it, no turn needed
        Turn(1, 1);                                       // TONE
        Turn(1, -2);                                      // ".."
        Click(1);                                         // back up: nothing new is selected
        Assert.Equal("Keys/TONE C4.wav", P.Layer.Sample);
        Turn(1, -1);                                      // FIELD/
        Click(1);
        Assert.Equal("Field/cicadas.wav", P.Layer.Sample);

        _ui.GoTo(CreateKeys.Track);
        Turn(0, 1);                                       // L2: a synth layer
        Click(0);
        Turn(0, 2);                                       // TYPE: SYNTH → the list of banks
        Turn(1, Array.IndexOf(FactoryPatches.Banks, "KEYS+WINDS")); // KEYS+WINDS/
        Click(1);
        Assert.StartsWith("KEYS+WINDS/", P.Layer.PatchName);
    }

    [Fact]
    public void ReturningToALayer_OpensTheFolderOfItsSource()
    {
        PickCicadas();
        _ui.GoTo(CreateKeys.Track);
        Turn(0, 1);                                       // L2
        Turn(0, -1);                                      // back to L1
        Click(0);
        Assert.Equal("..", SourceList()[0]);              // inside FIELD again
        Assert.Equal("cicadas".ToUpperInvariant(), SourceList()[((LayerPage)_ui.CurrentPage).SourceIndex]);
    }

    [Fact]
    public async Task Export_WritesIntoTheLibrary()
    {
        PickCicadas();
        Settle();
        Assert.True(_ui.GoTo(CreateKeys.Project));       // export lives on PROJECT's second bank
        Turn(4, -15);                                     // BARS: 1 bar
        Click(7);                                         // EXPORT
        Assert.NotNull(P.Export);
        await P.Export!.Task!;
        _ui.Update(0.01);
        Assert.True(File.Exists(Path.Combine(_root, "Samples", "Exports", "NEW SCENE.wav")));
        Assert.Contains("Exports/NEW SCENE.wav", _ui.Browser!.Library.AllFiles);
    }
}
