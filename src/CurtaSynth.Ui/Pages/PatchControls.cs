using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>Filter controls.</summary>
public sealed class FilterControls
{
    private static readonly string[] TypeCodes = ["LP12", "LP24", "BP", "HP"];
    private static readonly string[] TypeNames = ["LOWPASS 12", "LOWPASS 24", "BANDPASS", "HIGHPASS"];

    public ParamControl Type { get; } = ParamControl.Choice("TYPE", ParamId.FilterType, TypeCodes.Length, (int)EngineDefaults.Filter,
        i => (TypeCodes[i], TypeNames[i]));
    public ParamControl Cutoff { get; } = ParamControl.Exponential("CUTOFF", ParamId.FilterCutoff, 20f, 20000f, 240, 4, EngineDefaults.FilterCutoff, Formats.Hertz);
    public ParamControl Resonance { get; } = ParamControl.Linear("RESO", ParamId.FilterResonance, 0, 1, 100, 2, EngineDefaults.FilterResonance, Formats.Percent);
    public ParamControl Drive { get; } = ParamControl.Linear("DRIVE", ParamId.FilterDrive, 0, 1, 100, 2, EngineDefaults.FilterDrive, Formats.Percent);

    public FilterType CurrentType => (FilterType)(int)Type.Value;

    public IEnumerable<ParamControl> All => [Type, Cutoff, Resonance, Drive];
}

/// <summary>One LFO's controls.</summary>
public sealed class LfoControls
{
    public static readonly string[] ShapeCodes = ["SINE", "TRI", "RAMP+", "RAMP-", "SQR", "S+H", "DRIFT"];
    private static readonly string[] ShapeNames = ["SINE", "TRIANGLE", "RAMP UP", "RAMP DOWN", "SQUARE", "SAMPLE+HOLD", "SMOOTH RAND"];
    private static readonly string[] ModeCodes = ["FREE", "RETRIG"];
    private static readonly string[] ModeNames = ["SHARED", "PER NOTE"];

    public LfoControls(int index)
    {
        Index = index;
        Shape = ParamControl.Choice("SHAPE", ModMatrix.LfoParam(index, 0), ShapeCodes.Length, (int)EngineDefaults.LfoShapes[index],
            i => (ShapeCodes[i], ShapeNames[i]));
        Rate = ParamControl.Exponential("RATE", ModMatrix.LfoParam(index, 1), 0.005f, 40f, 240, 4, EngineDefaults.LfoRates[index], Formats.LfoRate);
        Mode = ParamControl.Choice("MODE", ModMatrix.LfoParam(index, 2), ModeCodes.Length, (int)EngineDefaults.LfoMode,
            i => (ModeCodes[i], ModeNames[i]));
        Phase = ParamControl.Linear("PHASE", ModMatrix.LfoParam(index, 3), 0, 1, 72, 2, 0, Formats.Degrees);
        Sync = ParamControl.Choice("SYNC", ParamId.Lfo1Sync + index, 2, 0, i => (i == 0 ? "OFF" : "ON", "TEMPO SYNC"));
        Division = ParamControl.Choice("RATE", ParamId.Lfo1Division + index, NoteDivisions.Names.Length, EngineDefaults.LfoDivision,
            i => Formats.Division(i));
        foreach (ParamControl c in new[] { Shape, Mode, Phase }) c.ClickTarget = () => PageKeys.Matrix; // go route it
    }

    public ParamControl Sync { get; }
    public ParamControl Division { get; }
    public bool IsSynced => Sync.Value >= 0.5f;

    /// <summary>What the RATE knob edits: Hz, or a note length when tempo-synced (clicking RATE toggles).</summary>
    public ParamControl RateControl => IsSynced ? Division : Rate;

    public int Index { get; }
    public ParamControl Shape { get; }
    public ParamControl Rate { get; }
    public ParamControl Mode { get; }
    public ParamControl Phase { get; }

    public LfoShape CurrentShape => (LfoShape)(int)Shape.Value;

    public IEnumerable<ParamControl> All => [Shape, Rate, Mode, Phase, Sync, Division];
}

/// <summary>The mod matrix: a UI-only slot selector plus source / destination / amount per slot.</summary>
public sealed class MatrixControls
{
    public MatrixControls()
    {
        Slot = ParamControl.Choice("SLOT", null, ModMatrix.Slots, 0, i => ($"{i + 1}", "SLOT"));
        for (int s = 0; s < ModMatrix.Slots; s++)
        {
            var (source, dest) = EngineDefaults.ModSlots[s];
            Sources[s] = ParamControl.Choice("SOURCE", ModMatrix.SourceParam(s), ModMatrix.SourceCount, (int)source,
                i => (ModMatrix.SourceCodes[i], ModMatrix.SourceNames[i]));
            Dests[s] = ParamControl.Choice("DEST", ModMatrix.DestParam(s), ModMatrix.DestCount, (int)dest,
                i => (ModMatrix.DestCodes[i], ModMatrix.DestNames[i]));
            Amounts[s] = ParamControl.Linear("AMOUNT", ModMatrix.AmountParam(s), -1, 1, 200, 2, 0, Formats.SignedPercent);

            // Clicking a source or destination opens the page that owns it.
            ParamControl src = Sources[s], dst = Dests[s];
            src.ClickTarget = () => (ModSource)(int)src.Value switch
            {
                ModSource.Lfo1 or ModSource.Lfo2 or ModSource.Lfo3 => PageKeys.Lfo((int)src.Value - (int)ModSource.Lfo1),
                ModSource.ModEnv => PageKeys.Filter,
                ModSource.AmpEnv => PageKeys.AmpEnv,
                _ => null,
            };
            dst.ClickTarget = () => (ModDest)(int)dst.Value switch
            {
                ModDest.Pitch or ModDest.Level => PageKeys.Osc,
                ModDest.Pan => PageKeys.Fx,
                ModDest.Cutoff or ModDest.Resonance => PageKeys.Filter,
                ModDest.WtPosition or ModDest.FmAmount or ModDest.FmFeedback or ModDest.PulseWidth
                    or ModDest.GrPosition or ModDest.GrSize or ModDest.GrDensity or ModDest.GrSpray => PageKeys.Osc,
                ModDest.Osc2Pitch or ModDest.Osc3Pitch => PageKeys.Osc23,
                _ => null,
            };
        }
    }

    public ParamControl Slot { get; }
    public ParamControl[] Sources { get; } = new ParamControl[ModMatrix.Slots];
    public ParamControl[] Dests { get; } = new ParamControl[ModMatrix.Slots];
    public ParamControl[] Amounts { get; } = new ParamControl[ModMatrix.Slots];

    public int SelectedSlot => (int)Slot.Value;

    /// <summary>Every engine parameter here, for patches (the slot selector is UI-only).</summary>
    public IEnumerable<ParamControl> All => [.. Sources, .. Dests, .. Amounts];

    public bool IsActive(int slot) =>
        (int)Sources[slot].Value != 0 && (int)Dests[slot].Value != 0 && Amounts[slot].Value != 0;

    /// <summary>Active routings from a source (non-zero amount, real destination).</summary>
    public IEnumerable<(ModDest Dest, float Amount)> RoutesFrom(ModSource source)
    {
        for (int s = 0; s < ModMatrix.Slots; s++)
            if (IsActive(s) && (ModSource)(int)Sources[s].Value == source)
                yield return ((ModDest)(int)Dests[s].Value, Amounts[s].Value);
    }

    /// <summary>Short summary for displays: "> CUTOFF +40", "> 3 ROUTES" or "NOT ROUTED".</summary>
    public string DescribeRoutes(ModSource source)
    {
        var routes = RoutesFrom(source).ToList();
        return routes.Count switch
        {
            0 => "NOT ROUTED",
            1 => $"> {ModMatrix.DestCodes[(int)routes[0].Dest]} {Formats.SignedPercent(routes[0].Amount).Item1}",
            _ => $"> {routes.Count} ROUTES",
        };
    }
}

/// <summary>How notes become voices: polyphony, unison stacking, analog drift.</summary>
public sealed class VoiceControls
{
    public ParamControl Polyphony { get; } = ParamControl.Linear("POLY", ParamId.Polyphony, 1, 16, 15, 1, EngineDefaults.Polyphony,
        v => ($"{v:0}", v <= 1 ? "MONO" : "NOTES"));
    public ParamControl Unison { get; } = ParamControl.Linear("UNISON", ParamId.Unison, 1, 8, 7, 1, EngineDefaults.Unison,
        v => ($"{v:0}", v <= 1 ? "OFF" : "PER NOTE"));
    public ParamControl Detune { get; } = ParamControl.Linear("DETUNE", ParamId.UnisonDetune, 0, 100, 100, 2, EngineDefaults.UnisonDetune,
        v => ($"{v:0}", "CENT"));
    public ParamControl Drift { get; } = ParamControl.Linear("DRIFT", ParamId.Drift, 0, 1, 100, 2, EngineDefaults.Drift, Formats.Percent);

    public ParamControl Glide { get; } = ParamControl.Exponential("GLIDE", ParamId.Glide, 0.005f, 2f, 120, 3, EngineDefaults.Glide, Formats.Time, zeroAtStart: true);
    public ParamControl Legato { get; } = ParamControl.Choice("LEGATO", ParamId.Legato, 2, 0,
        i => i == 0 ? ("OFF", "RETRIGGER") : ("ON", "GLIDE IF HELD"));
    public ParamControl VelocitySens { get; } = ParamControl.Linear("VELO", ParamId.VelocitySens, 0, 1, 100, 2, EngineDefaults.VelocitySens, Formats.Percent);
    public ParamControl BendRange { get; } = ParamControl.Linear("BEND", ParamId.BendRange, 0, 24, 24, 1, EngineDefaults.BendRange,
        v => ($"{v:0}", "SEMI +/-"));

    public VoiceControls()
    {
        // POLY leads to how notes are played; the stack knobs lead to where they sit (OUTPUT).
    }

    public IEnumerable<ParamControl> All => [Polyphony, Unison, Detune, Drift, Glide, Legato, VelocitySens, BendRange];
}

/// <summary>Output level and placement, and the effects section.</summary>
public sealed class OutputControls
{
    private static readonly string[] DelayModes = ["STEREO", "PING"];

    public ParamControl Volume { get; } = ParamControl.Linear("VOLUME", ParamId.Osc1Level, 0, 1, 100, 2, EngineDefaults.Osc1Level, Formats.Percent);

    public ParamControl Pan { get; } = ParamControl.Linear("PAN", ParamId.Pan, -1, 1, 100, 2, EngineDefaults.Pan, Formats.Pan);
    public ParamControl Spread { get; } = ParamControl.Linear("SPREAD", ParamId.Spread, 0, 1, 100, 2, EngineDefaults.Spread, Formats.Percent);

    /// <summary>
    /// The effect order (FxChain.Encode). Never on an encoder: the FX page drags effects around.
    /// Not a macro target, and stored in patches by name.
    /// </summary>
    public ParamControl Chain { get; } = ParamControl.Choice("CHAIN", ParamId.FxChain, FxChain.Orders, EngineDefaults.FxChain,
        i => ("CHAIN", FxChain.Describe(i)));

    public ParamControl ChorusMix { get; } = ParamControl.Linear("CHORUS", ParamId.ChorusMix, 0, 1, 100, 2, EngineDefaults.ChorusMix, Formats.Percent);
    public ParamControl DelayMix { get; } = ParamControl.Linear("DELAY", ParamId.DelayMix, 0, 1, 100, 2, EngineDefaults.DelayMix, Formats.Percent);
    public ParamControl ReverbMix { get; } = ParamControl.Linear("REVERB", ParamId.ReverbMix, 0, 1, 100, 2, EngineDefaults.ReverbMix, Formats.Percent);
    public ParamControl TremoloMix { get; } = ParamControl.Linear("TREMOLO", ParamId.TremoloMix, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl DriveMix { get; } = ParamControl.Linear("DRIVE", ParamId.DriveMix, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl PhaserMix { get; } = ParamControl.Linear("PHASER", ParamId.PhaserMix, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl FlangerMix { get; } = ParamControl.Linear("FLANGER", ParamId.FlangerMix, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl CrushMix { get; } = ParamControl.Linear("CRUSH", ParamId.CrushMix, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl EqMix { get; } = ParamControl.Linear("EQ", ParamId.EqMix, 0, 1, 100, 2, 0, Formats.Percent);

    public ParamControl ChorusRate { get; } = ParamControl.Exponential("RATE", ParamId.ChorusRate, 0.05f, 5f, 100, 2, EngineDefaults.ChorusRate, Formats.LfoRate);
    public ParamControl ChorusDepth { get; } = ParamControl.Linear("DEPTH", ParamId.ChorusDepth, 0, 1, 100, 2, EngineDefaults.ChorusDepth, Formats.Percent);

    public ParamControl DelayTime { get; } = ParamControl.Exponential("TIME", ParamId.DelayTime, 0.01f, 2f, 200, 4, EngineDefaults.DelayTime, Formats.Time);
    public ParamControl DelayFeedback { get; } = ParamControl.Linear("FEEDBACK", ParamId.DelayFeedback, 0, 0.95f, 95, 2, EngineDefaults.DelayFeedback, Formats.Percent);
    public ParamControl DelayTone { get; } = ParamControl.Exponential("TONE", ParamId.DelayTone, 300f, 20000f, 120, 2, EngineDefaults.DelayTone, Formats.Hertz);
    public ParamControl DelayMode { get; } = ParamControl.Choice("MODE", ParamId.DelayMode, DelayModes, (int)EngineDefaults.Delay);
    public ParamControl DelaySync { get; } = ParamControl.Choice("SYNC", ParamId.DelaySync, 2, 0, i => (i == 0 ? "OFF" : "ON", "TEMPO SYNC"));
    public ParamControl DelayDivision { get; } = ParamControl.Choice("TIME", ParamId.DelayDivision, NoteDivisions.Names.Length,
        EngineDefaults.DelayDivision, i => Formats.Division(i));

    /// <summary>What the delay TIME knob edits: seconds, or a note length when synced (clicking TIME toggles).</summary>
    public ParamControl DelayTimeControl => DelaySync.Value >= 0.5f ? DelayDivision : DelayTime;

    /// <summary>Delay time in seconds, synced or not.</summary>
    public float DelaySeconds(float bpm) => DelaySync.Value >= 0.5f ? NoteDivisions.Seconds((int)DelayDivision.Value, bpm) : DelayTime.Value;

    public ParamControl ReverbDecay { get; } = ParamControl.Exponential("DECAY", ParamId.ReverbDecay, 0.2f, 30f, 200, 4, EngineDefaults.ReverbDecay, Formats.Time);
    public ParamControl ReverbSize { get; } = ParamControl.Linear("SIZE", ParamId.ReverbSize, 0, 1, 100, 2, EngineDefaults.ReverbSize, Formats.Percent);
    public ParamControl ReverbDamp { get; } = ParamControl.Linear("DAMP", ParamId.ReverbDamp, 0, 1, 100, 2, EngineDefaults.ReverbDamp, Formats.Percent);
    public ParamControl ReverbPredelay { get; } = ParamControl.Linear("PREDELAY", ParamId.ReverbPredelay, 0, 0.25f, 125, 2, EngineDefaults.ReverbPredelay, Formats.Time);

    public ParamControl TremoloRate { get; } = ParamControl.Exponential("RATE", ParamId.TremoloRate, 0.1f, 20f, 120, 2, EngineDefaults.TremoloRate, Formats.LfoRate);
    public ParamControl TremoloSync { get; } = ParamControl.Choice("SYNC", ParamId.TremoloSync, 2, 0, i => (i == 0 ? "OFF" : "ON", "TEMPO SYNC"));
    public ParamControl TremoloDivision { get; } = ParamControl.Choice("RATE", ParamId.TremoloDivision, NoteDivisions.Names.Length,
        EngineDefaults.TremoloDivision, i => Formats.Division(i));
    public ParamControl TremoloShape { get; } = ParamControl.Choice("SHAPE", ParamId.TremoloShape, ["SINE", "TRI", "SQUARE"], 0);
    public ParamControl TremoloWidth { get; } = ParamControl.Linear("WIDTH", ParamId.TremoloWidth, 0, 1, 100, 2, EngineDefaults.TremoloWidth,
        w => w >= 0.995f ? ("PAN", "AUTO-PAN") : Formats.Percent(w));

    /// <summary>What the tremolo RATE knob edits: Hz, or a note length when synced (clicking RATE toggles).</summary>
    public ParamControl TremoloRateControl => TremoloSync.Value >= 0.5f ? TremoloDivision : TremoloRate;

    public float TremoloHz(float bpm) => TremoloSync.Value >= 0.5f ? 1f / NoteDivisions.Seconds((int)TremoloDivision.Value, bpm) : TremoloRate.Value;

    public ParamControl DriveGain { get; } = ParamControl.Linear("GAIN", ParamId.DriveGain, 0, 36, 72, 2, EngineDefaults.DriveGain, Formats.Decibels);
    public ParamControl DriveTone { get; } = ParamControl.Exponential("TONE", ParamId.DriveTone, 500f, 20000f, 120, 2, EngineDefaults.DriveTone, Formats.Hertz);
    public ParamControl DriveShape { get; } = ParamControl.Choice("TYPE", ParamId.DriveShape, ["SOFT", "HARD", "TUBE", "FOLD"], 0);

    public ParamControl PhaserRate { get; } = ParamControl.Exponential("RATE", ParamId.PhaserRate, 0.02f, 10f, 120, 2, EngineDefaults.PhaserRate, Formats.LfoRate);
    public ParamControl PhaserDepth { get; } = ParamControl.Linear("DEPTH", ParamId.PhaserDepth, 0, 1, 100, 2, EngineDefaults.PhaserDepth, Formats.Percent);
    public ParamControl PhaserFeedback { get; } = ParamControl.Linear("FEEDBACK", ParamId.PhaserFeedback, 0, 0.9f, 90, 2, EngineDefaults.PhaserFeedback, Formats.Percent);
    public ParamControl PhaserStages { get; } = ParamControl.Linear("STAGES", ParamId.PhaserStages, 2, 12, 5, 1, EngineDefaults.PhaserStages, v => ($"{v:0}", "STAGES"));

    public ParamControl FlangerRate { get; } = ParamControl.Exponential("RATE", ParamId.FlangerRate, 0.02f, 10f, 120, 2, EngineDefaults.FlangerRate, Formats.LfoRate);
    public ParamControl FlangerDepth { get; } = ParamControl.Linear("DEPTH", ParamId.FlangerDepth, 0, 1, 100, 2, EngineDefaults.FlangerDepth, Formats.Percent);
    public ParamControl FlangerFeedback { get; } = ParamControl.Linear("FEEDBACK", ParamId.FlangerFeedback, -0.95f, 0.95f, 38, 1, EngineDefaults.FlangerFeedback, Formats.SignedPercent);
    public ParamControl FlangerDelay { get; } = ParamControl.Exponential("DELAY", ParamId.FlangerDelay, 0.3f, 10f, 100, 2, EngineDefaults.FlangerDelay, Formats.Milliseconds);

    public ParamControl CrushBits { get; } = ParamControl.Linear("BITS", ParamId.CrushBits, 1, 16, 30, 2, EngineDefaults.CrushBits, Formats.Bits);
    public ParamControl CrushRate { get; } = ParamControl.Exponential("RATE", ParamId.CrushRate, 500f, 48000f, 120, 2, EngineDefaults.CrushRate, Formats.Hertz);
    public ParamControl CrushNoise { get; } = ParamControl.Linear("NOISE", ParamId.CrushNoise, 0, 1, 100, 2, EngineDefaults.CrushNoise, Formats.Percent);

    public ParamControl EqLow { get; } = ParamControl.Linear("LOW", ParamId.EqLow, -15, 15, 60, 2, 0, Formats.Decibels);
    public ParamControl EqMid { get; } = ParamControl.Linear("MID", ParamId.EqMid, -15, 15, 60, 2, 0, Formats.Decibels);
    public ParamControl EqMidFreq { get; } = ParamControl.Exponential("FREQ", ParamId.EqMidFreq, 100f, 10000f, 120, 2, EngineDefaults.EqMidFreq, Formats.Hertz);
    public ParamControl EqHigh { get; } = ParamControl.Linear("HIGH", ParamId.EqHigh, -15, 15, 60, 2, 0, Formats.Decibels);

    // Fine tuning. The ranges are chosen so each default (the neutral setting) falls exactly on a step.
    private static ParamControl LowCut(ParamId id) =>
        ParamControl.Exponential("LOW CUT", id, 20f, 1000f, 80, 2, 0f, hz => hz <= 0 ? ("OFF", "") : Formats.Hertz(hz), zeroAtStart: true);

    public ParamControl ReverbDiffusion { get; } = ParamControl.Linear("DIFFUSE", ParamId.ReverbDiffusion, 0, 1, 100, 2, EngineDefaults.ReverbDiffusion, Formats.Percent);
    public ParamControl ReverbWidth { get; } = ParamControl.Linear("WIDTH", ParamId.ReverbWidth, 0, 1.5f, 75, 1, EngineDefaults.ReverbWidth, Formats.Percent);
    public ParamControl ReverbLowCut { get; } = LowCut(ParamId.ReverbLowCut);
    public ParamControl ReverbHighCut { get; } = ParamControl.Exponential("HIGH CUT", ParamId.ReverbHighCut, 1000f, 20000f, 90, 2, EngineDefaults.ReverbHighCut, Formats.HighCut);
    public ParamControl ReverbBass { get; } = ParamControl.Linear("BASS", ParamId.ReverbBass, 0.25f, 2f, 35, 1, EngineDefaults.ReverbBass, v => ($"{v:0.00}", "X DECAY"));
    public ParamControl ReverbEarly { get; } = ParamControl.Linear("EARLY", ParamId.ReverbEarly, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl ReverbMod { get; } = ParamControl.Linear("MOD", ParamId.ReverbMod, 0, 1, 100, 2, EngineDefaults.ReverbMod, Formats.Percent);
    public ParamControl ReverbModRate { get; } = ParamControl.Exponential("MOD RATE", ParamId.ReverbModRate, 0.037f, 3.7f, 100, 2, EngineDefaults.ReverbModRate, Formats.LfoRate);
    public ParamControl ReverbShimmer { get; } = ParamControl.Linear("SHIMMER", ParamId.ReverbShimmer, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl ReverbDuck { get; } = ParamControl.Linear("DUCK", ParamId.ReverbDuck, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl ReverbFreeze { get; } = ParamControl.Choice("FREEZE", ParamId.ReverbFreeze, 2, 0, i => (i == 0 ? "OFF" : "ON", "HOLD TAIL"));

    public ParamControl DelayLowCut { get; } = LowCut(ParamId.DelayLowCut);
    public ParamControl DelayWidth { get; } = ParamControl.Linear("WIDTH", ParamId.DelayWidth, 0, 1, 100, 2, EngineDefaults.DelayWidth, Formats.Percent);
    public ParamControl DelayOffset { get; } = ParamControl.Linear("OFFSET", ParamId.DelayOffset, -0.5f, 0.5f, 100, 1, 0, Formats.SignedPercent);
    public ParamControl DelayDiffusion { get; } = ParamControl.Linear("DIFFUSE", ParamId.DelayDiffusion, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl DelayDrive { get; } = ParamControl.Linear("DRIVE", ParamId.DelayDrive, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl DelayDuck { get; } = ParamControl.Linear("DUCK", ParamId.DelayDuck, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl DelayMod { get; } = ParamControl.Linear("MOD", ParamId.DelayMod, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl DelayModRate { get; } = ParamControl.Exponential("MOD RATE", ParamId.DelayModRate, 0.05f, 5f, 100, 2, EngineDefaults.DelayModRate, Formats.LfoRate);

    public ParamControl ChorusDelay { get; } = ParamControl.Linear("DELAY", ParamId.ChorusDelay, 2, 30, 56, 1, EngineDefaults.ChorusDelay, Formats.Milliseconds);
    public ParamControl ChorusVoices { get; } = ParamControl.Linear("VOICES", ParamId.ChorusVoices, 1, 3, 2, 1, EngineDefaults.ChorusVoices, v => ($"{v:0}", "PER SIDE"));
    public ParamControl ChorusFeedback { get; } = ParamControl.Linear("FEEDBACK", ParamId.ChorusFeedback, 0, 0.9f, 90, 2, 0, Formats.Percent);
    public ParamControl ChorusWidth { get; } = ParamControl.Linear("WIDTH", ParamId.ChorusWidth, 0, 1, 100, 2, EngineDefaults.ChorusWidth, Formats.Percent);
    public ParamControl ChorusLowCut { get; } = LowCut(ParamId.ChorusLowCut);

    public ParamControl TremoloSkew { get; } = ParamControl.Linear("SKEW", ParamId.TremoloSkew, 0.05f, 0.95f, 90, 2, EngineDefaults.TremoloSkew, Formats.Percent);
    public ParamControl TremoloSmooth { get; } = ParamControl.Exponential("SMOOTH", ParamId.TremoloSmooth, 0.0005f, 0.128f, 80, 2, EngineDefaults.TremoloSmooth, Formats.Time);

    public ParamControl DriveLowCut { get; } = LowCut(ParamId.DriveLowCut);
    public ParamControl DriveBias { get; } = ParamControl.Linear("BIAS", ParamId.DriveBias, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl DriveOutput { get; } = ParamControl.Linear("OUTPUT", ParamId.DriveOutput, -24, 24, 96, 2, 0, Formats.Decibels);

    public ParamControl PhaserFreq { get; } = ParamControl.Exponential("FREQ", ParamId.PhaserFreq, 50f, 3200f, 120, 2, EngineDefaults.PhaserFreq, Formats.Hertz);
    public ParamControl PhaserWidth { get; } = ParamControl.Linear("WIDTH", ParamId.PhaserWidth, 0, 1, 100, 2, EngineDefaults.PhaserWidth, Formats.Percent);
    public ParamControl PhaserSync { get; } = ParamControl.Choice("SYNC", ParamId.PhaserSync, 2, 0, i => (i == 0 ? "OFF" : "ON", "TEMPO SYNC"));
    public ParamControl PhaserDivision { get; } = ParamControl.Choice("RATE", ParamId.PhaserDivision, NoteDivisions.Names.Length,
        EngineDefaults.SweepDivision, i => Formats.Division(i));
    /// <summary>What the phaser RATE knob edits: Hz, or a note length when synced (clicking RATE toggles).</summary>
    public ParamControl PhaserRateControl => PhaserSync.Value >= 0.5f ? PhaserDivision : PhaserRate;

    public ParamControl FlangerWidth { get; } = ParamControl.Linear("WIDTH", ParamId.FlangerWidth, 0, 1, 100, 2, EngineDefaults.FlangerWidth, Formats.Percent);
    public ParamControl FlangerTone { get; } = ParamControl.Exponential("TONE", ParamId.FlangerTone, 500f, 20000f, 90, 2, EngineDefaults.FlangerTone, Formats.HighCut);
    public ParamControl FlangerLowCut { get; } = LowCut(ParamId.FlangerLowCut);
    public ParamControl FlangerSync { get; } = ParamControl.Choice("SYNC", ParamId.FlangerSync, 2, 0, i => (i == 0 ? "OFF" : "ON", "TEMPO SYNC"));
    public ParamControl FlangerDivision { get; } = ParamControl.Choice("RATE", ParamId.FlangerDivision, NoteDivisions.Names.Length,
        EngineDefaults.SweepDivision, i => Formats.Division(i));
    /// <summary>What the flanger RATE knob edits: Hz, or a note length when synced (clicking RATE toggles).</summary>
    public ParamControl FlangerRateControl => FlangerSync.Value >= 0.5f ? FlangerDivision : FlangerRate;

    public ParamControl CrushJitter { get; } = ParamControl.Linear("JITTER", ParamId.CrushJitter, 0, 1, 100, 2, 0, Formats.Percent);
    public ParamControl CrushTone { get; } = ParamControl.Exponential("TONE", ParamId.CrushTone, 500f, 20000f, 90, 2, EngineDefaults.CrushTone, Formats.HighCut);

    public ParamControl EqLowFreq { get; } = ParamControl.Exponential("LOW HZ", ParamId.EqLowFreq, 50f, 450f, 80, 2, EngineDefaults.EqLowFreq, Formats.Hertz);
    public ParamControl EqMidQ { get; } = ParamControl.Exponential("MID Q", ParamId.EqMidQ, 0.3f, 8.1f, 90, 2, EngineDefaults.EqMidQ, q => ($"{q:0.0#}", q < 0.7f ? "WIDE" : q > 2.5f ? "NARROW" : "Q"));
    public ParamControl EqHighFreq { get; } = ParamControl.Exponential("HIGH HZ", ParamId.EqHighFreq, 1600f, 15625f, 100, 2, EngineDefaults.EqHighFreq, Formats.Hertz);

    /// <summary>Opens the second page of REVERB and DELAY.</summary>
    public ParamControl ReverbMore { get; } = MoreButton(FxChain.Reverb);
    public ParamControl DelayMore { get; } = MoreButton(FxChain.Delay);

    private static ParamControl MoreButton(int effect)
    {
        ParamControl more = ParamControl.Button("MORE", () => ("MORE", "PAGE 2"));
        more.ClickTarget = () => PageKeys.FxMore(effect);
        return more;
    }

    public OutputControls()
    {
        for (int fx = 0; fx < FxChain.Count; fx++)
        {
            string page = FxChain.Names[fx]; // each effect's page is titled with its name
            MixOf(fx).ClickTarget = () => page;
        }
    }

    /// <summary>Every patch parameter here except <see cref="Chain"/> (which is no macro target).</summary>
    public IEnumerable<ParamControl> All =>
    [
        Volume, Pan, Spread, ChorusMix, DelayMix, ReverbMix, ChorusRate, ChorusDepth,
        DelayTime, DelayFeedback, DelayTone, DelayMode, DelaySync, DelayDivision, ReverbDecay, ReverbSize, ReverbDamp, ReverbPredelay,
        TremoloMix, TremoloRate, TremoloSync, TremoloDivision, TremoloShape, TremoloWidth,
        DriveMix, DriveGain, DriveTone, DriveShape,
        PhaserMix, PhaserRate, PhaserDepth, PhaserFeedback, PhaserStages,
        FlangerMix, FlangerRate, FlangerDepth, FlangerFeedback, FlangerDelay,
        CrushMix, CrushBits, CrushRate, CrushNoise,
        EqMix, EqLow, EqMid, EqMidFreq, EqHigh,
        ReverbDiffusion, ReverbWidth, ReverbLowCut, ReverbHighCut, ReverbBass, ReverbEarly, ReverbMod, ReverbModRate, ReverbShimmer, ReverbDuck, ReverbFreeze,
        DelayLowCut, DelayWidth, DelayOffset, DelayDiffusion, DelayDrive, DelayDuck, DelayMod, DelayModRate,
        ChorusDelay, ChorusVoices, ChorusFeedback, ChorusWidth, ChorusLowCut,
        TremoloSkew, TremoloSmooth, DriveLowCut, DriveBias, DriveOutput,
        PhaserFreq, PhaserWidth, PhaserSync, PhaserDivision, FlangerWidth, FlangerTone, FlangerLowCut, FlangerSync, FlangerDivision,
        CrushJitter, CrushTone, EqLowFreq, EqMidQ, EqHighFreq,
    ];

    /// <summary>The setting shown next to an effect's mix on the FX page.</summary>
    public ParamControl MainOf(int effect) => effect switch
    {
        FxChain.Chorus => ChorusDepth,
        FxChain.Delay => DelayTimeControl,
        FxChain.Tremolo => TremoloRateControl,
        FxChain.Drive => DriveGain,
        FxChain.Phaser => PhaserRateControl,
        FxChain.Flanger => FlangerRateControl,
        FxChain.Crush => CrushBits,
        FxChain.Eq => EqMidFreq,
        _ => ReverbDecay,
    };

    /// <summary>Mix control of an effect (an FxChain id).</summary>
    public ParamControl MixOf(int effect) => effect switch
    {
        FxChain.Chorus => ChorusMix,
        FxChain.Delay => DelayMix,
        FxChain.Tremolo => TremoloMix,
        FxChain.Drive => DriveMix,
        FxChain.Phaser => PhaserMix,
        FxChain.Flanger => FlangerMix,
        FxChain.Crush => CrushMix,
        FxChain.Eq => EqMix,
        _ => ReverbMix,
    };

    /// <summary>What an effect's MIX knob is called: DEPTH for tremolo, AMOUNT for EQ (it scales the gains), MIX otherwise.</summary>
    public static string MixLabel(int effect) => effect switch
    {
        FxChain.Tremolo => "DEPTH",
        FxChain.Eq => "AMOUNT",
        _ => "MIX",
    };

    /// <summary>Everything a preset of this effect sets (all its controls except the mix).</summary>
    public ParamControl[] SettingsOf(int effect) => effect switch
    {
        FxChain.Chorus => [ChorusRate, ChorusDepth, ChorusDelay, ChorusVoices, ChorusFeedback, ChorusWidth, ChorusLowCut],
        FxChain.Delay => [DelaySync, DelayTime, DelayDivision, DelayFeedback, DelayTone, DelayMode,
            DelayLowCut, DelayWidth, DelayOffset, DelayDiffusion, DelayDrive, DelayDuck, DelayMod, DelayModRate],
        FxChain.Tremolo => [TremoloSync, TremoloRate, TremoloDivision, TremoloShape, TremoloWidth, TremoloSkew, TremoloSmooth],
        FxChain.Drive => [DriveGain, DriveTone, DriveShape, DriveLowCut, DriveBias, DriveOutput],
        FxChain.Phaser => [PhaserSync, PhaserRate, PhaserDivision, PhaserDepth, PhaserFeedback, PhaserStages, PhaserFreq, PhaserWidth],
        FxChain.Flanger => [FlangerSync, FlangerRate, FlangerDivision, FlangerDepth, FlangerFeedback, FlangerDelay, FlangerWidth, FlangerTone, FlangerLowCut],
        FxChain.Crush => [CrushBits, CrushRate, CrushNoise, CrushJitter, CrushTone],
        FxChain.Eq => [EqLow, EqMid, EqMidFreq, EqHigh, EqLowFreq, EqMidQ, EqHighFreq],
        _ => [ReverbDecay, ReverbSize, ReverbDamp, ReverbPredelay, ReverbDiffusion, ReverbWidth, ReverbLowCut, ReverbHighCut,
            ReverbBass, ReverbEarly, ReverbMod, ReverbModRate, ReverbShimmer, ReverbDuck, ReverbFreeze],
    };

    /// <summary>The eight knobs of an effect's own page. The first bank is the main settings, the second fine tuning.</summary>
    public ParamControl?[] PageControls(int effect) => effect switch
    {
        FxChain.Chorus => [ChorusRate, ChorusDepth, ChorusDelay, ChorusVoices, ChorusFeedback, ChorusWidth, ChorusLowCut, ChorusMix],
        FxChain.Delay => [DelayTimeControl, DelayFeedback, DelayTone, DelayMode, DelayLowCut, DelayWidth, DelayMore, DelayMix],
        FxChain.Tremolo => [TremoloRateControl, TremoloShape, TremoloWidth, TremoloMix, TremoloSkew, TremoloSmooth, null, null],
        FxChain.Drive => [DriveGain, DriveTone, DriveShape, DriveMix, DriveLowCut, DriveBias, DriveOutput, null],
        FxChain.Phaser => [PhaserRateControl, PhaserDepth, PhaserFeedback, PhaserStages, PhaserFreq, PhaserWidth, null, PhaserMix],
        FxChain.Flanger => [FlangerRateControl, FlangerDepth, FlangerFeedback, FlangerDelay, FlangerWidth, FlangerTone, FlangerLowCut, FlangerMix],
        FxChain.Crush => [CrushBits, CrushRate, CrushNoise, CrushMix, CrushJitter, CrushTone, null, null],
        FxChain.Eq => [EqLow, EqMid, EqMidFreq, EqHigh, EqLowFreq, EqMidQ, EqHighFreq, EqMix],
        _ => [ReverbDecay, ReverbSize, ReverbDamp, ReverbPredelay, ReverbDiffusion, ReverbWidth, ReverbMore, ReverbMix],
    };

    /// <summary>The knobs of an effect's second page, or null if it has none.</summary>
    public ParamControl?[]? MoreControls(int effect) => effect switch
    {
        FxChain.Delay => [DelayOffset, DelayDiffusion, DelayDrive, DelayDuck, DelayMod, DelayModRate, null, null],
        FxChain.Reverb => [ReverbLowCut, ReverbHighCut, ReverbBass, ReverbEarly, ReverbMod, ReverbModRate, ReverbShimmer, ReverbDuck],
        _ => null,
    };

    /// <summary>
    /// True for the half of a synced pair that isn't in use (TIME while synced, the note length while
    /// free): it isn't heard, so presets leave it alone.
    /// </summary>
    public bool IsIdle(ParamControl control)
    {
        foreach (var (sync, free, division) in new[]
        {
            (DelaySync, DelayTime, DelayDivision), (TremoloSync, TremoloRate, TremoloDivision),
            (PhaserSync, PhaserRate, PhaserDivision), (FlangerSync, FlangerRate, FlangerDivision),
        })
        {
            if (control == free) return sync.Value >= 0.5f;
            if (control == division) return sync.Value < 0.5f;
        }
        return false;
    }
}
