using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// An envelope's controls, shared by its pages and graph. Hold and curves are optional:
/// an envelope without them draws with fixed default curves.
/// </summary>
public sealed class EnvelopeControls
{
    private EnvelopeControls(ParamControl attack, ParamControl decay, ParamControl sustain, ParamControl release)
    {
        Attack = attack;
        Decay = decay;
        Sustain = sustain;
        Release = release;
    }

    public ParamControl Attack { get; }
    public ParamControl Decay { get; }
    public ParamControl Sustain { get; }
    public ParamControl Release { get; }
    public ParamControl? Hold { get; private init; }
    public ParamControl? AttackCurve { get; private init; }
    public ParamControl? DecayCurve { get; private init; }
    public ParamControl? ReleaseCurve { get; private init; }

    /// <summary>Every engine parameter here, for patches.</summary>
    public IEnumerable<ParamControl> All =>
        new[] { Attack, Decay, Sustain, Release, Hold, AttackCurve, DecayCurve, ReleaseCurve }.OfType<ParamControl>();

    public float AttackCurveValue => AttackCurve?.Value ?? EngineDefaults.AmpAttackCurve;
    public float DecayCurveValue => DecayCurve?.Value ?? EngineDefaults.AmpDecayCurve;
    public float ReleaseCurveValue => ReleaseCurve?.Value ?? EngineDefaults.AmpReleaseCurve;

    /// <summary>Amp envelope: clicking A D S R opens AMP SHAPE (hold, curves); clicking those comes back.</summary>
    public static EnvelopeControls Amp()
    {
        var env = new EnvelopeControls(
            ParamControl.Exponential("ATTACK", ParamId.AmpAttack, 0.0005f, 20f, 200, 4, EngineDefaults.AmpAttack, Formats.Time),
            ParamControl.Exponential("DECAY", ParamId.AmpDecay, 0.001f, 20f, 200, 4, EngineDefaults.AmpDecay, Formats.Time),
            ParamControl.Linear("SUSTAIN", ParamId.AmpSustain, 0, 1, 100, 2, EngineDefaults.AmpSustain, Formats.Percent),
            ParamControl.Exponential("RELEASE", ParamId.AmpRelease, 0.001f, 30f, 200, 4, EngineDefaults.AmpRelease, Formats.Time))
        {
            Hold = ParamControl.Exponential("HOLD", ParamId.AmpHold, 0.001f, 5f, 200, 4, EngineDefaults.AmpHold, Formats.Time, zeroAtStart: true),
            AttackCurve = ParamControl.Linear("A CURVE", ParamId.AmpAttackCurve, -1, 1, 200, 5, EngineDefaults.AmpAttackCurve, Formats.Curve),
            DecayCurve = ParamControl.Linear("D CURVE", ParamId.AmpDecayCurve, -1, 1, 200, 5, EngineDefaults.AmpDecayCurve, Formats.Curve),
            ReleaseCurve = ParamControl.Linear("R CURVE", ParamId.AmpReleaseCurve, -1, 1, 200, 5, EngineDefaults.AmpReleaseCurve, Formats.Curve),
        };
        foreach (ParamControl c in new[] { env.Attack, env.Decay, env.Sustain, env.Release }) c.ClickTarget = () => PageKeys.AmpShape;
        foreach (ParamControl c in new[] { env.Hold!, env.AttackCurve!, env.DecayCurve!, env.ReleaseCurve! }) c.ClickTarget = () => PageKeys.AmpEnv;
        return env;
    }

    /// <summary>Mod envelope (FILTER page, second bank). Clicking a knob opens MOD, where it gets routed.</summary>
    public static EnvelopeControls Mod() => WithClicks(new(
        ParamControl.Exponential("ATTACK", ParamId.ModEnvAttack, 0.0005f, 20f, 200, 4, EngineDefaults.ModEnvAttack, Formats.Time),
        ParamControl.Exponential("DECAY", ParamId.ModEnvDecay, 0.001f, 20f, 200, 4, EngineDefaults.ModEnvDecay, Formats.Time),
        ParamControl.Linear("SUSTAIN", ParamId.ModEnvSustain, 0, 1, 100, 2, EngineDefaults.ModEnvSustain, Formats.Percent),
        ParamControl.Exponential("RELEASE", ParamId.ModEnvRelease, 0.001f, 30f, 200, 4, EngineDefaults.ModEnvRelease, Formats.Time)));

    private static EnvelopeControls WithClicks(EnvelopeControls env)
    {
        foreach (ParamControl c in new[] { env.Attack, env.Decay, env.Sustain, env.Release }) c.ClickTarget = () => PageKeys.Matrix;
        return env;
    }
}
