using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// A starting point for one effect: values for all its settings (never its mix, which is how
/// much of it you want). <see cref="Mix"/> is only used when the effect was off, so picking a
/// preset is heard straight away.
/// </summary>
public sealed record FxPreset(string Name, float Mix, params (ParamId Param, float Value)[] Settings);

/// <summary>Factory presets per effect (FxChain id), picked with PRESET on the FX page.</summary>
public static class FxPresets
{
    private const int Synced = 1;
    private static int Div(string name) => Array.IndexOf(NoteDivisions.Names, name);

    private static readonly FxPreset[][] ByEffect =
    [
        [ // CHORUS
            new("SUBTLE", 0.3f, (ParamId.ChorusRate, 0.4f), (ParamId.ChorusDepth, 0.3f)),
            new("CLASSIC", 0.5f, (ParamId.ChorusRate, 0.8f), (ParamId.ChorusDepth, 0.5f)),
            new("WIDE", 0.5f, (ParamId.ChorusRate, 0.25f), (ParamId.ChorusDepth, 0.85f)),
            new("WOBBLE", 0.6f, (ParamId.ChorusRate, 4f), (ParamId.ChorusDepth, 0.4f)),
        ],
        [ // DELAY
            new("SLAPBACK", 0.3f, (ParamId.DelaySync, 0), (ParamId.DelayTime, 0.09f), (ParamId.DelayFeedback, 0.1f),
                (ParamId.DelayTone, 6000f), (ParamId.DelayMode, (int)DelayMode.Stereo)),
            new("ECHO", 0.3f, (ParamId.DelaySync, 0), (ParamId.DelayTime, 0.4f), (ParamId.DelayFeedback, 0.35f),
                (ParamId.DelayTone, 6000f), (ParamId.DelayMode, (int)DelayMode.PingPong)),
            new("DOTTED 8TH", 0.3f, (ParamId.DelaySync, Synced), (ParamId.DelayDivision, Div("1/8.")), (ParamId.DelayFeedback, 0.45f),
                (ParamId.DelayTone, 7000f), (ParamId.DelayMode, (int)DelayMode.PingPong)),
            new("TAPE", 0.35f, (ParamId.DelaySync, 0), (ParamId.DelayTime, 0.3f), (ParamId.DelayFeedback, 0.55f),
                (ParamId.DelayTone, 2500f), (ParamId.DelayMode, (int)DelayMode.Stereo)),
            new("DUB", 0.4f, (ParamId.DelaySync, Synced), (ParamId.DelayDivision, Div("1/4")), (ParamId.DelayFeedback, 0.75f),
                (ParamId.DelayTone, 1800f), (ParamId.DelayMode, (int)DelayMode.PingPong)),
            new("SPACE", 0.35f, (ParamId.DelaySync, 0), (ParamId.DelayTime, 0.8f), (ParamId.DelayFeedback, 0.65f),
                (ParamId.DelayTone, 4000f), (ParamId.DelayMode, (int)DelayMode.PingPong)),
        ],
        [ // REVERB
            new("ROOM", 0.25f, (ParamId.ReverbDecay, 0.8f), (ParamId.ReverbSize, 0.35f), (ParamId.ReverbDamp, 0.5f), (ParamId.ReverbPredelay, 0.005f)),
            new("CHAMBER", 0.25f, (ParamId.ReverbDecay, 1.4f), (ParamId.ReverbSize, 0.55f), (ParamId.ReverbDamp, 0.45f), (ParamId.ReverbPredelay, 0.01f)),
            new("PLATE", 0.25f, (ParamId.ReverbDecay, 1.8f), (ParamId.ReverbSize, 0.5f), (ParamId.ReverbDamp, 0.1f), (ParamId.ReverbPredelay, 0f)),
            new("HALL", 0.3f, (ParamId.ReverbDecay, 2.8f), (ParamId.ReverbSize, 0.75f), (ParamId.ReverbDamp, 0.4f), (ParamId.ReverbPredelay, 0.02f)),
            new("CATHEDRAL", 0.35f, (ParamId.ReverbDecay, 7f), (ParamId.ReverbSize, 0.95f), (ParamId.ReverbDamp, 0.3f), (ParamId.ReverbPredelay, 0.05f)),
            new("ENDLESS", 0.4f, (ParamId.ReverbDecay, 25f), (ParamId.ReverbSize, 1f), (ParamId.ReverbDamp, 0.55f), (ParamId.ReverbPredelay, 0.08f)),
        ],
        [ // TREMOLO
            new("GENTLE", 0.4f, (ParamId.TremoloSync, 0), (ParamId.TremoloRate, 5f), (ParamId.TremoloShape, (int)TremoloShape.Sine), (ParamId.TremoloWidth, 0f)),
            new("CHOP", 0.9f, (ParamId.TremoloSync, Synced), (ParamId.TremoloDivision, Div("1/16")), (ParamId.TremoloShape, (int)TremoloShape.Square), (ParamId.TremoloWidth, 0f)),
            new("PULSE", 0.7f, (ParamId.TremoloSync, Synced), (ParamId.TremoloDivision, Div("1/8")), (ParamId.TremoloShape, (int)TremoloShape.Triangle), (ParamId.TremoloWidth, 0.3f)),
            new("AUTO-PAN", 0.8f, (ParamId.TremoloSync, 0), (ParamId.TremoloRate, 0.5f), (ParamId.TremoloShape, (int)TremoloShape.Sine), (ParamId.TremoloWidth, 1f)),
            new("SHIMMER", 0.5f, (ParamId.TremoloSync, 0), (ParamId.TremoloRate, 9f), (ParamId.TremoloShape, (int)TremoloShape.Sine), (ParamId.TremoloWidth, 0.5f)),
        ],
        [ // DRIVE
            new("WARM", 1f, (ParamId.DriveGain, 6f), (ParamId.DriveTone, 12000f), (ParamId.DriveShape, (int)DriveShape.Tube)),
            new("CRUNCH", 1f, (ParamId.DriveGain, 18f), (ParamId.DriveTone, 6000f), (ParamId.DriveShape, (int)DriveShape.Soft)),
            new("FUZZ", 1f, (ParamId.DriveGain, 32f), (ParamId.DriveTone, 4000f), (ParamId.DriveShape, (int)DriveShape.Hard)),
            new("FOLDED", 0.8f, (ParamId.DriveGain, 20f), (ParamId.DriveTone, 9000f), (ParamId.DriveShape, (int)DriveShape.Fold)),
            new("PARALLEL", 0.4f, (ParamId.DriveGain, 26f), (ParamId.DriveTone, 5000f), (ParamId.DriveShape, (int)DriveShape.Soft)),
        ],
        [ // PHASER
            new("SLOW", 0.8f, (ParamId.PhaserRate, 0.1f), (ParamId.PhaserDepth, 0.8f), (ParamId.PhaserFeedback, 0.4f), (ParamId.PhaserStages, 6)),
            new("CLASSIC", 1f, (ParamId.PhaserRate, 0.5f), (ParamId.PhaserDepth, 0.6f), (ParamId.PhaserFeedback, 0.5f), (ParamId.PhaserStages, 4)),
            new("DEEP", 1f, (ParamId.PhaserRate, 0.2f), (ParamId.PhaserDepth, 1f), (ParamId.PhaserFeedback, 0.75f), (ParamId.PhaserStages, 12)),
            new("FAST", 0.8f, (ParamId.PhaserRate, 3f), (ParamId.PhaserDepth, 0.5f), (ParamId.PhaserFeedback, 0.3f), (ParamId.PhaserStages, 6)),
        ],
        [ // FLANGER
            new("SUBTLE", 0.6f, (ParamId.FlangerRate, 0.25f), (ParamId.FlangerDepth, 0.4f), (ParamId.FlangerFeedback, 0.2f), (ParamId.FlangerDelay, 3f)),
            new("JET", 1f, (ParamId.FlangerRate, 0.1f), (ParamId.FlangerDepth, 0.9f), (ParamId.FlangerFeedback, 0.8f), (ParamId.FlangerDelay, 6f)),
            new("METALLIC", 1f, (ParamId.FlangerRate, 0.3f), (ParamId.FlangerDepth, 0.5f), (ParamId.FlangerFeedback, -0.85f), (ParamId.FlangerDelay, 2f)),
            new("SWEEP", 1f, (ParamId.FlangerRate, 1f), (ParamId.FlangerDepth, 0.8f), (ParamId.FlangerFeedback, 0.6f), (ParamId.FlangerDelay, 1f)),
        ],
        [ // CRUSH
            new("8-BIT", 1f, (ParamId.CrushBits, 8f), (ParamId.CrushRate, 22000f), (ParamId.CrushNoise, 0f)),
            new("SAMPLER", 1f, (ParamId.CrushBits, 12f), (ParamId.CrushRate, 26000f), (ParamId.CrushNoise, 0.1f)),
            new("TAPE HISS", 1f, (ParamId.CrushBits, 14f), (ParamId.CrushRate, 32000f), (ParamId.CrushNoise, 0.5f)),
            new("RADIO", 1f, (ParamId.CrushBits, 6f), (ParamId.CrushRate, 8000f), (ParamId.CrushNoise, 0.3f)),
            new("BROKEN", 0.8f, (ParamId.CrushBits, 3f), (ParamId.CrushRate, 3000f), (ParamId.CrushNoise, 0.2f)),
        ],
        [ // EQ
            new("WARM", 1f, (ParamId.EqLow, 4f), (ParamId.EqMid, -2f), (ParamId.EqMidFreq, 2500f), (ParamId.EqHigh, -3f)),
            new("BRIGHT", 1f, (ParamId.EqLow, -1f), (ParamId.EqMid, 0f), (ParamId.EqMidFreq, 1000f), (ParamId.EqHigh, 6f)),
            new("SCOOP", 1f, (ParamId.EqLow, 5f), (ParamId.EqMid, -8f), (ParamId.EqMidFreq, 800f), (ParamId.EqHigh, 5f)),
            new("THIN", 1f, (ParamId.EqLow, -12f), (ParamId.EqMid, 0f), (ParamId.EqMidFreq, 1000f), (ParamId.EqHigh, 2f)),
            new("TELEPHONE", 1f, (ParamId.EqLow, -15f), (ParamId.EqMid, 8f), (ParamId.EqMidFreq, 1500f), (ParamId.EqHigh, -15f)),
        ],
    ];

    public static IReadOnlyList<FxPreset> For(int effect) => ByEffect[effect];
}

public static class FxPresetMatching
{
    /// <summary>The preset the effect's settings currently equal, or -1 (CUSTOM).</summary>
    public static int Match(OutputControls output, int effect)
    {
        ParamControl[] settings = output.SettingsOf(effect);
        IReadOnlyList<FxPreset> presets = FxPresets.For(effect);
        for (int p = 0; p < presets.Count; p++)
        {
            bool all = true;
            foreach (var (param, value) in presets[p].Settings)
            {
                ParamControl? c = Array.Find(settings, s => s.Param == param);
                if (c is null || c.Index != c.NearestIndex(value)) { all = false; break; }
            }
            if (all) return p;
        }
        return -1;
    }
}
