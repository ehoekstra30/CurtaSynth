using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Create;
using CurtaSynth.Ui.Groove;
using CurtaSynth.Ui.Pages;
using CurtaSynth.Ui.Params;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui;

/// <summary>
/// Top of the UI: owns the pages, routes input, draws the shared chrome, and navigates.
/// Pages are grouped into workflows (menu, library, synth, create, amp, groove, settings). The page encoder
/// turns through the current workflow's pages; clicking it goes back along the jump history,
/// to the workflow's first page, and from there to the main menu. MENU goes there directly.
/// </summary>
public sealed class UiRoot : INavigator
{
    public const int HeaderHeight = 14;

    /// <summary>Second screen: the always-on scope band under the header.</summary>
    public const int ScopeTop = HeaderHeight + 1, ScopeHeight = 72;

    /// <summary>Second screen: where the current page's own area starts (below the scope band).</summary>
    public const int SideBodyTop = ScopeTop + ScopeHeight + 2;
    private const int MaxHistory = 16;

    private readonly IPanelFeedback _panel;
    private readonly List<Page> _pages = [];
    private readonly Dictionary<Page, Workflow> _workflowOf = [];
    private Workflow _workflow;
    private readonly List<Page> _visible = [];
    private readonly List<Page> _history = [];
    private Page _current;
    private bool _clearPending = true;
    private bool _pageKnobHeld, _pageKnobTurned;
    private readonly IMidiStatus? _midi;
    private int? _lastMidiNote;

    /// <param name="build">Build stamp shown on the SYSTEM page (e.g. "nightly+1a2b3c4").</param>
    /// <param name="startInMenu">Start on the main menu (the app) rather than in the synth (tests, tools).</param>
    public UiRoot(IEngineLink engine, IPanelFeedback panel, ContentLibrary content, IOfflineRenderer? renderer = null,
        IMidiStatus? midi = null, string? build = null, bool startInMenu = false, string? audioProblem = null,
        IProjectHost? project = null, IGrooveHost? groove = null)
    {
        _panel = panel;
        _midi = midi;
        Notes = new NoteInput(engine);
        Osc = new OscControls(content);
        var ampEnv = EnvelopeControls.Amp();
        var modEnv = EnvelopeControls.Mod();
        var filter = new FilterControls();
        LfoControls[] lfos = [.. Enumerable.Range(0, ModMatrix.LfoCount).Select(i => new LfoControls(i))];
        var matrix = Matrix = new MatrixControls();
        var voice = new VoiceControls();
        var output = new OutputControls();
        var clock = new ClockControls();

        // Everything a macro may push: every engine parameter except the macros themselves.
        ParamControl[] assignable =
            [.. Osc.All, .. ampEnv.All, .. modEnv.All, .. filter.All, .. lfos.SelectMany(l => l.All), .. matrix.All, .. voice.All, .. output.All, .. clock.All];
        var macros = Macros = new MacroControls(assignable);

        var registry = new PatchRegistry([.. assignable, output.Chain, .. macros.All], content);
        registry.StoreByName(ParamId.FxChain, FxChain.Describe, FxChain.Parse);
        foreach (ParamControl target in macros.Targets)
            registry.StoreByName(target.Param!.Value, macros.TargetName, macros.TargetIndex);
        Session = new PatchSession(registry, new PatchLibrary(content.Root, FactoryPatches.All, FactoryPatches.BankOf, FactoryPatches.Banks), engine);
        Session.Applied += OnPatchApplied;
        var settings = Settings = SystemSettings.Load(content.Root);
        Project = new ProjectSession(project, content, registry, Session.Library);
        Groove = new GrooveSession(groove, content, registry, Session.Library);
        Notes.Route = () => _workflow switch
        {
            Workflow.Create => Project.KeyboardTarget(),
            Workflow.Groove => Groove.KeyboardTarget(),
            _ => null,
        };
        if (midi is not null && groove is not null)
            midi.NoteRoute = c => // on the MIDI thread; only asked for a note-off if it took the note-on
            {
                if (c.Type == EngineCommandType.NoteOn && !Volatile.Read(ref _midiToGroove)) return false;
                Groove.MidiNote(c);
                return true;
            };
        Session.Intercept = macros.TryLearn; // macro LEARN claims the next knob turned anywhere
        macros.Learned += m => GoTo(PageKeys.MacroEdit(m));
        _engine = engine;
        _scope = new ScopeView(() => _workflow == Workflow.Groove && groove is not null ? groove.Monitor.Scope : engine.Scope, engine.SampleRate, Notes, () => Osc.Pitch.Value);
        var namePage = NamePage.Create(engine);

        Add(Workflow.Menu, [MenuPage.Create(engine, midi, audioProblem)]);
        Add(Workflow.Amp, [new ComingSoonPage(engine, PageKeys.Amp, "GUITAR AND BASS IN - COMING SOON")]);
        if (content.Library is { } library)
        {
            var browser = Browser = new LibraryBrowser(library, engine, Osc, Session, settings, content.Root);
            TagsPage? tags = null;
            var newTag = TextEntryPage.Create(engine, PageKeys.NewTag, PageKeys.Tags, alwaysVisible: false, 16, "NAME THE NEW TAG",
                done: name => { tags!.AddNewTag(name); Back(); });
            tags = TagsPage.Create(engine, browser, newTag);
            // FIND filters by name and/or tag; the result shows on BROWSE.
            var tagFilter = _findTag = ParamControl.Choice("TAG", null, library.AllTags.Count + 1, 0,
                i => i == 0 ? ("ANY", "TAG") : ("TAG", (library.AllTags.ElementAtOrDefault(i - 1) ?? "") is var t && t.Length > 12 ? t[..12] : library.AllTags.ElementAtOrDefault(i - 1) ?? ""));
            var find = _findPage = TextEntryPage.Create(engine, PageKeys.Find, null, alwaysVisible: true, 16, "FIND BY NAME AND / OR TAG",
                done: _ => GoTo(PageKeys.Browse), changed: browser.ShowFind, doneLabel: "SHOW",
                extra: tagFilter, extraChanged: c => browser.SetTag(c.Index == 0 ? null : library.AllTags.ElementAtOrDefault(c.Index - 1)));
            Add(Workflow.Library, [BrowsePage.Create(engine, browser), tags, newTag, find]);
        }
        else
        {
            Add(Workflow.Library, [new ComingSoonPage(engine, PageKeys.Library, "NO CONTENT FOLDER")]);
        }
        // CREATE: the scene overview first, then the selected layer's pages, then the whole project.
        var projectName = TextEntryPage.Create(engine, CreateKeys.ProjectName, CreateKeys.Project, alwaysVisible: false, 16, "NAME THE SCENE",
            done: name => { Project.Save(name); Back(); }, doneLabel: "SAVE");
        Add(Workflow.Create,
        [
            TrackPage.Create(engine, Project),
            LayerPage.Create(engine, Project),
            MotionPage.Create(engine, Project),
            ScatterPage.Create(engine, Project),
            SeqPage.Create(engine, Project),
            WanderPage.Create(engine, Project),
            LivePage.Create(engine, Project),
            ProjectSettingsPage.Create(engine, Project, projectName),
            projectName,
        ]);
        // GROOVE: the overview, then the selected track's pages in signal-flow order, then the pattern and the whole groove.
        var grooveName = TextEntryPage.Create(engine, GrooveKeys.Name, GrooveKeys.File, alwaysVisible: false, 16, "NAME THE GROOVE",
            done: name => { Groove.Save(name); Back(); }, doneLabel: "SAVE");
        Add(Workflow.Groove,
        [
            GrooveMainPage.Create(engine, Groove),
            GrooveTrigPage.Create(engine, Groove),
            GrooveMachinePage.Create(engine, Groove),
            new GrooveSourcePage(engine, Groove),
            GrooveFilterPage.Create(engine, Groove),
            GrooveAmpPage.Create(engine, Groove),
            GrooveLfoPage.Create(engine, Groove),
            GroovePatternPage.Create(engine, Groove),
            GrooveChainPage.Create(engine, Groove),
            GrooveMixPage.Create(engine, Groove),
            GrooveFilePage.Create(engine, Groove, grooveName),
            grooveName,
        ]);
        Add(Workflow.Settings,
        [
            SystemPage.Create(engine, midi, settings, content.Root, build, audioProblem),
        ]);

        // Synth, in signal-flow order. The page encoder walks the main pages; detail pages (Parent
        // set) open from their parent. Model pages are hidden unless their model is selected.
        Add(Workflow.Synth,
        [
            PatchPage.Create(engine, Session, namePage, content, renderer),
            namePage,
            // OSC 1: one page per model, only the selected model's is visible.
            new AnalogPage(engine, Osc),
            new WavetablePage(engine, Osc),
            new FmOscPage(engine, Osc),
            .. GrainPage.All(engine, Osc),
            new SamplerPage(engine, Osc),
            .. FmPage.All(engine, Osc),
            new MixerPage(engine, Osc),
            new OscPage(engine, Osc),
            new FilterPage(engine, filter, modEnv),
            EnvelopePage.Amp(engine, ampEnv, macros),
            EnvelopePage.AmpShape(engine, ampEnv),
            LfoOverviewPage.Create(engine, lfos, matrix),
            .. lfos.Select(l => new LfoPage(engine, l, matrix)),
            .. Enumerable.Range(0, MacroControls.Count).Select(m => MacroEditPage.Create(engine, macros, m)),
            new VoicePage(engine, voice, output),
            new ArpPage(engine, clock),
            FxPage.Create(engine, output),
            .. Enumerable.Range(0, FxChain.Count).Select(fx => new FxEffectPage(engine, output, clock, fx)),
            .. new[] { FxChain.Delay, FxChain.Reverb }.Select(fx => new FxEffectPage(engine, output, clock, fx, more: true)),
        ]);
        foreach (Page p in _pages)
        {
            p.Navigator = this;
            p.Session = Session;
        }
        _workflow = startInMenu ? Workflow.Menu : Workflow.Synth;
        _current = _pages.First(p => _workflowOf[p] == _workflow);
        RefreshVisible();
        EnterCurrentPage();
    }

    private void Add(Workflow workflow, IEnumerable<Page> pages)
    {
        foreach (Page p in pages)
        {
            _pages.Add(p);
            _workflowOf[p] = workflow;
        }
    }

    public Workflow CurrentWorkflow => _workflow;

    /// <summary>Enters a workflow at its first page (main menu choices).</summary>
    public void Enter(Workflow workflow)
    {
        _history.Clear();
        if (workflow == Workflow.Library)
        {
            // A fresh visit starts with plain folder browsing, not the last search or tag filter.
            Browser?.ClearFilters();
            _findPage?.Begin("");
            if (_findTag is not null && Browser is not null)
            {
                _findTag.SetChoiceCount(Browser.Library.AllTags.Count + 1); // tags may have been added
                _findTag.SetIndex(0);
            }
        }
        Show(_pages.First(p => _workflowOf[p] == workflow && p.IsVisible && p.Parent is null));
    }

    public PatchSession Session { get; }

    /// <summary>Machine settings (settings.json): MIDI channel, tuning, screen effects, panel sounds.</summary>
    public SystemSettings Settings { get; }

    /// <summary>The open CREATE project.</summary>
    public ProjectSession Project { get; }

    /// <summary>The open groove.</summary>
    public GrooveSession Groove { get; }

    private bool _midiToGroove;       // read on the MIDI thread
    private bool _playsGroove;        // what PLAY starts outside CREATE and GROOVE: the one used last

    /// <summary>The whole patch changed (load, undo, A/B): pages may appear or vanish and every ring may move.</summary>
    private void OnPatchApplied()
    {
        Macros.Apply(_engine); // the targets' offsets follow the newly loaded macro settings
        Osc.Content.Samples.Request((int)Osc.GrSource.Value);
        Osc.Content.Samples.Request((int)Osc.SmpSource.Value); // a sampler patch is playable without visiting its page
        RefreshVisible();
        EnterCurrentPage();
    }

    public Page CurrentPage => _current;

    /// <summary>Note playing is global: it works the same on every page.</summary>
    public NoteInput Notes { get; }

    public OscControls Osc { get; }

    public MatrixControls Matrix { get; }

    public MacroControls Macros { get; }

    /// <summary>The sample library's browsing state; null without a content folder.</summary>
    public LibraryBrowser? Browser { get; private set; }

    private TextEntryPage? _findPage;
    private ParamControl? _findTag;

    private readonly IEngineLink _engine;
    private readonly ScopeView _scope;

    // Pages draw here (keeping their phosphor trails); ScreenFx copies the result to the glass.
    private Framebuffer? _mainDrawing, _sideDrawing;
    private readonly ScreenFx _fx = new();

    /// <summary>Whether the current page wants typed text (the host should stop treating keys as notes).</summary>
    public bool AcceptsText => _current.AcceptsText;

    public void HandleEvent(in ControlEvent e)
    {
        PlayPanelSound(e);
        if (e.Kind == ControlKind.Note)
        {
            Notes.Handle(e);
            if (e.Pressed && _current is INoteEntry entry) entry.NoteEntered(Math.Clamp(e.Index + Notes.Octave * 12, 0, 127));
            return;
        }
        if (e.Index == Panel.PageEncoder && !_current.OwnsPageEncoder &&
            e.Kind is ControlKind.EncoderTurn or ControlKind.EncoderPush)
        {
            HandlePageKnob(e);
            return;
        }
        if (e.Kind == ControlKind.Pad)
        {
            if (_workflow == Workflow.Groove || !e.Pressed) Groove.HandlePad(e.Index, e.Pressed, (e.Modifiers & ControlModifiers.Shift) != 0);
            return;
        }
        if (e is { Kind: ControlKind.Button, Pressed: true })
        {
            if (_workflow == Workflow.Groove && Groove.HandleButton((PanelButton)e.Index, (e.Modifiers & ControlModifiers.Shift) != 0))
            {
                _playsGroove = true;
                return;
            }
            switch ((PanelButton)e.Index)
            {
                case PanelButton.Menu: Macros.CancelLearn(); Enter(Workflow.Menu); return;
                case PanelButton.OctaveDown: Notes.ShiftOctave(-1); return;
                case PanelButton.OctaveUp: Notes.ShiftOctave(+1); return;
                case PanelButton.Play: TogglePlay(); return; // the transport works from anywhere
            }
        }

        _current.HandleEvent(e, _panel);
        RefreshVisible(); // e.g. MODEL changed: the page list (and the page knob's ring) changes with it
    }

    /// <summary>
    /// PLAY outside GROOVE (which handles its own). In CREATE it's the scene's. Elsewhere it stops
    /// whatever is playing, or starts what was used last.
    /// </summary>
    private void TogglePlay()
    {
        if (_workflow != Workflow.Create)
        {
            if (Groove.IsPlaying || Project.IsPlaying)
            {
                if (Groove.IsPlaying) Groove.TogglePlay();
                if (Project.IsPlaying) Project.TogglePlay();
                return;
            }
            if (_playsGroove)
            {
                Groove.TogglePlay();
                return;
            }
        }
        _playsGroove = false;
        Project.TogglePlay();
    }

    /// <summary>The pads and the buttons' lights: GROOVE's own, or the same everywhere else.</summary>
    private void ShowPanel()
    {
        if (_workflow == Workflow.Groove)
        {
            Groove.ShowPanel(_panel);
            return;
        }
        _panel.SetPadsActive(false);
        foreach (PanelButton b in (ReadOnlySpan<PanelButton>)[PanelButton.Record, PanelButton.Track, PanelButton.Pattern, PanelButton.Keys])
            _panel.SetButton(b, false, "");
        _panel.SetButton(PanelButton.OctaveDown, false, "OCT -");
        _panel.SetButton(PanelButton.OctaveUp, false, "OCT +");
        bool playing = Project.IsPlaying || Groove.IsPlaying;
        _panel.SetButton(PanelButton.Play, playing, playing ? "STOP" : "PLAY");
    }

    public void Update(double dt)
    {
        Browser?.Update(); // start previews whose files have finished decoding
        Project.Update();  // finished sample decodes and exports
        Groove.Update(dt); // the same, plus the playing pattern and recorded notes
        ShowPanel();
        // MIDI notes skip the UI on their way to the engine; pick them up for the displays.
        if (_midi?.LastNote is int note && note != _lastMidiNote)
        {
            _lastMidiNote = note;
            Notes.Observe(note);
        }
        _current.Update(dt);
        _fx.Noise = Settings.ScreenNoise;
        _fx.Wipe = Settings.ScreenWipe;
        _fx.Update(dt);
    }

    /// <summary>The panel's own sounds: detents for knob turns, clicks for pushes and buttons (SETTINGS can mute them).</summary>
    private void PlayPanelSound(in ControlEvent e)
    {
        if (!Settings.PanelClicks) return;
        switch (e.Kind)
        {
            case ControlKind.EncoderTurn: _engine.Click(PanelSound.Detent); break;
            case ControlKind.EncoderPush or ControlKind.Button: _engine.Click(e.Pressed ? PanelSound.Press : PanelSound.Release); break;
        }
    }

    /// <summary>
    /// Draws both screens. The main screen shows the page title and body; the second screen
    /// shows the status line, the scope band, and the page's second-screen area. Pages draw into
    /// UiRoot's own buffers; <see cref="ScreenFx"/> copies them to the glass (wipe, VHS noise).
    /// </summary>
    /// <param name="glass">The main screen.</param>
    /// <param name="sideGlass">The second screen, or null to draw only the main one (tests, tools).</param>
    public void Render(Framebuffer glass, Framebuffer? sideGlass = null)
    {
        Framebuffer fb = DrawingFor(ref _mainDrawing, glass);
        Framebuffer? side = sideGlass is null ? null : DrawingFor(ref _sideDrawing, sideGlass);
        // Pages fade rather than clear their body (phosphor trails), so clear once when switching.
        if (_clearPending)
        {
            _fx.Wipe = Settings.ScreenWipe;
            _fx.StartWipe(fb, side); // from the clean picture of the page being left
            fb.Clear();
            side?.Clear();
            _clearPending = false;
        }
        DrawScreens(fb, side);
        _fx.Noise = Settings.ScreenNoise;
        _fx.Wipe = Settings.ScreenWipe;
        _fx.Present(fb, glass, side, sideGlass);
        ScreenTheme theme = ScreenThemes.Find(Settings.ScreenTheme);
        glass.Theme = theme;
        if (sideGlass is not null) sideGlass.Theme = theme;
    }

    private static Framebuffer DrawingFor(ref Framebuffer? drawing, Framebuffer glass)
    {
        if (drawing is null || drawing.Width != glass.Width || drawing.Height != glass.Height) drawing = new Framebuffer(glass.Width, glass.Height);
        return drawing;
    }

    private void DrawScreens(Framebuffer fb, Framebuffer? side)
    {
        fb.FillRect(0, 0, fb.Width, HeaderHeight, 0);
        DotFont.Draw(fb, 4, 3, _current.Parent is { } parent ? $"{parent} > {_current.Title}" : _current.Title);
        string status = Status(out byte level);
        if (side is null) DotFont.DrawRight(fb, fb.Width - 4, 3, status, level);
        fb.HLine(0, HeaderHeight - 1, fb.Width, 5);
        _current.Render(fb);
        if (side is null) return;

        side.FillRect(0, 0, side.Width, HeaderHeight, 0);
        DotFont.DrawRight(side, side.Width - 4, 3, status, level);
        side.HLine(0, HeaderHeight - 1, side.Width, 5);
        _scope.FixedTimebase = _workflow == Workflow.Groove && !Groove.KeysOn ? 60f : null;
        _scope.Render(side, ScopeTop, ScopeHeight);
        DrawPatchName(side);
        side.HLine(0, SideBodyTop - 2, side.Width, 3);
        _current.RenderSide(side);
    }

    /// <summary>The loaded patch, top right of the scope band: always in view, whatever the page.</summary>
    private void DrawPatchName(Framebuffer side)
    {
        // In CREATE the keys play the selected layer: name what they play, not the live patch.
        string name = _workflow == Workflow.Groove ? $"T{Groove.TrackIndex + 1} {Groove.Track.Title}"
            : _workflow == Workflow.Create && Project.KeysPlayLayer ? $"L{Project.Selected + 1} {Project.Layer.Title}"
            : Session.IsModified ? Session.Name + " *" : Session.Name;
        int width = DotFont.Measure(name);
        side.FillRect(side.Width - width - 8, ScopeTop + 2, width + 6, 10, 0);
        DotFont.DrawRight(side, side.Width - 4, ScopeTop + 3, name, 9);
    }

    /// <summary>The status line: octave (and the layer the keys play), page position, or macro LEARN.</summary>
    private string Status(out byte level)
    {
        level = 6;
        if (Macros.Learning is var (m, slot))
        {
            level = Framebuffer.Max;
            return $"LEARN M{m + 1}.{slot + 1}: TURN A KNOB";
        }
        if (_workflow == Workflow.Groove && Groove.HeldStep >= 0)
        {
            level = Framebuffer.Max;
            return $"LOCK STEP {Groove.HeldStep + 1}  {MainIndex() + 1}/{_visible.Count}";
        }
        string octave = Notes.Octave switch { 0 => "OCT 0", > 0 => $"OCT +{Notes.Octave}", _ => $"OCT {Notes.Octave}" };
        if (_workflow == Workflow.Create && Project.KeysPlayLayer) octave = $"KEYS L{Project.Selected + 1}  {octave}"; // keyboard plays this layer
        return $"{octave}  {MainIndex() + 1}/{_visible.Count}";
    }

    public bool GoTo(string title)
    {
        // Check visibility now, not from the cached list: the caller may have just revealed the page (e.g. NAME).
        Page? target = _pages.Find(p => p.Title == title && p.IsVisible);
        if (target is null) return false;
        RefreshVisible();
        if (target == _current) return true;
        _history.Add(_current);
        if (_history.Count > MaxHistory) _history.RemoveAt(0);
        Show(target);
        return true;
    }

    public void Back()
    {
        while (_history.Count > 0)
        {
            Page previous = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            if (previous.IsVisible && previous != _current)
            {
                Show(previous);
                return;
            }
        }
        // Nothing to go back to: the workflow's first page, and from there the main menu.
        if (_current != _visible[0]) Show(_visible[0]);
        else if (_workflow != Workflow.Menu) Enter(Workflow.Menu);
    }

    private void HandlePageKnob(in ControlEvent e)
    {
        switch (e.Kind)
        {
            case ControlKind.EncoderPush when e.Pressed:
                _pageKnobHeld = true;
                _pageKnobTurned = false;
                break;
            case ControlKind.EncoderPush:
                if (_pageKnobHeld && !_pageKnobTurned)
                {
                    if (Macros.Learning is not null) Macros.CancelLearn(); // back out of LEARN first
                    else Back();
                }
                _pageKnobHeld = false;
                break;
            case ControlKind.EncoderTurn:
                _pageKnobTurned |= _pageKnobHeld;
                SwitchPage(e.Delta);
                break;
        }
    }

    /// <summary>
    /// Moves by <paramref name="delta"/> pages along the main list, stopping at the first and last
    /// (like a detented selector). From a detail page, it moves relative to the page's parent.
    /// </summary>
    private void SwitchPage(int delta)
    {
        int index = MainIndex();
        int next = Math.Clamp(index + delta, 0, _visible.Count - 1);
        if (_visible[next] != _current) Show(_visible[next]);
    }

    /// <summary>Position in the main list: the page itself, or for a detail page its (top-level) parent.</summary>
    private int MainIndex()
    {
        Page page = _current;
        for (int depth = 0; page.Parent is { } parent && depth < 4; depth++)
            page = _pages.Find(p => p.Title == parent && p.IsVisible) ?? page;
        return Math.Max(0, _visible.IndexOf(page));
    }

    private void Show(Page page)
    {
        if (page != _current) _current.Leave();
        if (_workflow == Workflow.Library && _workflowOf[page] != Workflow.Library) Browser?.Stop(); // leaving: stop auditioning
        if (page == _findPage && _findTag is not null && Browser is not null)
            _findTag.SetChoiceCount(Browser.Library.AllTags.Count + 1); // include tags made since
        _current = page;
        _workflow = _workflowOf[page];
        Volatile.Write(ref _midiToGroove, _workflow == Workflow.Groove);
        _clearPending = true;
        RefreshVisible(); // leaving may hide a page (NAME), changing the list and the page ring
        EnterCurrentPage();
    }

    private void RefreshVisible()
    {
        _visible.Clear();
        foreach (Page p in _pages) if (_workflowOf[p] == _workflow && p.IsVisible && p.Parent is null) _visible.Add(p);
        if (!_current.IsVisible)
        {
            // Pages that share a title stand in for each other (OSC 1 is one page per model):
            // when one hides, show the one that took its place, else the workflow's first page.
            Page current = _current;
            _current = _pages.Find(p => p != current && p.Title == current.Title && p.IsVisible && _workflowOf[p] == _workflow) ?? _visible[0];
            _clearPending = true;
            EnterCurrentPage();
        }
        UpdatePageRing();
    }

    private void EnterCurrentPage()
    {
        _current.Enter(_panel);
        UpdatePageRing();
    }

    private void UpdatePageRing()
    {
        if (_current.OwnsPageEncoder) return;
        _panel.SetEncoderLabel(Panel.PageEncoder, "PAGE");
        _panel.SetEncoderRing(Panel.PageEncoder, _visible.Count > 1 ? MainIndex() / (float)(_visible.Count - 1) : 0f);
    }
}
