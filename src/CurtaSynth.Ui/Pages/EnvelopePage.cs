using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// The amp envelope: AMP / MACRO (A D S R on the main bank, the four macros on the second, see
/// <see cref="MacroView"/>) and its detail page AMP SHAPE (hold and the three curves). Both draw
/// the full shape with a live playhead.
/// </summary>
public sealed class EnvelopePage : ParamPage
{
    private readonly MacroControls? _macros;
    private const double FadeLevelsPerSecond = 90;

    private readonly EnvelopeControls _env;
    private readonly Func<EnvelopeMonitor> _monitor;
    private double _fadeDebt;

    private EnvelopePage(string title, IEngineLink engine, EnvelopeControls env, Func<EnvelopeMonitor> monitor, MacroControls? macros,
        params ParamControl?[] controls)
        : base(engine, controls)
    {
        Title = title;
        _macros = macros;
        _env = env;
        _monitor = monitor;
    }

    /// <summary>AMP / MACRO: A D S R on the main bank, MACRO 1–4 on the second.</summary>
    public static EnvelopePage Amp(IEngineLink engine, EnvelopeControls env, MacroControls macros) =>
        new(PageKeys.AmpEnv, engine, env, () => engine.AmpEnvelope, macros,
            [env.Attack, env.Decay, env.Sustain, env.Release, .. macros.Values]);

    /// <summary>AMP SHAPE (detail of AMP / MACRO): HOLD and the attack, decay and release curves.</summary>
    public static EnvelopePage AmpShape(IEngineLink engine, EnvelopeControls env) =>
        new(PageKeys.AmpShape, engine, env, () => engine.AmpEnvelope, null,
            env.Hold, env.AttackCurve, env.DecayCurve, env.ReleaseCurve);


    public override string Title { get; }
    public override string? Parent => Title == PageKeys.AmpShape ? PageKeys.AmpEnv : null;

    protected override void OnParamChanged(ParamControl control)
    {
        if (_macros is not null && _macros.Values.Contains(control)) _macros.Apply(Engine);
    }

    protected override void RenderSideBody(Framebuffer fb)
    {
        if (_macros is not null) MacroView.Draw(fb, _macros, SideBodyTop, SideBodyHeight);
    }

    public override void Update(double dt) => _fadeDebt += dt * FadeLevelsPerSecond;

    protected override void RenderBody(Framebuffer fb)
    {
        // Fade rather than clear, so the moving playhead leaves a short phosphor trail.
        int fade = (int)_fadeDebt;
        _fadeDebt -= fade;
        fb.Fade(0, BodyTop, fb.Width, BodyHeight, fade);
        EnvelopeGraph.Draw(fb, BodyTop, BodyHeight, _env, _monitor());
    }
}
