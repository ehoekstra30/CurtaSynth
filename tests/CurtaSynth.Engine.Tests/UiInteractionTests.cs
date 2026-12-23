using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Pages;

namespace CurtaSynth.Engine.Tests;

public class UiInteractionTests
{
    private readonly FakeEngine _engine = new();
    private readonly FakePanel _panel = new();
    private readonly UiRoot _ui;

    public UiInteractionTests() => _ui = new UiRoot(_engine, _panel, ContentLibrary.BuiltIn);

    private void StartOnOsc() => Assert.True(_ui.GoTo(PageKeys.Osc));

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    private void Turn(int encoder, int delta) => _ui.HandleEvent(ControlEvent.Turn(encoder, delta));

    [Fact]
    public void BothScreens_DrawOnEveryPage_AndTheSecondBankLabelsItsKnobs()
    {
        var main = new Framebuffer();
        var side = new Framebuffer();
        foreach (Workflow workflow in new[] { Workflow.Synth, Workflow.Create, Workflow.Groove, Workflow.Settings })
        {
            _ui.Enter(workflow);
            for (int page = 0; page < 20; page++)
            {
                side.Clear();
                _ui.Update(1 / 60.0);
                _ui.Render(main, side);
                Assert.Contains(side.Pixels, p => p > 0); // status line, scope band, strip
                Turn(Panel.PageEncoder, 1);
            }
        }

        _ui.GoTo(PageKeys.AmpEnv);
        Assert.Equal("MACRO 1", _panel.Labels[4]);
        Assert.Equal("MACRO 4", _panel.Labels[7]);
        Click(0);                                     // ATTACK → AMP SHAPE (hold and curves)
        Assert.Equal(PageKeys.AmpShape, _ui.CurrentPage.Title);
        Assert.Equal("HOLD", _panel.Labels[0]);
        Click(1);                                     // and back
        Assert.Equal(PageKeys.AmpEnv, _ui.CurrentPage.Title);
        _ui.GoTo(PageKeys.Mixer);                     // a page with a part-used second bank
        Assert.Equal("COLOR", _panel.Labels[4]);
        Assert.Equal("", _panel.Labels[5]);
        Assert.Equal(IPanelFeedbackExtensions.Unassigned, _panel.Rings[5]);
        Assert.Equal("PAGE", _panel.Labels[Panel.PageEncoder]);
    }

    [Fact]
    public void Fx_GrabDragDrop_ReordersChainAndMixKnobsFollow()
    {
        Assert.True(_ui.GoTo(PageKeys.Fx));
        var fx = Assert.IsType<FxPage>(_ui.CurrentPage);
        Assert.Equal(FxChain.Default, fx.Chain);
        Assert.Equal(FxChain.Drive, fx.Selected);

        Click(0);                 // grab DRIVE (cursor starts on the first slot)
        Assert.True(fx.IsGrabbing);
        Turn(0, +1);              // drag it one place right
        Turn(0, +1);              // and again
        Click(0);                 // drop
        Assert.False(fx.IsGrabbing);

        int[] expected = [FxChain.Crush, FxChain.Eq, FxChain.Drive, .. FxChain.Default[3..]];
        Assert.Equal(expected, fx.Chain);
        Assert.Equal(FxChain.Encode(expected), _engine.Last(ParamId.FxChain));
        Assert.Equal(FxChain.Drive, fx.Selected);                   // the cursor followed the dragged effect
        Assert.Equal(["CHAIN", "MIX", "PRESET", "EDIT"], _panel.Labels[..4]);
        Turn(1, 10);                                                 // MIX now edits the drive
        Assert.Equal(0.2f, _engine.Last(ParamId.DriveMix)!.Value, 3);

        // Not grabbed: turning just moves the cursor, the chain stays put.
        Turn(0, -1);
        Assert.Equal(expected, fx.Chain);

        // One undo step puts the whole order back.
        _ui.Session.Undo(); // the mix
        _ui.Session.Undo(); // the drag
        Assert.Equal(FxChain.Encode(FxChain.Default), _engine.Last(ParamId.FxChain));
    }

    [Fact]
    public void Fx_EditOpensTheHighlightedEffect_PageClickGoesBack()
    {
        _ui.GoTo(PageKeys.Fx);
        Click(3);                 // EDIT: cursor starts on DRIVE
        Assert.Equal("DRIVE", _ui.CurrentPage.Title);
        Click(Panel.PageEncoder);

        Turn(0, 8);               // highlight REVERB, the last
        Click(3);
        Assert.Equal(PageKeys.Reverb, _ui.CurrentPage.Title);
        Assert.Equal(["DECAY", "SIZE", "DAMP", "PREDELAY"], _panel.Labels[..4]);
        Click(Panel.PageEncoder);
        Assert.Equal(PageKeys.Fx, _ui.CurrentPage.Title);
    }

    [Fact]
    public void Fx_PresetSetsTheEffect_TurnsItOnIfOff_AndUndoesInOneStep()
    {
        _ui.GoTo(PageKeys.Fx);
        var fx = (FxPage)_ui.CurrentPage;
        Turn(0, 8);                                                  // REVERB
        Assert.Equal(-1, fx.Preset);                                 // INIT settings are no preset: CUSTOM
        Turn(2, 1);                                                  // right from CUSTOM: the first preset
        Assert.Equal(0, fx.Preset);
        Assert.Equal(0.8f, _engine.Last(ParamId.ReverbDecay)!.Value, 0.03f); // ROOM
        Assert.Equal(0.25f, _engine.Last(ParamId.ReverbMix)!.Value, 3);      // was off: turned up to the preset's mix

        Turn(1, -5);                                                 // MIX 15%
        Turn(2, 3);                                                  // ROOM → HALL: the mix stays where the user put it
        Assert.Equal("HALL", FxPresets.For(FxChain.Reverb)[fx.Preset].Name);
        Assert.Equal(2.8f, _engine.Last(ParamId.ReverbDecay)!.Value, 0.1f);
        Assert.Equal(0.15f, _engine.Last(ParamId.ReverbMix)!.Value, 3);

        _ui.GoTo("REVERB");
        Turn(0, 5);                                                  // edit DECAY: no longer HALL
        _ui.GoTo(PageKeys.Fx);
        Assert.Equal(-1, fx.Preset);
        Turn(2, -1);                                                 // left from CUSTOM: the last preset
        Assert.Equal(FxPresets.For(FxChain.Reverb).Count - 1, fx.Preset);
    }

    [Fact]
    public void Fx_EveryEffectHasAPage_AndTremoloRateClickSyncs()
    {
        foreach (string name in FxChain.Names) Assert.True(_ui.GoTo(name), name);
        _ui.GoTo("TREMOLO");
        Assert.Equal(["RATE", "SHAPE", "WIDTH", "DEPTH"], _panel.Labels[..4]);
        Click(0);
        Assert.Equal(1f, _engine.Last(ParamId.TremoloSync));
        Turn(0, 1);
        Assert.NotNull(_engine.Last(ParamId.TremoloDivision));
    }

    [Fact]
    public void PageKnob_WalksOnlyTheMainPages()
    {
        var titles = new List<string> { _ui.CurrentPage.Title };
        for (int i = 0; i < 30; i++)
        {
            Turn(Panel.PageEncoder, 1);
            if (titles[^1] != _ui.CurrentPage.Title) titles.Add(_ui.CurrentPage.Title);
        }
        Assert.Equal(
            [PageKeys.Patch, PageKeys.Osc, PageKeys.Mixer, PageKeys.Filter, PageKeys.AmpEnv, PageKeys.Matrix,
             PageKeys.Voice, PageKeys.Arp, PageKeys.Fx],
            titles);
    }

    [Fact]
    public void PageKnob_FromADetailPage_MovesFromItsParent()
    {
        _ui.GoTo(PageKeys.Reverb);
        Turn(Panel.PageEncoder, -1);
        Assert.Equal(PageKeys.Arp, _ui.CurrentPage.Title); // the page before FX
    }

    [Fact]
    public void LfoOverview_SelectEditsThatLfo_EditOpensIt()
    {
        _ui.GoTo(PageKeys.Lfos);
        Turn(0, 1);                                   // LFO 2
        Turn(2, -8);                                  // its RATE
        Assert.NotNull(_engine.Last(ParamId.Lfo2Rate));
        var lfo1Rates = _engine.Sent.Where(c => c.Type == EngineCommandType.SetParam && c.Param == ParamId.Lfo1Rate).Select(c => c.Value).Distinct();
        Assert.Single(lfo1Rates); // LFO 1 still at its startup value
        Click(3);
        Assert.Equal(PageKeys.Lfo(1), _ui.CurrentPage.Title);
        Assert.Equal(PageKeys.Lfos, _ui.CurrentPage.Parent);
        Click(Panel.PageEncoder);
        Assert.Equal(PageKeys.Lfos, _ui.CurrentPage.Title);
    }

    [Fact]
    public void LfoOverview_ShowsWhichLfosAreRouted()
    {
        // The matrix pre-wires LFO routes at zero amount: nothing is active yet.
        Assert.All(new[] { 0, 1, 2 }, l => Assert.False(LfoOverviewPage.IsRouted(_ui.Matrix, l)));
        Assert.Equal("NOT ROUTED", _ui.Matrix.DescribeRoutes(ModSource.Lfo1));

        _ui.GoTo(PageKeys.Matrix); // the matrix is MOD's second bank: SLOT 5, SOURCE 6, DEST 7, AMOUNT 8
        Turn(4, 1);               // slot 2: LFO 1 → PITCH
        Turn(7, 10);              // amount +20% (2% per detent)
        Assert.True(LfoOverviewPage.IsRouted(_ui.Matrix, 0));
        Assert.False(LfoOverviewPage.IsRouted(_ui.Matrix, 1));
        Assert.Equal("> PITCH +20", _ui.Matrix.DescribeRoutes(ModSource.Lfo1));

        Turn(4, 2);               // slot 4: LFO 2 → LEVEL
        Turn(7, 5);
        Turn(4, -3);              // slot 1: MENV → CUTOFF; repoint it at LFO 1 too
        Turn(5, -3);              // SOURCE back from MENV to LFO1
        Turn(7, 3);
        Assert.Equal("> 2 ROUTES", _ui.Matrix.DescribeRoutes(ModSource.Lfo1));
    }

    [Fact]
    public void Mixer_LevelsOpenTheirSources()
    {
        _ui.GoTo(PageKeys.Mixer);
        Click(2);
        Assert.Equal(PageKeys.Osc23, _ui.CurrentPage.Title);
        Turn(4, 1);                                  // knob 5: OSC 3's wave
        Assert.Equal(PageKeys.Osc23, _ui.CurrentPage.Title);
        Click(Panel.PageEncoder);
        Click(0);
        Assert.Equal(PageKeys.Osc, _ui.CurrentPage.Title);
        Click(2);                                    // OSC 1's LEVEL leads back to the mixer
        Assert.Equal(PageKeys.Mixer, _ui.CurrentPage.Title);
    }

    [Fact]
    public void PageKnobClick_WithNoHistory_GoesHome()
    {
        Turn(Panel.PageEncoder, 5);
        Assert.NotEqual(PageKeys.Patch, _ui.CurrentPage.Title);
        Click(Panel.PageEncoder);
        Assert.Equal(PageKeys.Patch, _ui.CurrentPage.Title); // the synth's first page
        Click(Panel.PageEncoder);
        Assert.Equal(PageKeys.Menu, _ui.CurrentPage.Title);  // and from there, the main menu
    }

    [Fact]
    public void PageKnob_TurnWhileHeld_IsNotAClick()
    {
        _ui.GoTo(PageKeys.Arp);
        _ui.HandleEvent(ControlEvent.Push(Panel.PageEncoder, true));
        Turn(Panel.PageEncoder, 1);
        _ui.HandleEvent(ControlEvent.Push(Panel.PageEncoder, false));
        Assert.Equal(PageKeys.Fx, _ui.CurrentPage.Title); // turned one page, didn't go back
    }

    [Fact]
    public void HoldAndTurn_IsFine()
    {
        _ui.GoTo(PageKeys.Filter);
        Turn(1, -1); // coarse: 4 steps of 240 down from 20 kHz
        float coarse = _engine.Last(ParamId.FilterCutoff)!.Value;

        _ui.HandleEvent(ControlEvent.Push(1, true));
        Turn(1, -1); // fine: 1 step
        _ui.HandleEvent(ControlEvent.Push(1, false));
        float fine = _engine.Last(ParamId.FilterCutoff)!.Value;

        float coarseRatio = 20000f / coarse, fineRatio = coarse / fine;
        Assert.InRange(coarseRatio / MathF.Pow(fineRatio, 4), 0.98f, 1.02f); // one coarse step = four fine
        Assert.Equal(PageKeys.Filter, _ui.CurrentPage.Title); // turning while held is not a click
    }

    [Fact]
    public void Model_SwapsOsc1InPlace_AndFmPagesCycle()
    {
        StartOnOsc();
        Assert.IsType<AnalogPage>(_ui.CurrentPage);
        Turn(0, 2); // MODEL → FM: still OSC 1, now the FM page
        Assert.IsType<FmOscPage>(_ui.CurrentPage);
        Assert.Equal("ALGO", _panel.Labels[4]);
        Assert.True(_ui.Session.Undo()); // undo brings the analog page back, still on OSC 1
        Assert.IsType<AnalogPage>(_ui.CurrentPage);
        Turn(0, 2);
        Click(4); // ALGO → FM OPS, then FM OPS ↔ FM ENV
        Assert.Equal(PageKeys.FmOps, _ui.CurrentPage.Title);
        Click(6); // LEVEL 3, on the second bank
        Assert.Equal(PageKeys.FmEnv, _ui.CurrentPage.Title);
        Click(2);
        Assert.Equal(PageKeys.FmOps, _ui.CurrentPage.Title);
    }

    [Fact]
    public void Matrix_SourceAndDestClicksJumpToTheirPages()
    {
        _ui.GoTo(PageKeys.Matrix);  // slot 1: MENV → CUTOFF, on the second bank
        Assert.Equal("SOURCE", _panel.Labels[5]);
        Click(5);
        Assert.Equal(PageKeys.Filter, _ui.CurrentPage.Title); // the mod envelope lives on FILTER
        Click(Panel.PageEncoder);
        Turn(6, 1);                 // DEST → the next destination
        Assert.Equal(PageKeys.Matrix, _ui.CurrentPage.Title);
        float slot1 = _ui.Matrix.Amounts[0].Value, slot2 = _ui.Matrix.Amounts[1].Value;
        Turn(4, 1);                 // SLOT 2: the knobs follow
        Turn(7, 10);                // its AMOUNT
        Assert.NotEqual(slot2, _ui.Matrix.Amounts[1].Value);
        Assert.Equal(_ui.Matrix.Amounts[1].Value, _engine.Last(ModMatrix.AmountParam(1)));
        Assert.Equal(slot1, _ui.Matrix.Amounts[0].Value);
    }

    [Fact]
    public void JumpToHiddenPage_IsRefused()
    {
        Assert.False(_ui.GoTo(PageKeys.FmOps)); // model is analog
        Assert.Equal(PageKeys.Patch, _ui.CurrentPage.Title);
    }
}
