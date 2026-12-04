using CurtaSynth.Audio;
using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Pages;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Engine.Tests;

public sealed class SampleLibraryTests : IDisposable
{
    private const int Rate = 48000;
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-library-").FullName;
    private string Samples => Path.Combine(_root, "Samples");

    public void Dispose() => TempDirs.Delete(_root);

    internal static float[] Sine(double hz, double seconds, int channels = 1)
    {
        int frames = (int)(seconds * Rate);
        var s = new float[frames * channels];
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < channels; c++) s[f * channels + c] = 0.5f * MathF.Sin((float)(2 * Math.PI * hz * f / Rate)) * (c == 1 ? 0.5f : 1f);
        return s;
    }

    private void Wav(string relative, int channels = 1, double seconds = 0.5)
    {
        string path = Path.Combine(Samples, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WavFile.WriteFloat(path, Sine(440, seconds, channels), channels, Rate);
    }

    [Theory]
    [InlineData("INIT D3", 50)]
    [InlineData("BRASS SAW D#3 2", 51)]
    [InlineData("PAD A-1", 9)]
    public void RootNote_ComesFromTheName(string name, int expected) => Assert.Equal(expected, SampleSource.ParseRoot(name));

    [Fact]
    public void RootNote_DefaultsToMiddleC()
    {
        Assert.Null(SampleSource.ParseRoot("cicadas at night"));
        Assert.Equal(60, new SampleSource("cicadas", [0f, 0f], Rate).Root);
    }

    [Fact]
    public void Library_BrowsesTheFolderTree()
    {
        Wav("kick.wav");
        Wav("Field/cicadas.wav");
        Wav("Field/Night/owl.wav");
        File.WriteAllText(Path.Combine(Samples, "Field", "notes.txt"), "not audio");
        var lib = new SampleLibrary(Samples, Decoders.Default);

        Assert.Equal(["Field"], lib.FoldersIn(""));
        Assert.Equal(["kick.wav"], lib.FilesIn(""));
        Assert.Equal(["Field/Night"], lib.FoldersIn("Field"));
        Assert.Equal(["Field/cicadas.wav"], lib.FilesIn("Field"));
        Assert.Equal(["Field/cicadas.wav"], lib.Find("CICA"));
    }

    [Fact]
    public void Library_TagsAndDetails_PersistInTheIndex()
    {
        Wav("Field/cicadas.wav", channels: 2);
        var lib = new SampleLibrary(Samples, Decoders.Default);
        Assert.Null(lib.Details("Field/cicadas.wav"));
        Assert.True(lib.ToggleTag("Field/cicadas.wav", "NIGHT"));
        SampleSource? s = lib.Load("Field/cicadas.wav");
        Assert.NotNull(s);
        Assert.True(s.IsStereo);

        var again = new SampleLibrary(Samples, Decoders.Default); // a fresh start reads library.json
        Assert.Equal(["NIGHT"], again.TagsOf("Field/cicadas.wav"));
        Assert.Equal(["Field/cicadas.wav"], again.FilesTagged("NIGHT"));
        SampleRecord d = again.Details("Field/cicadas.wav")!;
        Assert.Equal(2, d.Channels);
        Assert.Equal(0.5, d.Seconds, 2);
        Assert.Equal(SampleLibrary.OverviewPoints, again.Overview("Field/cicadas.wav")!.Length);

        Wav("Field/cicadas.wav", seconds: 1.0);                    // the file changed: details are stale
        Assert.Null(again.Details("Field/cicadas.wav"));
        Assert.False(again.ToggleTag("Field/cicadas.wav", "NIGHT")); // tags stay with the path
    }

    [Fact]
    public void MiniaudioDecoder_ReadsWhatWeWrite()
    {
        if (!MiniaudioDecoder.IsAvailable()) return; // native library not built (non-Linux); covered by the WAV decoder tests
        Wav("tone.wav", channels: 2);
        DecodedAudio a = new MiniaudioDecoder().Decode(Path.Combine(Samples, "tone.wav"));
        Assert.Equal(2, a.Channels);
        Assert.Equal(Rate, a.SampleRate);
        float[] expected = Sine(440, 0.5, 2);
        Assert.Equal(expected.Length, a.Interleaved.Length);
        for (int i = 0; i < expected.Length; i += 997) Assert.Equal(expected[i], a.Interleaved[i], 4);
    }
}

public class PreviewAndSamplerTests
{
    private const int Rate = 48000;

    private static (float[] L, float[] R) Render(SynthEngine e, double seconds)
    {
        int frames = (int)(seconds * Rate);
        var stereo = new float[256 * 2];
        var l = new float[frames];
        var r = new float[frames];
        for (int done = 0; done < frames; done += 256)
        {
            int n = Math.Min(256, frames - done);
            e.Render(stereo.AsSpan(0, n * 2), 2);
            for (int i = 0; i < n; i++) { l[done + i] = stereo[i * 2]; r[done + i] = stereo[i * 2 + 1]; }
        }
        return (l, r);
    }

    private static double Rms(ReadOnlySpan<float> s)
    {
        double sum = 0;
        foreach (float v in s) sum += v * v;
        return Math.Sqrt(sum / Math.Max(1, s.Length));
    }

    private static double Hz(float[] s)
    {
        int first = -1, last = -1, count = 0;
        for (int i = 1; i < s.Length; i++)
            if (s[i - 1] < 0 && s[i] >= 0) { if (first < 0) first = i; last = i; count++; }
        return count < 2 ? 0 : (count - 1) * (double)Rate / (last - first);
    }

    [Fact]
    public void Preview_PlaysWithoutNotes_AndStops()
    {
        var e = new SynthEngine(Rate);
        float[] tone = SampleLibraryTests.Sine(440, 1);
        e.Preview(new PreviewClip(tone, null, Rate));
        var (l, r) = Render(e, 0.25);
        Assert.True(Rms(l.AsSpan(2400)) > 0.1 && Rms(r.AsSpan(2400)) > 0.1);
        Assert.InRange(e.PreviewPlayback.Position!.Value, 0.2f, 0.3f);
        Assert.Equal(0, e.ActiveVoices); // not a synth voice

        e.Preview(null);
        Render(e, 0.05);
        Assert.True(Rms(Render(e, 0.1).L) < 1e-4);
        Assert.Null(e.PreviewPlayback.Position);
    }

    private static SynthEngine Sampler(string name, float[] data, params (ParamId, float)[] settings)
    {
        var content = ContentLibrary.Create(BuiltInContent.Wavetables().Take(1), [new SampleSource(name, data, Rate)]);
        var e = new SynthEngine(Rate, content);
        e.Send(EngineCommand.Set(ParamId.OscModel, (int)OscModel.Sampler));
        e.Send(EngineCommand.Set(ParamId.AmpSustain, 1f));
        e.Send(EngineCommand.Set(ParamId.Osc1Level, 0.5f));
        foreach (var (id, v) in settings) e.Send(EngineCommand.Set(id, v));
        return e;
    }

    [Fact]
    public void Sampler_PitchesFromTheRootInTheName()
    {
        float[] tone = SampleLibraryTests.Sine(440, 2);
        var e = Sampler("TONE A4", tone);                  // root = A4: plays back unchanged on A4
        e.Send(EngineCommand.NoteOn(69));
        Assert.InRange(Hz(Render(e, 0.5).L[2400..]), 436, 444);

        var octave = Sampler("TONE A4", tone);
        octave.Send(EngineCommand.NoteOn(81));             // an octave up: twice as fast
        Assert.InRange(Hz(Render(octave, 0.5).L[2400..]), 872, 888);
    }

    [Fact]
    public void Sampler_OneShotEnds_LoopKeepsGoing()
    {
        float[] tone = SampleLibraryTests.Sine(440, 0.2);
        var once = Sampler("T A4", tone);
        var looped = Sampler("T A4", tone, (ParamId.SmpLoop, 1));
        once.Send(EngineCommand.NoteOn(69));
        looped.Send(EngineCommand.NoteOn(69));
        Assert.True(Rms(Render(once, 0.5).L[(int)(0.3 * Rate)..]) < 1e-4);   // silent after 0.2 s
        Assert.True(Rms(Render(looped, 0.5).L[(int)(0.3 * Rate)..]) > 0.05);
    }

    [Fact]
    public void Sampler_EndBeforeStart_PlaysBackwards()
    {
        var ramp = new float[Rate]; // rising ramp: forwards goes up, backwards goes down
        for (int i = 0; i < ramp.Length; i++) ramp[i] = -0.5f + i / (float)ramp.Length;
        var e = Sampler("RAMP C4", ramp, (ParamId.SmpStart, 1f), (ParamId.SmpEnd, 0f), (ParamId.AmpAttack, 0.001f));
        e.Send(EngineCommand.NoteOn(60));
        float[] s = Render(e, 0.5).L;
        Assert.True(s[4800] > s[20000], "should fall when reversed");
    }

    [Fact]
    public void SamplerAndPreview_DoNotAllocate()
    {
        float[] tone = SampleLibraryTests.Sine(440, 1, 1);
        var e = Sampler("T A4", tone, (ParamId.SmpLoop, 1), (ParamId.Unison, 2));
        var buffer = new float[512];
        void Play(int n)
        {
            for (int i = 0; i < n; i++)
            {
                if (i % 50 == 0) e.Send(EngineCommand.NoteOn(50 + i % 24));
                e.Render(buffer, 2);
                if (i % 50 == 40) e.Send(EngineCommand.NoteOff(50 + (i - 40) % 24));
            }
        }
        var clip = new PreviewClip(tone, tone, Rate);
        e.Preview(clip);
        Play(300);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Play(300);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

public sealed class LibraryUiTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-libui-").FullName;
    private readonly FakeEngine _engine = new();
    private readonly FakePanel _panel = new();
    private readonly UiRoot _ui;

    public LibraryUiTests()
    {
        foreach (string rel in new[] { "kick.wav", "Field/cicadas.wav", "Field/frogs.wav" })
        {
            string path = Path.Combine(_root, "Samples", rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WavFile.WriteFloat(path, SampleLibraryTests.Sine(440, 0.3), 1, 48000);
        }
        _ui = new UiRoot(_engine, _panel, ContentLibrary.Load(_root), startInMenu: true);
    }

    public void Dispose() => TempDirs.Delete(_root);

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    private void Turn(int encoder, int delta) => _ui.HandleEvent(ControlEvent.Turn(encoder, delta));

    private void WaitForPreview()
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        int before = _engine.Previews.Count;
        while (_engine.Previews.Count == before && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(10);
            _ui.Update(0.01);
        }
    }

    [Fact]
    public void Browse_IntoAFolder_AutoPreviews_AndUseLoadsTheSampler()
    {
        Click(0);                                                   // menu → LIBRARY
        Assert.Equal(PageKeys.Browse, _ui.CurrentPage.Title);
        Browser b = new(_ui.Browser!);
        Assert.Equal(["Field/", "kick"], b.Names);                  // folders first, then files

        Click(0);                                                   // open Field
        Assert.Equal(["..", "cicadas", "frogs"], b.Names);
        Turn(0, 1);                                                 // highlight cicadas: auto-preview
        WaitForPreview();
        Assert.NotNull(_engine.Previews[^1]);

        Click(3);                                                   // USE (SAMPLER is the default)
        Assert.Equal(OscModel.Sampler, _ui.Osc.CurrentModel);
        int index = (int)_ui.Osc.SmpSource.Value;
        Assert.Equal("cicadas", _ui.Osc.Content.Samples.Name(index));

        var saved = _ui.Session.SaveAs("WITH SAMPLE");               // stored by name in the patch
        Assert.Contains("\"SmpSource\": \"cicadas\"", File.ReadAllText(saved.Path!));
    }

    [Fact]
    public void Tags_NewTag_ThenFindByTagAndName()
    {
        Click(0);
        Click(0);                                                   // into Field
        Turn(0, 2);                                                 // frogs
        _ui.GoTo(PageKeys.Tags);
        Click(1);                                                   // "+NEW" (no tags yet)
        Assert.Equal(PageKeys.NewTag, _ui.CurrentPage.Title);
        foreach (char c in "pond" + TextKeys.Enter) _ui.HandleEvent(ControlEvent.TextChar(c));
        Assert.Equal(PageKeys.Tags, _ui.CurrentPage.Title);
        Assert.Equal(["POND"], _ui.Browser!.Library.TagsOf("Field/frogs.wav"));

        _ui.GoTo(PageKeys.Find);
        Turn(2, 1);                                                 // TAG: POND
        Assert.Equal(["frogs"], new Browser(_ui.Browser!).Names);
        foreach (char c in "cic") _ui.HandleEvent(ControlEvent.TextChar(c));
        Assert.Empty(new Browser(_ui.Browser!).Names);              // name AND tag: nothing
        Turn(2, -1);                                                // TAG: ANY
        Assert.Equal(["cicadas"], new Browser(_ui.Browser!).Names);
        _ui.HandleEvent(ControlEvent.TextChar(TextKeys.Enter));     // SHOW → back to BROWSE
        Assert.Equal(PageKeys.Browse, _ui.CurrentPage.Title);
    }

    [Fact]
    public void Delete_NeedsTwoClicks_AndMovesTheFileToTheTrash()
    {
        string trash = Path.Combine(_root, "Trash");
        _ui.Browser!.Library.TrashDirectory = trash;
        Click(0);
        Click(0);                                                   // into Field
        Turn(0, 2);                                                 // frogs
        string frogs = Path.Combine(_root, "Samples", "Field", "frogs.wav");

        Click(1);                                                   // armed
        Assert.True(File.Exists(frogs));
        Click(1);                                                   // confirmed
        Assert.False(File.Exists(frogs));
        Assert.True(File.Exists(Path.Combine(trash, "files", "frogs.wav")));
        Assert.Contains("Path=", File.ReadAllText(Path.Combine(trash, "info", "frogs.wav.trashinfo")));
        Assert.Equal(["..", "cicadas"], new Browser(_ui.Browser!).Names);
    }

    [Fact]
    public void ComingBackToTheLibrary_ClearsTheSearch_AndLeavingStopsPreview()
    {
        Click(0);                                                   // LIBRARY
        _ui.GoTo(PageKeys.Find);
        foreach (char c in "frog") _ui.HandleEvent(ControlEvent.TextChar(c));
        Assert.Equal(["frogs"], new Browser(_ui.Browser!).Names);

        _ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Menu, true));
        Assert.Null(_engine.Previews[^1]);                          // leaving stopped the preview
        Click(0);                                                   // LIBRARY again
        Assert.Equal(LibraryBrowser.Mode.Folder, _ui.Browser!.Current);
        Assert.Equal(["Field/", "kick"], new Browser(_ui.Browser!).Names);
        _ui.GoTo(PageKeys.Find);
        Assert.Equal("", ((TextEntryPage)_ui.CurrentPage).Text);
    }

    private sealed class Browser(LibraryBrowser b)
    {
        public List<string> Names => b.Entries.Select(e => e.Name).ToList();
    }
}
