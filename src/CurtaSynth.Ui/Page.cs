using CurtaSynth.Hal;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui;

/// <summary>The instrument's top-level modes, chosen from the main menu. Each has its own page list.</summary>
public enum Workflow
{
    Menu,
    Library,
    Synth,
    Create,
    Settings,
    /// <summary>Guitar and bass in, through an amp sim and the effects chain (on the way).</summary>
    Amp,
    /// <summary>The groovebox: 8 tracks of steps with parameter locks, played from pads.</summary>
    Groove,
}

/// <summary>Moves between pages. Implemented by <see cref="UiRoot"/>.</summary>
public interface INavigator
{
    /// <summary>Switches to a workflow's first page (from the main menu).</summary>
    void Enter(Workflow workflow);

    /// <summary>Shows the page with this title (see <see cref="PageKeys"/>), remembering where we came from. False if it isn't available.</summary>
    bool GoTo(string title);

    /// <summary>Returns to the page we jumped from (or the first page if there's no history).</summary>
    void Back();
}

/// <summary>Page titles double as navigation keys; these are the ones jumped to by name.</summary>
public static class PageKeys
{
    public const string Osc = "OSC 1"; // one page per model, only the selected model's is visible
    public const string FmOps = "FM OPS", FmEnv = "FM ENV", GrainMotion = "GRAIN MOTION";
    public const string Browse = "BROWSE", Tags = "TAGS", Find = "FIND", NewTag = "NEW TAG";
    public const string Filter = "FILTER"; // FILTER also holds the mod envelope
    public const string AmpEnv = "AMP / MACRO", AmpShape = "AMP SHAPE"; // the amp envelope and the macros share a page
    public const string Matrix = "MOD", Voice = "VOICE"; // the LFOs and the mod matrix share one page
    public const string Fx = "FX", Chorus = "CHORUS", Delay = "DELAY", Reverb = "REVERB"; // each effect's page is titled FxChain.Names[fx]
    /// <summary>The second page of an effect with more settings than one page holds.</summary>
    public static string FxMore(int effect) => $"{CurtaSynth.Core.FxChain.Names[effect]} MORE";
    public const string Lfos = Matrix, Mixer = "MIXER", Osc23 = "OSC 2 + 3";
    public const string Patch = "PATCH", Name = "NAME";
    public const string System = "SYSTEM";
    public const string Arp = "ARP", Macro = AmpEnv;
    public const string Menu = "CURTASYNTH", Library = "LIBRARY", Create = "CREATE", Amp = "AMP";

    public static string MacroEdit(int index) => $"MACRO {index + 1}";

    public static string Lfo(int index) => $"LFO {index + 1}";
}

/// <summary>A page that records played notes (the step sequencer's note entry).</summary>
public interface INoteEntry
{
    void NoteEntered(int note);
}

/// <summary>One screen of the instrument. Owns the meaning of the encoders while it is shown.</summary>
public abstract class Page
{
    public abstract string Title { get; }

    /// <summary>
    /// For detail pages: the title of the page they belong to (e.g. REVERB → FX). Detail pages
    /// are reached from their parent (or by jumps), not by turning the page encoder, which keeps
    /// the main page list short.
    /// </summary>
    public virtual string? Parent => null;

    /// <summary>Set by <see cref="UiRoot"/>; lets a page jump to another (e.g. on an encoder click).</summary>
    public INavigator? Navigator { get; set; }

    /// <summary>Set by <see cref="UiRoot"/>; pages report edits to it (undo) and read patch state.</summary>
    public PatchSession? Session { get; set; }

    /// <summary>
    /// True if this page uses the page encoder for its own purpose. Normally false: the
    /// rightmost encoder flips pages.
    /// </summary>
    public virtual bool OwnsPageEncoder => false;

    /// <summary>True for text-entry pages: a host with a keyboard then sends typed characters instead of notes.</summary>
    public virtual bool AcceptsText => false;

    /// <summary>Hidden pages are skipped by the page encoder (e.g. FM pages while the oscillator is in wavetable mode).</summary>
    public virtual bool IsVisible => true;

    /// <summary>Called when the page becomes visible; push encoder labels/rings here.</summary>
    public virtual void Enter(IPanelFeedback panel) { }

    /// <summary>Called when another page replaces this one.</summary>
    public virtual void Leave() { }

    public virtual void HandleEvent(in ControlEvent e, IPanelFeedback panel) { }

    /// <summary>Called once per frame before <see cref="Render"/>.</summary>
    public virtual void Update(double dt) { }

    /// <summary>Draw the page body. The header strip (top 14 px) is drawn by <see cref="UiRoot"/>.</summary>
    public abstract void Render(Framebuffer fb);

    /// <summary>
    /// Draw the page's part of the second screen, from <see cref="UiRoot.SideBodyTop"/> down.
    /// The header and the scope band above it are drawn by <see cref="UiRoot"/>.
    /// </summary>
    public virtual void RenderSide(Framebuffer fb) { }
}
