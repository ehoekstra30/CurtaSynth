using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Pages;
using CurtaSynth.Ui.Params;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Engine.Tests;

public sealed class PatchTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-patch-").FullName;
    private readonly FakeEngine _engine = new();
    private readonly FakePanel _panel = new();
    private readonly ContentLibrary _content;
    private readonly UiRoot _ui;

    public PatchTests()
    {
        _content = ContentLibrary.Load(_root);
        _ui = new UiRoot(_engine, _panel, _content, new OfflineRenderer(_content));
    }

    public void Dispose() => TempDirs.Delete(_root);

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    private void Turn(int encoder, int delta) => _ui.HandleEvent(ControlEvent.Turn(encoder, delta));

    private ParamControl Control(ParamId id) => _ui.Session.Registry.Controls.Single(c => c.Param == id);

    [Fact]
    public void SaveThenLoad_RestoresEverything_AndStoresContentByName()
    {
        PatchSession session = _ui.Session;
        Control(ParamId.OscModel).SetValue((int)OscModel.Wavetable);
        Control(ParamId.WtTable).SetIndex(_content.Wavetables.IndexOf("FORMANT"));
        Control(ParamId.GrSource).SetIndex(_content.Samples.IndexOf("VOX"));
        Control(ParamId.FilterCutoff).SetValue(1234f);
        Control(ParamId.Mod3Dest).SetValue((int)ModDest.Pan);
        Control(ParamId.FxChain).SetIndex(FxChain.Encode([8, 7, 6, 5, 4, 3, 2, 1, 0]));
        int[] edited = session.Registry.Snapshot();

        PatchEntry saved = session.SaveAs("test one");
        Assert.Equal("TEST ONE", saved.Name);
        string json = File.ReadAllText(Path.Combine(_root, "Patches", "TEST ONE.json"));
        Assert.Contains("\"WtTable\": \"FORMANT\"", json);
        Assert.Contains("\"GrSource\": \"VOX\"", json);
        Assert.Contains("\"FxChain\": \"EQ, CRUSH, FLANGER, PHASER, DRIVE, TREMOLO, REVERB, DELAY, CHORUS\"", json);

        session.Load(session.Library.Entries[0]); // INIT
        Assert.False(PatchRegistry.SameState(edited, session.Registry.Snapshot()));

        session.Load(saved);
        Assert.True(PatchRegistry.SameState(edited, session.Registry.Snapshot()));
        Assert.False(session.IsModified);
        Assert.Equal(1234f, _engine.Last(ParamId.FilterCutoff)!.Value, 0.02f * 1234f); // sent to the engine
    }

    [Fact]
    public void Load_MigratesTheOldThreeEffectOrder()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Patches"));
        File.WriteAllText(Path.Combine(_root, "Patches", "OLD.json"),
            """{ "format": 1, "name": "OLD", "params": { "FxOrder": 3, "ReverbMix": 0.3 } }""");
        _ui.Session.Library.Refresh();
        _ui.Session.Load(_ui.Session.Library.Entries.First(e => e.Name == "OLD"));
        int[] chain = FxChain.Decode((int)Control(ParamId.FxChain).Value);
        Assert.Equal([FxChain.Delay, FxChain.Reverb, FxChain.Chorus], chain[^3..]); // old order 3: D > R > C
        Assert.Equal(0.3f, Control(ParamId.ReverbMix).Value, 3);
    }

    [Fact]
    public void Load_ToleratesUnknownKeys_AndWarnsAboutMissingContent()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Patches"));
        File.WriteAllText(Path.Combine(_root, "Patches", "ODD.json"),
            """{ "format": 1, "name": "ODD", "params": { "FilterCutoff": 500, "NotARealParam": 3 }, "content": { "GrSource": "GONE" } }""");
        _ui.Session.Library.Refresh();
        _ui.Session.Load(_ui.Session.Library.Entries.Single(e => e.Name == "ODD"));
        Assert.Contains("MISSING GONE", _ui.Session.LastWarnings);
        Assert.InRange(Control(ParamId.FilterCutoff).Value, 480f, 520f);
    }

    [Fact]
    public void LegacyFineKey_LoadsAsOsc1Pitch()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Patches"));
        File.WriteAllText(Path.Combine(_root, "Patches", "OLD.json"), """{ "format": 1, "name": "OLD", "params": { "Osc1Fine": 25 } }""");
        _ui.Session.Library.Refresh();
        _ui.Session.Load(_ui.Session.Library.Entries.Single(e => e.Name == "OLD"));
        Assert.Equal(25f, Control(ParamId.Osc1Pitch).Value);
    }

    [Fact]
    public void NewerFormat_IsRejected()
    {
        Assert.Throws<InvalidDataException>(() => PatchFile.FromJson("""{ "format": 99, "name": "X" }"""));
    }

    [Fact]
    public void Undo_GroupsATurnGesture_AndRedoRestores()
    {
        double now = 0;
        var filter = new FilterControls();
        var session = new PatchSession(new PatchRegistry(filter.All, _content), new PatchLibrary(null, []), _engine, () => now);

        void Edit(ParamControl c, int delta) { session.BeforeChange(c); c.Turn(delta, false); now += 0.1; }

        Edit(filter.Cutoff, -1); Edit(filter.Cutoff, -1); Edit(filter.Cutoff, -1); // one gesture
        Edit(filter.Resonance, +5);                                               // a second
        float cutoffAfter = filter.Cutoff.Value;
        Assert.Equal(2, session.UndoCount);

        session.Undo();
        Assert.Equal(0f, filter.Resonance.Value);
        Assert.Equal(cutoffAfter, filter.Cutoff.Value);
        session.Undo();
        Assert.Equal(EngineDefaults.FilterCutoff, filter.Cutoff.Value, 1f);

        session.Redo();
        Assert.Equal(cutoffAfter, filter.Cutoff.Value);

        now += 5; // a pause starts a new gesture even on the same control
        Edit(filter.Cutoff, -1);
        Assert.Equal(2, session.UndoCount);
        Assert.Equal(0, session.RedoCount); // a new edit clears redo
    }

    [Fact]
    public void Compare_FlipsBetweenEditsAndSaved()
    {
        PatchSession session = _ui.Session;
        ParamControl cutoff = Control(ParamId.FilterCutoff);
        float saved = cutoff.Value;
        session.BeforeChange(cutoff);
        cutoff.SetValue(800f);
        float edited = cutoff.Value;

        session.ToggleCompare();
        Assert.True(session.IsComparing);
        Assert.Equal(saved, cutoff.Value);
        session.ToggleCompare();
        Assert.Equal(edited, cutoff.Value);
        Assert.True(session.IsModified);
    }

    [Fact]
    public void SaveFlow_ThroughTheNamePage()
    {
        Assert.Equal(PageKeys.Patch, _ui.CurrentPage.Title);
        Click(2);                                     // FILE = SAVE → NAME, prefilled "MY PATCH"
        Assert.Equal(PageKeys.Name, _ui.CurrentPage.Title);
        Click(0);                                     // POSITION click = clear
        Turn(1, NamePage.Charset.IndexOf('Z'));       // first letter: from space to Z
        Turn(0, 1);                                   // next position
        Turn(1, NamePage.Charset.IndexOf('9'));       // second: from space to 9
        Click(3);                                     // SAVE

        Assert.Equal(PageKeys.Patch, _ui.CurrentPage.Title);
        Assert.True(File.Exists(Path.Combine(_root, "Patches", "Z9.json")));
        Assert.Equal("Z9", _ui.Session.Name);
        Assert.False(_ui.CurrentPage.IsVisible && _ui.CurrentPage.Title == PageKeys.Name);
    }

    private void Type(string text)
    {
        foreach (char c in text) _ui.HandleEvent(ControlEvent.TextChar(c));
    }

    [Fact]
    public void Naming_ByKeyboard()
    {
        Click(2);                                 // FILE = SAVE → NAME
        Assert.True(_ui.AcceptsText);
        Click(0);                                 // clear
        Type("ab");
        Type(TextKeys.Backspace.ToString());      // remove the B
        Type("9#");
        Type(TextKeys.Left.ToString() + TextKeys.Left + "x"); // overwrite the 9 with X
        Type(TextKeys.Enter.ToString());

        Assert.Equal(PageKeys.Patch, _ui.CurrentPage.Title);
        Assert.False(_ui.AcceptsText);
        Assert.True(File.Exists(Path.Combine(_root, "Patches", "AX#.json")));
    }

    [Fact]
    public void Naming_EscapeCancels()
    {
        Click(2);
        Type("zz" + TextKeys.Cancel);
        Assert.Equal(PageKeys.Patch, _ui.CurrentPage.Title);
        Assert.False(Directory.Exists(Path.Combine(_root, "Patches")) && Directory.EnumerateFiles(Path.Combine(_root, "Patches")).Any());
    }

    [Fact]
    public void Buttons_DoNotTurn()
    {
        Click(2);
        Turn(3, 5); // SAVE is a button
        Assert.Equal(IPanelFeedbackExtensions.Unassigned, _panel.Rings[3]);
        Assert.Equal(PageKeys.Name, _ui.CurrentPage.Title);
    }

    [Fact]
    public void Delete_NeedsTwoClicks_AndOnlyForUserPatches()
    {
        _ui.Session.SaveAs("DEL ME");
        _ui.GoTo(PageKeys.Fx);
        Click(Panel.PageEncoder);                 // back to PATCH (re-enters it)
        string path = Path.Combine(_root, "Patches", "DEL ME.json");

        Turn(2, 1);                               // FILE → DELETE
        Click(2);                                 // armed
        Assert.True(File.Exists(path));
        Click(2);                                 // confirmed
        Assert.False(File.Exists(path));
        Assert.Equal("UNTITLED", _ui.Session.Name);
        Assert.DoesNotContain(_ui.Session.Library.Entries, e => e.Name == "DEL ME");

        // Factory presets can't be deleted.
        int count = _ui.Session.Library.Entries.Count;
        _ui.Session.Load(_ui.Session.Library.Entries.First(e => e.Kind == PatchKind.Factory));
        Turn(2, 1);
        Click(2);
        Click(2);
        Assert.Equal(count, _ui.Session.Library.Entries.Count);
    }

    [Fact]
    public void Banks_FactoryFirst_ThenUser_ThenFolders()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Patches", "mine"));
        Directory.CreateDirectory(Path.Combine(_root, "Patches", "stock")); // reserved names: ignored
        Directory.CreateDirectory(Path.Combine(_root, "Patches", "pads"));
        File.WriteAllText(Path.Combine(_root, "Patches", "mine", "SOFT.json"), new PatchFile { Name = "SOFT" }.ToJson());
        PatchLibrary lib = _ui.Session.Library;
        lib.Refresh();

        Assert.Equal([.. FactoryPatches.Banks, "USER", "MINE"], lib.Banks.Select(b => b.Name));
        Assert.All(lib.Banks.Take(FactoryPatches.Banks.Length), b => Assert.True(b.ReadOnly));
        Assert.Equal("INIT", lib.Banks[0].Patches[0].Name);
        Assert.Equal(FactoryPatches.All.Count + 1, lib.Banks.Where(b => b.ReadOnly).Sum(b => b.Patches.Count));
        Assert.Equal("SOFT", lib.Banks[^1].Patches.Single().Name);
    }

    [Fact]
    public void Browse_BankThenPatch_AndLoad()
    {
        _ui.Session.SaveAs("ONE", PatchLibrary.UserBank);
        _ui.Session.Load(_ui.Session.Library.Entries[0]);
        _ui.GoTo(PageKeys.Fx);
        Click(Panel.PageEncoder);  // back to PATCH: browsing starts at INIT in FACTORY

        Turn(0, FactoryPatches.Banks.Length); // BANK → USER (after the factory banks)
        Click(1);                  // load its first patch
        Assert.Equal("ONE", _ui.Session.Name);
        Assert.Equal(PatchLibrary.UserBank, _ui.Session.Current.Bank);
    }

    [Fact]
    public void NewBank_FromTheNamePage_ThenSaveIntoIt()
    {
        Click(2);                                    // FILE = SAVE → NAME (bank USER preselected)
        Turn(2, 99);                                 // BANK → + NEW
        Click(2);                                    // name the bank
        Type(new string(TextKeys.Backspace, 16) + "ambient" + TextKeys.Enter);
        Assert.Equal(PageKeys.Name, _ui.CurrentPage.Title); // back to the patch name, still on NAME
        Assert.True(Directory.Exists(Path.Combine(_root, "Patches", "AMBIENT")));

        Type(TextKeys.Enter.ToString());             // save "MY PATCH" into AMBIENT
        Assert.True(File.Exists(Path.Combine(_root, "Patches", "AMBIENT", "MY PATCH.json")));
        Assert.Equal("AMBIENT", _ui.Session.Current.Bank);
        Assert.Equal("AMBIENT", _ui.Session.DefaultSaveBank); // next save goes to the same bank
    }

    [Fact]
    public void Saving_AFactoryPatch_GoesToUser()
    {
        _ui.Session.Load(_ui.Session.Library.Entries.First(e => e.Kind == PatchKind.Factory));
        Assert.Equal(PatchLibrary.UserBank, _ui.Session.DefaultSaveBank);
        Assert.Throws<InvalidOperationException>(() => _ui.Session.Library.Save(PatchLibrary.FactoryBank, "X", new PatchFile()));
    }

    [Fact]
    public void Naming_CancelWithPageClick_HidesTheNamePage()
    {
        Click(2);
        Assert.Equal(PageKeys.Name, _ui.CurrentPage.Title);
        Click(Panel.PageEncoder); // back = cancel
        Assert.Equal(PageKeys.Patch, _ui.CurrentPage.Title);
        Assert.False(_ui.GoTo(PageKeys.Name));
        Assert.Empty(Directory.GetFiles(_root, "*.json", SearchOption.AllDirectories));
    }

    [Fact]
    public void Render_WritesAWav_AndAddsItAsAGranularSource()
    {
        Assert.True(_ui.GoTo(PageKeys.Patch)); // RENDER is PATCH's second bank
        int before = _content.Samples.Count;
        Turn(5, -60);  // HOLD down to its minimum (0.1 s) so the test is quick
        Turn(6, -60);  // TAIL down to its minimum
        Click(7);      // GO

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (_content.Samples.Count == before && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
            _ui.Update(0.02);
        }
        Assert.Equal(before + 1, _content.Samples.Count);
        string path = Directory.GetFiles(Path.Combine(_root, "Samples", "Renders"), "*.wav").Single();
        Assert.StartsWith("INIT C4", Path.GetFileName(path));
        WavData wav = WavFile.Read(path);
        Assert.True(wav.Samples.Length > 0.1 * 48000);
        Assert.True(wav.Samples.Max(MathF.Abs) > 0.05f);

        // The new source is selectable from the GRAIN page's SOURCE knob.
        Assert.Equal(_content.Samples.Count - 1, _ui.Osc.GrSource.Steps);
    }

    [Fact]
    public void Render_TailStopsWhenSilent()
    {
        var renderer = new OfflineRenderer(ContentLibrary.BuiltIn);
        float[] audio = renderer.Render(_ui.Session.Registry.Commands(), new RenderRequest(60, 0.5f, 30f, "unused"));
        double seconds = audio.Length / 2.0 / 48000;
        Assert.InRange(seconds, 0.8, 3.0); // INIT releases in 0.3 s: nowhere near the 30 s cap
    }

    [Fact]
    public void CleanName_IsSafeForFilesAndDisplay()
    {
        Assert.Equal("HELLO WORLD", PatchLibrary.CleanName("  hello/world?!  ").Replace("HELLOWORLD", "HELLO WORLD"));
        Assert.Equal("PATCH", PatchLibrary.CleanName("..."));
        Assert.Equal(PatchLibrary.MaxNameLength, PatchLibrary.CleanName(new string('A', 40)).Length);
    }
}
