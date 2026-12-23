using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// A starting point for one effect: values for its settings (never its mix, which is how much of
/// it you want). Settings it doesn't list are at their INIT value. <see cref="Mix"/> is only used when the effect was off, so picking a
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
            new("ENSEMBLE", 0.6f, (ParamId.ChorusRate, 0.5f), (ParamId.ChorusDepth, 0.45f), (ParamId.ChorusVoices, 3), (ParamId.ChorusWidth, 1f)),
            new("BASS SAFE", 0.5f, (ParamId.ChorusRate, 0.6f), (ParamId.ChorusDepth, 0.5f), (ParamId.ChorusVoices, 2), (ParamId.ChorusLowCut, 250f)),
            new("RESONANT", 0.5f, (ParamId.ChorusRate, 0.15f), (ParamId.ChorusDepth, 0.6f), (ParamId.ChorusDelay, 4f), (ParamId.ChorusFeedback, 0.6f)),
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
            new("WORN TAPE", 0.35f, (ParamId.DelaySync, 0), (ParamId.DelayTime, 0.35f), (ParamId.DelayFeedback, 0.6f), (ParamId.DelayTone, 3000f), (ParamId.DelayMode, (int)DelayMode.Stereo), (ParamId.DelayDrive, 0.5f), (ParamId.DelayMod, 0.4f), (ParamId.DelayModRate, 0.8f), (ParamId.DelayLowCut, 150f)),
            new("CLOUD", 0.4f, (ParamId.DelaySync, 0), (ParamId.DelayTime, 0.5f), (ParamId.DelayFeedback, 0.7f), (ParamId.DelayTone, 3500f), (ParamId.DelayMode, (int)DelayMode.PingPong), (ParamId.DelayDiffusion, 0.8f), (ParamId.DelayMod, 0.3f), (ParamId.DelayLowCut, 200f)),
            new("DUCKED", 0.5f, (ParamId.DelaySync, Synced), (ParamId.DelayDivision, Div("1/8.")), (ParamId.DelayFeedback, 0.5f), (ParamId.DelayTone, 6000f), (ParamId.DelayMode, (int)DelayMode.PingPong), (ParamId.DelayDuck, 0.7f), (ParamId.DelayLowCut, 200f)),
            new("OFF GRID", 0.35f, (ParamId.DelaySync, Synced), (ParamId.DelayDivision, Div("1/8")), (ParamId.DelayFeedback, 0.45f), (ParamId.DelayTone, 6000f), (ParamId.DelayMode, (int)DelayMode.Stereo), (ParamId.DelayOffset, 0.5f), (ParamId.DelayLowCut, 120f)),
        ],
        [ // REVERB
            new("ROOM", 0.25f, (ParamId.ReverbDecay, 0.8f), (ParamId.ReverbSize, 0.35f), (ParamId.ReverbDamp, 0.5f), (ParamId.ReverbPredelay, 0.005f)),
            new("CHAMBER", 0.25f, (ParamId.ReverbDecay, 1.4f), (ParamId.ReverbSize, 0.55f), (ParamId.ReverbDamp, 0.45f), (ParamId.ReverbPredelay, 0.01f)),
            new("PLATE", 0.25f, (ParamId.ReverbDecay, 1.8f), (ParamId.ReverbSize, 0.5f), (ParamId.ReverbDamp, 0.1f), (ParamId.ReverbPredelay, 0f)),
            new("HALL", 0.3f, (ParamId.ReverbDecay, 2.8f), (ParamId.ReverbSize, 0.75f), (ParamId.ReverbDamp, 0.4f), (ParamId.ReverbPredelay, 0.02f)),
            new("CATHEDRAL", 0.35f, (ParamId.ReverbDecay, 7f), (ParamId.ReverbSize, 0.95f), (ParamId.ReverbDamp, 0.3f), (ParamId.ReverbPredelay, 0.05f)),
            new("ENDLESS", 0.4f, (ParamId.ReverbDecay, 25f), (ParamId.ReverbSize, 1f), (ParamId.ReverbDamp, 0.55f), (ParamId.ReverbPredelay, 0.08f)),
            new("STUDIO", 0.3f, (ParamId.ReverbDecay, 0.6f), (ParamId.ReverbSize, 0.25f), (ParamId.ReverbDamp, 0.35f), (ParamId.ReverbPredelay, 0.004f), (ParamId.ReverbEarly, 0.6f), (ParamId.ReverbLowCut, 180f), (ParamId.ReverbDiffusion, 0.9f)),
            new("VOCAL PLATE", 0.3f, (ParamId.ReverbDecay, 2.2f), (ParamId.ReverbSize, 0.5f), (ParamId.ReverbDamp, 0.15f), (ParamId.ReverbPredelay, 0.045f), (ParamId.ReverbLowCut, 250f), (ParamId.ReverbDiffusion, 1f), (ParamId.ReverbDuck, 0.35f)),
            new("DARK HALL", 0.35f, (ParamId.ReverbDecay, 4.5f), (ParamId.ReverbSize, 0.85f), (ParamId.ReverbDamp, 0.5f), (ParamId.ReverbPredelay, 0.03f), (ParamId.ReverbHighCut, 3500f), (ParamId.ReverbBass, 1.4f), (ParamId.ReverbEarly, 0.25f)),
            new("SHIMMER", 0.4f, (ParamId.ReverbDecay, 8f), (ParamId.ReverbSize, 0.9f), (ParamId.ReverbDamp, 0.25f), (ParamId.ReverbPredelay, 0.04f), (ParamId.ReverbShimmer, 0.6f), (ParamId.ReverbLowCut, 200f), (ParamId.ReverbMod, 0.5f)),
            new("LUSH", 0.4f, (ParamId.ReverbDecay, 6f), (ParamId.ReverbSize, 0.8f), (ParamId.ReverbDamp, 0.35f), (ParamId.ReverbPredelay, 0.03f), (ParamId.ReverbMod, 0.9f), (ParamId.ReverbModRate, 0.6f), (ParamId.ReverbWidth, 1.3f), (ParamId.ReverbLowCut, 120f)),
            new("BLOOM", 0.6f, (ParamId.ReverbDecay, 5f), (ParamId.ReverbSize, 0.9f), (ParamId.ReverbDamp, 0.4f), (ParamId.ReverbPredelay, 0.06f), (ParamId.ReverbDuck, 0.9f), (ParamId.ReverbWidth, 1.2f), (ParamId.ReverbLowCut, 150f)),
        ],
        [ // TREMOLO
            new("GENTLE", 0.4f, (ParamId.TremoloSync, 0), (ParamId.TremoloRate, 5f), (ParamId.TremoloShape, (int)TremoloShape.Sine), (ParamId.TremoloWidth, 0f)),
            new("CHOP", 0.9f, (ParamId.TremoloSync, Synced), (ParamId.TremoloDivision, Div("1/16")), (ParamId.TremoloShape, (int)TremoloShape.Square), (ParamId.TremoloWidth, 0f)),
            new("PULSE", 0.7f, (ParamId.TremoloSync, Synced), (ParamId.TremoloDivision, Div("1/8")), (ParamId.TremoloShape, (int)TremoloShape.Triangle), (ParamId.TremoloWidth, 0.3f)),
            new("AUTO-PAN", 0.8f, (ParamId.TremoloSync, 0), (ParamId.TremoloRate, 0.5f), (ParamId.TremoloShape, (int)TremoloShape.Sine), (ParamId.TremoloWidth, 1f)),
            new("SHIMMER", 0.5f, (ParamId.TremoloSync, 0), (ParamId.TremoloRate, 9f), (ParamId.TremoloShape, (int)TremoloShape.Sine), (ParamId.TremoloWidth, 0.5f)),
            new("STUTTER", 1f, (ParamId.TremoloSync, Synced), (ParamId.TremoloDivision, Div("1/16")), (ParamId.TremoloShape, (int)TremoloShape.Square), (ParamId.TremoloWidth, 0f), (ParamId.TremoloSkew, 0.25f), (ParamId.TremoloSmooth, 0.004f)),
        ],
        [ // DRIVE
            new("WARM", 1f, (ParamId.DriveGain, 6f), (ParamId.DriveTone, 12000f), (ParamId.DriveShape, (int)DriveShape.Tube)),
            new("CRUNCH", 1f, (ParamId.DriveGain, 18f), (ParamId.DriveTone, 6000f), (ParamId.DriveShape, (int)DriveShape.Soft)),
            new("FUZZ", 1f, (ParamId.DriveGain, 32f), (ParamId.DriveTone, 4000f), (ParamId.DriveShape, (int)DriveShape.Hard)),
            new("FOLDED", 0.8f, (ParamId.DriveGain, 20f), (ParamId.DriveTone, 9000f), (ParamId.DriveShape, (int)DriveShape.Fold)),
            new("PARALLEL", 0.4f, (ParamId.DriveGain, 26f), (ParamId.DriveTone, 5000f), (ParamId.DriveShape, (int)DriveShape.Soft)),
            new("TIGHT", 1f, (ParamId.DriveGain, 24f), (ParamId.DriveTone, 6000f), (ParamId.DriveShape, (int)DriveShape.Hard), (ParamId.DriveLowCut, 200f)),
            new("STARVED", 1f, (ParamId.DriveGain, 16f), (ParamId.DriveTone, 5000f), (ParamId.DriveShape, (int)DriveShape.Tube), (ParamId.DriveBias, 0.8f), (ParamId.DriveOutput, 6f)),
        ],
        [ // PHASER
            new("SLOW", 0.8f, (ParamId.PhaserRate, 0.1f), (ParamId.PhaserDepth, 0.8f), (ParamId.PhaserFeedback, 0.4f), (ParamId.PhaserStages, 6)),
            new("CLASSIC", 1f, (ParamId.PhaserRate, 0.5f), (ParamId.PhaserDepth, 0.6f), (ParamId.PhaserFeedback, 0.5f), (ParamId.PhaserStages, 4)),
            new("DEEP", 1f, (ParamId.PhaserRate, 0.2f), (ParamId.PhaserDepth, 1f), (ParamId.PhaserFeedback, 0.75f), (ParamId.PhaserStages, 12)),
            new("FAST", 0.8f, (ParamId.PhaserRate, 3f), (ParamId.PhaserDepth, 0.5f), (ParamId.PhaserFeedback, 0.3f), (ParamId.PhaserStages, 6)),
            new("ONE BAR", 1f, (ParamId.PhaserSync, Synced), (ParamId.PhaserDivision, Div("1 BAR")), (ParamId.PhaserDepth, 0.7f), (ParamId.PhaserFeedback, 0.5f), (ParamId.PhaserStages, 6), (ParamId.PhaserWidth, 1f)),
            new("LOW GROWL", 1f, (ParamId.PhaserRate, 0.2f), (ParamId.PhaserDepth, 0.45f), (ParamId.PhaserFeedback, 0.8f), (ParamId.PhaserStages, 8), (ParamId.PhaserFreq, 80f)),
        ],
        [ // FLANGER
            new("SUBTLE", 0.6f, (ParamId.FlangerRate, 0.25f), (ParamId.FlangerDepth, 0.4f), (ParamId.FlangerFeedback, 0.2f), (ParamId.FlangerDelay, 3f)),
            new("JET", 1f, (ParamId.FlangerRate, 0.1f), (ParamId.FlangerDepth, 0.9f), (ParamId.FlangerFeedback, 0.8f), (ParamId.FlangerDelay, 6f)),
            new("METALLIC", 1f, (ParamId.FlangerRate, 0.3f), (ParamId.FlangerDepth, 0.5f), (ParamId.FlangerFeedback, -0.85f), (ParamId.FlangerDelay, 2f)),
            new("SWEEP", 1f, (ParamId.FlangerRate, 1f), (ParamId.FlangerDepth, 0.8f), (ParamId.FlangerFeedback, 0.6f), (ParamId.FlangerDelay, 1f)),
            new("DARK JET", 1f, (ParamId.FlangerRate, 0.08f), (ParamId.FlangerDepth, 0.9f), (ParamId.FlangerFeedback, 0.85f), (ParamId.FlangerDelay, 7f), (ParamId.FlangerTone, 2500f), (ParamId.FlangerWidth, 1f)),
            new("TWO BARS", 0.8f, (ParamId.FlangerSync, Synced), (ParamId.FlangerDivision, Div("2 BAR")), (ParamId.FlangerDepth, 0.8f), (ParamId.FlangerFeedback, 0.6f), (ParamId.FlangerDelay, 4f), (ParamId.FlangerLowCut, 200f)),
        ],
        [ // CRUSH
            new("8-BIT", 1f, (ParamId.CrushBits, 8f), (ParamId.CrushRate, 22000f), (ParamId.CrushNoise, 0f)),
            new("SAMPLER", 1f, (ParamId.CrushBits, 12f), (ParamId.CrushRate, 26000f), (ParamId.CrushNoise, 0.1f)),
            new("TAPE HISS", 1f, (ParamId.CrushBits, 14f), (ParamId.CrushRate, 32000f), (ParamId.CrushNoise, 0.5f)),
            new("RADIO", 1f, (ParamId.CrushBits, 6f), (ParamId.CrushRate, 8000f), (ParamId.CrushNoise, 0.3f)),
            new("BROKEN", 0.8f, (ParamId.CrushBits, 3f), (ParamId.CrushRate, 3000f), (ParamId.CrushNoise, 0.2f)),
            new("DUSTY", 1f, (ParamId.CrushBits, 10f), (ParamId.CrushRate, 14000f), (ParamId.CrushNoise, 0.25f), (ParamId.CrushTone, 5000f)),
            new("BAD CLOCK", 0.8f, (ParamId.CrushBits, 8f), (ParamId.CrushRate, 6000f), (ParamId.CrushNoise, 0f), (ParamId.CrushJitter, 0.8f), (ParamId.CrushTone, 9000f)),
        ],
        [ // EQ
            new("WARM", 1f, (ParamId.EqLow, 4f), (ParamId.EqMid, -2f), (ParamId.EqMidFreq, 2500f), (ParamId.EqHigh, -3f)),
            new("BRIGHT", 1f, (ParamId.EqLow, -1f), (ParamId.EqMid, 0f), (ParamId.EqMidFreq, 1000f), (ParamId.EqHigh, 6f)),
            new("SCOOP", 1f, (ParamId.EqLow, 5f), (ParamId.EqMid, -8f), (ParamId.EqMidFreq, 800f), (ParamId.EqHigh, 5f)),
            new("THIN", 1f, (ParamId.EqLow, -12f), (ParamId.EqMid, 0f), (ParamId.EqMidFreq, 1000f), (ParamId.EqHigh, 2f)),
            new("TELEPHONE", 1f, (ParamId.EqLow, -15f), (ParamId.EqMid, 8f), (ParamId.EqMidFreq, 1500f), (ParamId.EqHigh, -15f)),
            new("AIR", 1f, (ParamId.EqLow, 0f), (ParamId.EqMid, -1.5f), (ParamId.EqMidFreq, 400f), (ParamId.EqHigh, 5f), (ParamId.EqHighFreq, 10000f)),
            new("DE-MUD", 1f, (ParamId.EqLow, 2f), (ParamId.EqMid, -6f), (ParamId.EqMidFreq, 300f), (ParamId.EqHigh, 1f), (ParamId.EqLowFreq, 70f), (ParamId.EqMidQ, 1.8f)),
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
        // Bit i: settings[i] is away from INIT, so only a preset that lists it can match.
        uint moved = 0;
        for (int i = 0; i < settings.Length; i++)
            if (settings[i].Index != settings[i].DefaultIndex && !output.IsIdle(settings[i])) moved |= 1u << i;
        IReadOnlyList<FxPreset> presets = FxPresets.For(effect);
        for (int p = 0; p < presets.Count; p++)
        {
            bool all = true;
            uint unlisted = moved;
            foreach (var (param, value) in presets[p].Settings)
            {
                int i = Array.FindIndex(settings, s => s.Param == param);
                if (i < 0 || settings[i].Index != settings[i].NearestIndex(value)) { all = false; break; }
                unlisted &= ~(1u << i);
            }
            if (all && unlisted == 0) return p;
        }
        return -1;
    }
}
