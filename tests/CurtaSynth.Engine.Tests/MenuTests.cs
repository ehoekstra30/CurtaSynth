using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Create;

namespace CurtaSynth.Engine.Tests;

public class MenuTests
{
    private readonly UiRoot _ui = new(new FakeEngine(), new FakePanel(), ContentLibrary.BuiltIn, startInMenu: true);

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    [Fact]
    public void Menu_EntersEachWorkflow()
    {
        Assert.Equal(PageKeys.Menu, _ui.CurrentPage.Title);
        (int Knob, Workflow Workflow, string FirstPage)[] choices =
        [
            (0, Workflow.Library, PageKeys.Library),
            (1, Workflow.Synth, PageKeys.Patch),
            (2, Workflow.Create, CurtaSynth.Ui.Create.CreateKeys.Track),
            (3, Workflow.Amp, PageKeys.Amp),
            (4, Workflow.Groove, CurtaSynth.Ui.Groove.GrooveKeys.Groove), // knob 5, under the second screen
            (5, Workflow.Settings, PageKeys.System),         // always last
        ];
        foreach (var (knob, workflow, first) in choices)
        {
            _ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Menu, true));
            Click(knob);
            Assert.Equal(workflow, _ui.CurrentWorkflow);
            Assert.Equal(first, _ui.CurrentPage.Title);
        }
    }

    [Fact]
    public void PageKnob_StaysInsideTheWorkflow()
    {
        Click(2);                                             // CREATE
        _ui.HandleEvent(ControlEvent.Turn(Panel.PageEncoder, 20));
        Assert.Equal(CreateKeys.Project, _ui.CurrentPage.Title); // its last page, not a synth page
        _ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Menu, true));
        Assert.Equal(PageKeys.Menu, _ui.CurrentPage.Title);
    }

    [Fact]
    public void JumpsAcrossWorkflows_Work()
    {
        Assert.True(_ui.GoTo(PageKeys.Filter));
        Assert.Equal(Workflow.Synth, _ui.CurrentWorkflow);
    }
}

[CollectionDefinition("Tuning", DisableParallelization = true)]
public sealed class TuningCollection;

/// <summary>A4 is shared by everything that turns notes into Hz, so this runs on its own.</summary>
[Collection("Tuning")]
public sealed class TuningTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-tuning-").FullName;

    public void Dispose()
    {
        Tuning.A4Hz = Tuning.StandardA4Hz;
        TempDirs.Delete(_root);
    }

    [Fact]
    public void A4Reference_Retunes_AndIsRemembered()
    {
        var content = ContentLibrary.Load(_root);
        var ui = new UiRoot(new FakeEngine(), new FakePanel(), content);
        ui.GoTo(PageKeys.System);
        ui.HandleEvent(ControlEvent.Turn(4, -1));                 // knob 5, A4: 10 steps of 0.1 Hz down
        Assert.Equal(439f, Tuning.A4Hz, 2);
        Assert.Equal(439f * 2, Tuning.NoteToHz(81), 1);

        Tuning.A4Hz = Tuning.StandardA4Hz;
        _ = new UiRoot(new FakeEngine(), new FakePanel(), content); // a fresh start reads settings.json
        Assert.Equal(439f, Tuning.A4Hz, 2);
    }
}
