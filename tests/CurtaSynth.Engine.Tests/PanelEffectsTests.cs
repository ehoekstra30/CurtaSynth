using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using CurtaSynth.Ui.Create;

namespace CurtaSynth.Engine.Tests;

/// <summary>Knob and button sounds (engine side).</summary>
public class PanelClickTests
{
    private const int Rate = 48000;

    private static float[] RenderLeft(SynthEngine engine, int frames)
    {
        var stereo = new float[256 * 2];
        var left = new float[frames];
        for (int done = 0; done < frames; done += 256)
        {
            int n = Math.Min(256, frames - done);
            engine.Render(stereo.AsSpan(0, n * 2), 2);
            for (int i = 0; i < n; i++) left[done + i] = stereo[i * 2];
        }
        return left;
    }

    private static float Peak(ReadOnlySpan<float> x)
    {
        float peak = 0;
        foreach (float v in x) peak = MathF.Max(peak, MathF.Abs(v));
        return peak;
    }

    [Theory]
    [InlineData(PanelSound.Detent)]
    [InlineData(PanelSound.Press)]
    [InlineData(PanelSound.Release)]
    public void Click_IsAShortQuietBurst(PanelSound sound)
    {
        var engine = new SynthEngine(Rate);
        Assert.Equal(0f, Peak(RenderLeft(engine, 1024))); // nothing asked for: silence

        engine.Click(sound);
        float[] audio = RenderLeft(engine, Rate / 10);
        float peak = Peak(audio);
        Assert.InRange(peak, 0.01f, 0.25f);                                  // audible, well below full scale
        Assert.True(Peak(audio.AsSpan(Rate * 30 / 1000)) < peak * 0.01f);    // gone within 30 ms
    }

    [Fact]
    public void Press_IsFirmerThanADetent()
    {
        float Energy(PanelSound sound)
        {
            var engine = new SynthEngine(Rate);
            engine.Click(sound);
            return RenderLeft(engine, Rate / 20).Sum(v => v * v);
        }
        Assert.True(Energy(PanelSound.Press) > 2 * Energy(PanelSound.Detent));
    }

    [Fact]
    public void FastDetents_MergeIntoFewerTicks()
    {
        // 40 detents in one 5 ms block start one tick, not a pile-up.
        var engine = new SynthEngine(Rate);
        engine.Click(PanelSound.Detent);
        float single = Peak(RenderLeft(engine, Rate / 10));
        var busy = new SynthEngine(Rate);
        for (int i = 0; i < 40; i++) busy.Click(PanelSound.Detent);
        Assert.InRange(Peak(RenderLeft(busy, Rate / 10)), single * 0.5f, single * 1.5f);
    }
}

/// <summary>Panel sounds, the screen wipe and the VHS filter from the UI side, and their SETTINGS switches.</summary>
public sealed class PanelEffectsUiTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("curtasynth-panelfx-").FullName;
    private readonly FakeEngine _engine = new();
    private readonly UiRoot _ui;

    public PanelEffectsUiTests() => _ui = new UiRoot(_engine, new FakePanel(), ContentLibrary.Load(_root), startInMenu: true);

    public void Dispose() => TempDirs.Delete(_root);

    private void Click(int encoder)
    {
        _ui.HandleEvent(ControlEvent.Push(encoder, true));
        _ui.HandleEvent(ControlEvent.Push(encoder, false));
    }

    private void Frames(Framebuffer main, Framebuffer side, double seconds)
    {
        for (int i = 0; i < (int)(seconds * 60); i++)
        {
            _ui.Update(1 / 60.0);
            _ui.Render(main, side);
        }
    }

    [Fact]
    public void Knobs_Tick_PushesAndButtons_Click()
    {
        _ui.HandleEvent(ControlEvent.Turn(Panel.PageEncoder, 1));
        _ui.HandleEvent(ControlEvent.Turn(5, -2));
        Click(1);
        _ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.OctaveUp, true));
        _ui.HandleEvent(ControlEvent.NoteEvent(60, true)); // notes are music, not panel noise
        Assert.Equal([PanelSound.Detent, PanelSound.Detent, PanelSound.Press, PanelSound.Release, PanelSound.Press], _engine.Clicks);
    }

    [Fact]
    public void Settings_SwitchEffects_AndRememberThem()
    {
        // Out of the box: wipe and clicks on, the VHS noise off.
        Assert.True(_ui.Settings.ScreenWipe && _ui.Settings.PanelClicks);
        Assert.False(_ui.Settings.ScreenNoise);
        Assert.True(_ui.GoTo(PageKeys.System));
        Click(1);                                                   // VHS: click flips it on
        _ui.HandleEvent(ControlEvent.Turn(2, -1));                  // WIPE: turning works too
        Click(3);                                                   // CLICKS
        Assert.True(_ui.Settings.ScreenNoise);
        Assert.False(_ui.Settings.ScreenWipe || _ui.Settings.PanelClicks);

        _engine.Clicks.Clear();
        _ui.HandleEvent(ControlEvent.Turn(0, 1));
        Click(0);
        Assert.Empty(_engine.Clicks);

        var fresh = new UiRoot(new FakeEngine(), new FakePanel(), ContentLibrary.Load(_root)); // settings.json
        Assert.True(fresh.Settings.ScreenNoise);
        Assert.False(fresh.Settings.ScreenWipe || fresh.Settings.PanelClicks);
    }

    [Fact]
    public void Colour_StartsAmber_StepsThroughTheThemes_ReachesBothScreens_AndIsRemembered()
    {
        var main = new Framebuffer();
        var side = new Framebuffer();
        _ui.Render(main, side);
        Assert.Same(ScreenThemes.Amber, main.Theme);

        Assert.True(_ui.GoTo(PageKeys.System));
        Click(5);                                                   // COLOUR: click steps to the next
        Assert.Equal("GREEN", _ui.Settings.ScreenTheme);
        _ui.HandleEvent(ControlEvent.Turn(5, 3));                   // turning works too
        Assert.Equal("PLASMA", _ui.Settings.ScreenTheme);
        _ui.Render(main, side);
        Assert.Equal("PLASMA", main.Theme.Name);
        Assert.Same(main.Theme, side.Theme);

        for (int i = 0; i < 2; i++) Click(5);                       // LCD, then round to AMBER
        Assert.Equal("AMBER", _ui.Settings.ScreenTheme);
        Click(5);
        var fresh = new UiRoot(new FakeEngine(), new FakePanel(), ContentLibrary.Load(_root)); // settings.json
        Assert.Equal("GREEN", fresh.Settings.ScreenTheme);
        Assert.Same(ScreenThemes.Amber, ScreenThemes.Find("NO SUCH THEME"));
    }

    [Fact]
    public void PlainScreens_ShowExactlyWhatThePagesDraw_AndVhsDirtiesThemLightly()
    {
        _ui.Settings.ScreenNoise = false;
        _ui.Settings.ScreenWipe = false;
        var clean = new Framebuffer();
        var cleanSide = new Framebuffer();
        _ui.GoTo(PageKeys.System); // a page whose picture holds still
        Frames(clean, cleanSide, 0.2);

        _ui.Settings.ScreenNoise = true;
        var noisy = new Framebuffer();
        var noisySide = new Framebuffer();
        _ui.Render(noisy, noisySide);
        int changed = clean.Pixels.Zip(noisy.Pixels).Count(p => p.First != p.Second);
        Assert.InRange(changed, clean.Pixels.Length / 50, clean.Pixels.Length / 4); // grain all over, still readable

        _ui.Settings.ScreenNoise = false;
        _ui.Render(noisy, noisySide);
        Assert.Equal(clean.Pixels, noisy.Pixels);
        Assert.Equal(cleanSide.Pixels, noisySide.Pixels);
    }

    [Fact]
    public void PageChange_FastForwards_ThenSettles()
    {
        _ui.Settings.ScreenNoise = false;
        var main = new Framebuffer();
        var side = new Framebuffer();
        Frames(main, side, 0.5);                              // the menu, settled
        byte[] menu = (byte[])main.Pixels.Clone();

        _ui.GoTo(PageKeys.System);
        _ui.Update(ScreenFx.WipeSeconds / 10);
        _ui.Render(main, side);
        // Early on: still the old page, but torn up by the fast forward.
        int differs = menu.Zip(main.Pixels).Count(p => p.First != p.Second);
        Assert.InRange(differs, main.Pixels.Length / 20, main.Pixels.Length);

        Frames(main, side, ScreenFx.WipeSeconds + 0.05);
        var direct = new Framebuffer();
        var directSide = new Framebuffer();
        _ui.Settings.ScreenWipe = false;
        _ui.Render(direct, directSide);
        Assert.Equal(direct.Pixels, main.Pixels);             // done: nothing of it left
        Assert.Equal(directSide.Pixels, side.Pixels);
    }

    [Fact]
    public void QuickPageTurns_DoNotPileNoiseOnNoise()
    {
        _ui.Settings.ScreenNoise = false;
        var main = new Framebuffer();
        var side = new Framebuffer();
        _ui.Enter(Workflow.Synth);
        Frames(main, side, 0.5);
        for (int turn = 0; turn < 12; turn++)                 // a fast spin of the page knob
        {
            _ui.HandleEvent(ControlEvent.Turn(Panel.PageEncoder, turn < 6 ? 1 : -1));
            _ui.Update(1 / 60.0);
            _ui.Render(main, side);
        }
        // Each change starts again from a clean page: static covers the bars, not the whole screen.
        Assert.True(main.Pixels.Count(p => p > 0) < main.Pixels.Length / 2);
    }

    [Fact]
    public void AtRest_TheGrainIsEven_NoBands()
    {
        var main = new Framebuffer();
        var side = new Framebuffer();
        _ui.GoTo(PageKeys.System);
        _ui.Settings.ScreenNoise = false;
        Frames(main, side, 0.5);
        byte[] clean = (byte[])main.Pixels.Clone();
        _ui.Settings.ScreenNoise = true;
        for (int frame = 0; frame < 8 * 60; frame++)          // 8 s of frames: no band ever rolls through
        {
            _ui.Update(1 / 60.0);
            _ui.Render(main, side);
            for (int y = 0; y < main.Height; y++)
            {
                // On bare background (nothing drawn within 3 dots), the grain stays dim and sparse.
                int added = 0;
                for (int x = 3; x < main.Width - 3; x++)
                {
                    bool bare = true;
                    for (int dx = -3; dx <= 3 && bare; dx++) bare = clean[y * main.Width + x + dx] == 0;
                    if (bare && main.Pixels[y * main.Width + x] > 3) added++;
                }
                Assert.True(added < main.Width / 10, $"row {y}, frame {frame}: {added} bright noise dots");
            }
        }
    }

    [Fact]
    public void Menu_SecondScreen_IsASplash_WithAmp()
    {
        var main = new Framebuffer();
        var side = new Framebuffer();
        _ui.Settings.ScreenNoise = false;
        _ui.Update(1 / 60.0);
        _ui.Render(main, side);
        Assert.Contains(side.Pixels.AsSpan(UiRoot.SideBodyTop * side.Width, 60 * side.Width).ToArray(), p => p > 0); // the cube
        Click(3);
        Assert.Equal(Workflow.Amp, _ui.CurrentWorkflow);
        Assert.Equal(PageKeys.Amp, _ui.CurrentPage.Title);
    }

    [Fact]
    public void PatchName_ShowsTopRightOfTheScope_OnEveryPage()
    {
        var main = new Framebuffer();
        var side = new Framebuffer();
        _ui.Settings.ScreenNoise = false;
        _ui.Settings.ScreenWipe = false;
        foreach (Workflow w in new[] { Workflow.Menu, Workflow.Synth, Workflow.Create, Workflow.Amp })
        {
            _ui.Enter(w);
            _ui.Update(1 / 60.0);
            _ui.Render(main, side);
            var expected = new Framebuffer();
            DotFont.DrawRight(expected, side.Width - 4, UiRoot.ScopeTop + 3, _ui.Session.Name, 9);
            for (int i = 0; i < expected.Pixels.Length; i++)
                if (expected.Pixels[i] > 0) Assert.Equal(9, side.Pixels[i]);
        }
    }
}
