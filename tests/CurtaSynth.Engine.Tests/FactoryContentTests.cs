using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Patches;
using CurtaSynth.Engine;

namespace CurtaSynth.Engine.Tests;

public sealed class FactoryContentTests : IDisposable
{
    private const int Rate = 48000;
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-factory-").FullName;

    public void Dispose() => TempDirs.Delete(_root);

    /// <summary>The repo's content/Samples/Stock (found by walking up from the test binaries).</summary>
    internal static string Shipped()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "content", "Samples", FactoryContent.Folder);
            if (Directory.Exists(Path.Combine(candidate, "Instruments")))
                return candidate;
        }
        throw new DirectoryNotFoundException("content/Samples/Stock");
    }

    private static void WriteSine(string path, double hz, double seconds = 1)
    {
        var d = new float[(int)(seconds * Rate)];
        for (int i = 0; i < d.Length; i++) d[i] = 0.5f * MathF.Sin((float)(2 * Math.PI * hz * i / Rate));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WavFile.WriteFloat(path, d, 1, Rate);
    }

    private static double Hz(double midi) => 440 * Math.Pow(2, (midi - 69) / 12);

    [Fact]
    public void Install_CopiesOnce_NeverOverwrites_AndRespectsDeletions()
    {
        string shipped = Path.Combine(_root, "shipped");
        WriteSine(Path.Combine(shipped, "Ambient", "A.wav"), 440);
        WriteSine(Path.Combine(shipped, "Hits", "B.wav"), 440);
        string user = Path.Combine(_root, "home");

        Assert.Equal(2, FactoryContent.Install(user, shipped));
        string a = Path.Combine(user, "Samples", FactoryContent.Folder, "Ambient", "A.wav");
        File.WriteAllText(a, "mine");
        File.Delete(Path.Combine(user, "Samples", FactoryContent.Folder, "Hits", "B.wav"));

        Assert.Equal(0, FactoryContent.Install(user, shipped));      // same version: nothing comes back
        Assert.Equal("mine", File.ReadAllText(a));
        Assert.False(File.Exists(Path.Combine(user, "Samples", FactoryContent.Folder, "Hits", "B.wav")));
    }

    [Fact]
    public void Install_KeepsAUsersOwnVersion_OfACorrectedFactoryFile()
    {
        // This file was corrected in version 6. A copy the user changed is not the old factory file.
        string relative = Path.Combine("Instruments", "DAN TRANH", "DAN TRANH C#4.wav");
        string installed = Path.Combine(_root, "Samples", FactoryContent.Folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
        File.WriteAllText(installed, "mine");
        FactoryContent.Install(_root, Shipped());
        Assert.Equal("mine", File.ReadAllText(installed));
    }

    [Fact]
    public void Install_MovesAnOldFactoryFolder_ToStock()
    {
        string shipped = Path.Combine(_root, "shipped");
        WriteSine(Path.Combine(shipped, "Hits", "B.wav"), 440);
        string user = Path.Combine(_root, "home");
        string old = Path.Combine(user, "Samples", "Factory");
        WriteSine(Path.Combine(old, "Hits", "B.wav"), 440);
        File.WriteAllText(Path.Combine(old, ".factory-version"), FactoryContent.Version);

        FactoryContent.Install(user, shipped);
        Assert.False(Directory.Exists(old));
        Assert.True(File.Exists(Path.Combine(user, "Samples", "Stock", "Hits", "B.wav")));
    }

    [Fact]
    public void SamplesThatDifferOnlyByNote_AreOneSet_AndTheNearestLoadedOnePlays()
    {
        WriteSine(Path.Combine(_root, "Samples", "Tone", "TONE C3.wav"), Hz(48));
        WriteSine(Path.Combine(_root, "Samples", "Tone", "TONE C5.wav"), Hz(72));
        WriteSine(Path.Combine(_root, "Samples", "Tone", "OTHER C4.wav"), Hz(60));
        SampleBank bank = ContentLibrary.Load(_root).Samples;
        int c3 = bank.IndexOf("TONE C3"), c5 = bank.IndexOf("TONE C5"), other = bank.IndexOf("OTHER C4");
        Assert.Equal(2, bank.FamilySize(c3));
        Assert.Equal(1, bank.FamilySize(other));

        Assert.Equal(c3, bank.Nearest(c3, 70));                       // nothing loaded yet: itself
        bank.Request(c3);                                              // loads the whole set
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while ((bank.Get(c3) is null || bank.Get(c5) is null) && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Assert.Equal(c5, bank.Nearest(c3, 70));
        Assert.Equal(c3, bank.Nearest(c5, 50));
    }

    [Fact]
    public void Sampler_PlaysEachNoteFromTheNearestRecording_InTune()
    {
        // Two recordings an octave and a half apart; each note should come out at its own pitch.
        WriteSine(Path.Combine(_root, "Samples", "Tone", "TONE C3.wav"), Hz(48));
        WriteSine(Path.Combine(_root, "Samples", "Tone", "TONE C5.wav"), Hz(72));
        ContentLibrary content = ContentLibrary.Load(_root);
        int c3 = content.Samples.IndexOf("TONE C3");
        content.Samples.Request(c3);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (content.Samples.Get(content.Samples.IndexOf("TONE C5")) is null && DateTime.UtcNow < deadline) Thread.Sleep(10);

        foreach (int note in new[] { 50, 69 })
        {
            var e = new SynthEngine(Rate, content);
            e.Send(EngineCommand.Set(ParamId.OscModel, (int)OscModel.Sampler));
            e.Send(EngineCommand.Set(ParamId.SmpSource, c3));
            e.Send(EngineCommand.Set(ParamId.AmpSustain, 1f));
            e.Send(EngineCommand.NoteOn(note));
            var buf = new float[Rate / 2 * 2];
            e.Render(buf, 2);
            int crossings = 0;
            for (int i = 2; i < buf.Length; i += 2) if (buf[i - 2] < 0 && buf[i] >= 0) crossings++;
            Assert.InRange(crossings * 2, Hz(note) * 0.97, Hz(note) * 1.03);
        }
    }

    [Fact]
    public void FactorySamples_AllDecode_AndTunedOnesHaveARoot()
    {
        string shipped = Shipped();
        string[] files = Directory.GetFiles(shipped, "*.wav", SearchOption.AllDirectories);
        Assert.True(files.Length >= 70, $"only {files.Length} factory samples");
        foreach (string f in files)
        {
            DecodedAudio audio = new WavDecoder().Decode(f);
            Assert.True(audio.Interleaved.Length > 1000, f);
            Assert.All(audio.Interleaved, v => Assert.True(float.IsFinite(v)));
            string folder = Path.GetFileName(Path.GetDirectoryName(f)!);
            if (Path.GetRelativePath(shipped, f).StartsWith("Instruments") || folder == "Textures")
                Assert.NotNull(SampleSource.ParseRoot(Path.GetFileNameWithoutExtension(f)));
        }
    }

    [Fact]
    public void FactoryPatches_LoadCleanly_AndMakeSound()
    {
        FactoryContent.Install(_root, Shipped());
        ContentLibrary content = ContentLibrary.Load(_root);
        var ui = new UiRoot(new FakeEngine(), new FakePanel(), content);
        var renderer = new OfflineRenderer(content);
        foreach (PatchEntry entry in ui.Session.Library.Entries.Where(e => e.Kind == PatchKind.Factory))
        {
            ui.Session.Load(entry);
            Assert.True(ui.Session.LastWarnings.Count == 0, $"{entry.Name}: {string.Join(", ", ui.Session.LastWarnings)}");
            IReadOnlyList<EngineCommand> commands = ui.Session.Registry.Commands();
            foreach (EngineCommand c in commands.Where(c => c.Param is ParamId.SmpSource or ParamId.GrSource))
            {
                int index = (int)c.Value;
                content.Samples.Request(index);
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (content.Samples.Get(index) is null && DateTime.UtcNow < deadline) Thread.Sleep(5);
            }
            float[] audio = renderer.Render(commands, new RenderRequest(60, 1.5f, 1f, "unused"));
            float peak = audio.Max(MathF.Abs);
            Assert.True(peak > 0.02f && peak <= 1f, $"{entry.Name}: peak {peak}");
        }
    }
}

public class SampleSetAndBankTests
{
    [Fact]
    public void Group_CollapsesNotesOfOneInstrument_AndKeepsOthersApart()
    {
        var sets = SampleSets.Group(["A/PIANO C4.wav", "A/PIANO C2.wav", "A/PIANO C6.wav", "A/RAIN.wav", "A/INIT D3.wav", "A/INIT D3 2.wav"]);
        Assert.Equal(["INIT", "PIANO", "RAIN"], sets.Select(s => s.Name));
        SampleSet piano = sets[1];
        Assert.Equal(["A/PIANO C2.wav", "A/PIANO C4.wav", "A/PIANO C6.wav"], piano.Files);
        Assert.Equal("A/PIANO C4.wav", piano.Representative);
        Assert.False(sets[2].IsMulti);
    }

    [Fact]
    public void FactoryPatches_AreSortedIntoReadOnlyBanks()
    {
        var lib = new PatchLibrary(null, FactoryPatches.All, FactoryPatches.BankOf, FactoryPatches.Banks);
        Assert.Equal(FactoryPatches.Banks, lib.Banks.Select(b => b.Name));
        Assert.All(lib.Banks, b => Assert.True(b.ReadOnly));
        Assert.Contains(lib.Banks.Single(b => b.Name == "KEYS+WINDS").Patches, p => p.Name == "PIANO");
        Assert.Equal("INIT", lib.Banks[0].Patches[0].Name);
        Assert.Equal(FactoryPatches.All.Count + 1, lib.Entries.Count);
        Assert.All(lib.Banks, b => Assert.InRange(b.Patches.Count, 4, 16)); // no endless scrolling
    }

    [Fact]
    public void FactoryPatches_HaveUniqueNames_AndSettingsWithinTheKnobsRange()
    {
        Assert.Equal(FactoryPatches.All.Count, FactoryPatches.All.Select(p => p.Name).Distinct().Count());
        Assert.All(FactoryPatches.All, p => Assert.InRange(p.Name.Length, 1, PatchLibrary.MaxNameLength));

        // A value outside its knob's range would be clamped silently, and the patch would not sound as written.
        var ui = new UiRoot(new FakeEngine(), new FakePanel(), ContentLibrary.BuiltInOnly());
        Dictionary<string, CurtaSynth.Ui.Params.ParamControl> controls = ui.Session.Registry.Controls.ToDictionary(c => c.Param!.Value.ToString());
        foreach (PatchFile patch in FactoryPatches.All)
            foreach (var (name, value) in patch.Params)
            {
                CurtaSynth.Ui.Params.ParamControl control = controls[name];
                control.SetIndex(0);
                float min = control.Value;
                control.SetIndex(control.Steps);
                Assert.True(value >= min - 1e-3f && value <= control.Value * 1.0001f + 1e-3f, $"{patch.Name}: {name} {value} is outside {min}..{control.Value}");
            }
    }
}
