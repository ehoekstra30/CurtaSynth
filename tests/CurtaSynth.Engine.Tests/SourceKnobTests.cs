using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Pages;

namespace CurtaSynth.Engine.Tests;

/// <summary>The SAMPLER and GRAIN pages' SOURCE knob browses folders instead of one long list.</summary>
public sealed class SourceKnobTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-srcknob-").FullName;
    private readonly UiRoot _ui;

    public SourceKnobTests()
    {
        foreach (string rel in new[] { "Field/frogs.wav", "Keys/TONE C3.wav", "Keys/TONE C4.wav", "Keys/TONE C5.wav" })
        {
            string path = Path.Combine(_root, "Samples", rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WavFile.WriteFloat(path, SampleLibraryTests.Sine(440, 0.2), 1, 48000);
        }
        _ui = new UiRoot(new FakeEngine(), new FakePanel(), ContentLibrary.Load(_root));
    }

    public void Dispose() => TempDirs.Delete(_root);

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    private void Turn(int encoder, int delta) => _ui.HandleEvent(ControlEvent.Turn(encoder, delta));

    private string Source(ParamId id) => _ui.Osc.Content.Samples.Name((int)(id == ParamId.SmpSource ? _ui.Osc.SmpSource : _ui.Osc.GrSource).Value);

    private void ShowModel(OscModel model, string page)
    {
        _ui.Osc.Model.SetValue((int)model);
        Assert.True(_ui.GoTo(page));
    }

    [Fact]
    public void Sampler_BrowsesFolders_PicksASetOnce_AndUndoRestores()
    {
        ShowModel(OscModel.Sampler, PageKeys.Osc);                 // SOURCE is knob 4
        string before = Source(ParamId.SmpSource);                 // a built-in: SOURCE opens in BUILT-IN/
        Turn(3, -10);                                               // up to ".."
        Click(3);                                                   // back to Samples
        Turn(3, -10);
        Turn(3, 2);                                                 // BUILT-IN/, FIELD/, KEYS/
        Click(3);                                                   // open KEYS: lands on TONE
        Turn(3, -1);
        Turn(3, 1);                                                 // TONE (three notes, one entry)
        Assert.Equal("TONE C4", Source(ParamId.SmpSource));          // the one nearest middle C

        Assert.True(_ui.Session.Undo());
        Assert.Equal(before, Source(ParamId.SmpSource));
    }

    [Fact]
    public void Grain_ReopensAtTheCurrentSourcesFolder_AndBuiltInsHaveTheirOwnFolder()
    {
        ShowModel(OscModel.Granular, PageKeys.Osc);                // SOURCE is knob 4
        Turn(3, -10);                                               // ".." in BUILT-IN
        Click(3);
        Turn(3, 1);                                                 // FIELD/ (this is a one-file folder, so: FROGS)
        Assert.Equal("frogs", Source(ParamId.GrSource));

        _ui.GoTo(PageKeys.Filter);
        _ui.GoTo(PageKeys.Osc);                                     // re-enter: the knob shows frogs, not item 0
        Assert.Equal("frogs", Source(ParamId.GrSource));
        Click(3);                                                   // a sample: clicking does nothing
        Assert.Equal(PageKeys.Osc, _ui.CurrentPage.Title);
        Assert.Equal("frogs", Source(ParamId.GrSource));
    }
}
