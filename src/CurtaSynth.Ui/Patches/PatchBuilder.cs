using CurtaSynth.Core;
using Setting = (CurtaSynth.Core.ParamId Id, float Value);

namespace CurtaSynth.Ui.Patches;

/// <summary>
/// Shorthand for writing factory patches as differences from INIT. Each helper returns a group
/// of settings to spread into a patch; a later setting wins over an earlier one.
/// </summary>
internal static class PatchBuilder
{
    public static PatchFile Patch(string name, Setting[] values, string? wavetable = null, string? source = null, string? sample = null)
    {
        var file = new PatchFile { Name = name };
        foreach (var (id, value) in values) file.Params[id.ToString()] = value;
        if (wavetable is not null) file.Content[nameof(ParamId.WtTable)] = wavetable;
        if (source is not null) file.Content[nameof(ParamId.GrSource)] = source;
        if (sample is not null) file.Content[nameof(ParamId.SmpSource)] = sample;
        return file;
    }

    // ---- shared settings for the sample-based patches (Factory samples, see content/Samples/Stock) ----

    /// <summary>A played instrument: the SAMPLER on a multisample set, the recording's own decay, a short release.</summary>
    public static Setting[] Instrument(float release, float reverb, params Setting[] extra) =>
    [
        (ParamId.OscModel, (int)OscModel.Sampler),
        (ParamId.AmpAttack, 0.001f), (ParamId.AmpDecay, 1f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, release),
        (ParamId.Spread, 0.2f), (ParamId.ReverbMix, reverb), (ParamId.ReverbDecay, 3f), (ParamId.VelocitySens, 0.6f),
        .. extra,
    ];

    /// <summary>A pad on a looping texture or sustained instrument: slow attack, long release, room.</summary>
    public static Setting[] SampledPad(float attack, float release, float reverb, params Setting[] extra) =>
    [
        (ParamId.OscModel, (int)OscModel.Sampler), (ParamId.SmpLoop, 1),
        (ParamId.AmpAttack, attack), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, release),
        (ParamId.Spread, 0.6f), (ParamId.ChorusMix, 0.25f), (ParamId.ReverbMix, reverb), (ParamId.ReverbDecay, 6f), (ParamId.ReverbSize, 0.85f),
        .. extra,
    ];

    /// <summary>A granular soundscape: overlapping grains, slow swell, a big space.</summary>
    public static Setting[] Grains(float position, float size, float density, float spray, float scan, float pitchRandom,
        float reverb, params Setting[] extra) =>
    [
        (ParamId.OscModel, (int)OscModel.Granular), (ParamId.GrPosition, position), (ParamId.GrSize, size), (ParamId.GrDensity, density),
        (ParamId.GrSpray, spray), (ParamId.GrScan, scan), (ParamId.GrPitchRandom, pitchRandom),
        (ParamId.AmpAttack, 1.5f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 4f),
        (ParamId.Spread, 0.9f), (ParamId.ReverbMix, reverb), (ParamId.ReverbDecay, 8f), (ParamId.ReverbSize, 0.9f),
        .. extra,
    ];

    // ---- oscillators ---------------------------------------------------------------------------

    public static Setting[] Osc1(Waveform wave, float level = 1f, float pulseWidth = 0.5f) =>
        [(ParamId.OscModel, (int)OscModel.Analog), (ParamId.Osc1Waveform, (int)wave), (ParamId.Osc1Mix, level), (ParamId.Osc1PulseWidth, pulseWidth)];

    public static Setting[] Osc2(Waveform wave, float cents, float level, OscMod mod = OscMod.Off, float pulseWidth = 0.5f) =>
        [(ParamId.Osc2Wave, (int)wave), (ParamId.Osc2Pitch, cents), (ParamId.Osc2Level, level), (ParamId.Osc2Mod, (int)mod), (ParamId.Osc2PulseWidth, pulseWidth)];

    public static Setting[] Osc3(Waveform wave, float cents, float level, OscMod mod = OscMod.Off, float pulseWidth = 0.5f) =>
        [(ParamId.Osc3Wave, (int)wave), (ParamId.Osc3Pitch, cents), (ParamId.Osc3Level, level), (ParamId.Osc3Mod, (int)mod), (ParamId.Osc3PulseWidth, pulseWidth)];

    public static Setting[] Wavetable(float position) => [(ParamId.OscModel, (int)OscModel.Wavetable), (ParamId.WtPosition, position)];

    public static Setting[] Unison(int voices, float cents) => [(ParamId.Unison, voices), (ParamId.UnisonDetune, cents)];

    /// <summary>FM model. <paramref name="algorithm"/> is numbered 1..8 as on the FM page.</summary>
    public static Setting[] Fm(int algorithm, float feedback = 0f) =>
        [(ParamId.OscModel, (int)OscModel.Fm), (ParamId.FmAlgorithm, algorithm - 1), (ParamId.FmFeedback, feedback)];

    /// <summary>One FM operator (1..4): a ratio from FmAlgorithms.Ratios, level, decay in seconds and sustain.</summary>
    public static Setting[] Op(int op, float ratio, float level, float decay = 1f, float sustain = 1f) =>
        [(ParamId.FmRatio1 + op - 1, ratio), (ParamId.FmLevel1 + op - 1, level), (ParamId.FmDecay1 + op - 1, decay), (ParamId.FmSustain1 + op - 1, sustain)];

    // ---- shaping -------------------------------------------------------------------------------

    public static Setting[] Amp(float attack, float decay, float sustain, float release) =>
        [(ParamId.AmpAttack, attack), (ParamId.AmpDecay, decay), (ParamId.AmpSustain, sustain), (ParamId.AmpRelease, release)];

    public static Setting[] Filter(FilterType type, float cutoff, float resonance = 0f, float drive = 0f) =>
        [(ParamId.FilterType, (int)type), (ParamId.FilterCutoff, cutoff), (ParamId.FilterResonance, resonance), (ParamId.FilterDrive, drive)];

    /// <summary>Mod envelope → cutoff (matrix slot 1); amount 1 = five octaves.</summary>
    public static Setting[] FilterEnv(float attack, float decay, float sustain, float release, float amount) =>
        [.. ModEnv(attack, decay, sustain, release), (ParamId.Mod1Amount, amount)];

    public static Setting[] ModEnv(float attack, float decay, float sustain, float release) =>
        [(ParamId.ModEnvAttack, attack), (ParamId.ModEnvDecay, decay), (ParamId.ModEnvSustain, sustain), (ParamId.ModEnvRelease, release)];

    /// <summary>LFO 1 → pitch (matrix slot 2); amount 0.01 = about a quarter of a semitone each way.</summary>
    public static Setting[] Vibrato(float rate, float amount) => [(ParamId.Lfo1Rate, rate), (ParamId.Mod2Amount, amount)];

    /// <summary>A matrix slot (1..8). Slots 1–6 hold INIT's pre-wired routings, so 7 and 8 are the free ones.</summary>
    public static Setting[] Route(int slot, ModSource source, ModDest dest, float amount) =>
        [(ModMatrix.SourceParam(slot - 1), (int)source), (ModMatrix.DestParam(slot - 1), (int)dest), (ModMatrix.AmountParam(slot - 1), amount)];

    public static Setting[] Lfo(int lfo, LfoShape shape, float rate) =>
        [(ModMatrix.LfoParam(lfo - 1, 0), (int)shape), (ModMatrix.LfoParam(lfo - 1, 1), rate)];

    /// <summary>An LFO locked to the tempo, one cycle per <paramref name="division"/> (a NoteDivisions name).</summary>
    public static Setting[] SyncedLfo(int lfo, LfoShape shape, string division) =>
        [(ModMatrix.LfoParam(lfo - 1, 0), (int)shape), (ParamId.Lfo1Sync + lfo - 1, 1), (ParamId.Lfo1Division + lfo - 1, Division(division))];

    /// <summary>One note at a time, sliding between overlapping notes.</summary>
    public static Setting[] Mono(float glide) => [(ParamId.Polyphony, 1), (ParamId.Legato, 1), (ParamId.Glide, glide)];

    public static Setting[] Arp(ArpMode mode, string division, int octaves, float gate) =>
        [(ParamId.ArpMode, (int)mode), (ParamId.ArpDivision, Division(division)), (ParamId.ArpOctaves, octaves), (ParamId.ArpGate, gate)];

    // ---- effects -------------------------------------------------------------------------------

    public static Setting[] Chorus(float mix, float rate = EngineDefaults.ChorusRate, float depth = EngineDefaults.ChorusDepth) =>
        [(ParamId.ChorusMix, mix), (ParamId.ChorusRate, rate), (ParamId.ChorusDepth, depth)];

    public static Setting[] Reverb(float mix, float decay, float size = EngineDefaults.ReverbSize) =>
        [(ParamId.ReverbMix, mix), (ParamId.ReverbDecay, decay), (ParamId.ReverbSize, size)];

    public static Setting[] SyncedDelay(float mix, string division, float feedback, float tone = EngineDefaults.DelayTone) =>
        [(ParamId.DelayMix, mix), (ParamId.DelaySync, 1), (ParamId.DelayDivision, Division(division)), (ParamId.DelayFeedback, feedback), (ParamId.DelayTone, tone)];

    public static Setting[] Drive(float mix, float gain, float tone, DriveShape shape) =>
        [(ParamId.DriveMix, mix), (ParamId.DriveGain, gain), (ParamId.DriveTone, tone), (ParamId.DriveShape, (int)shape)];

    public static Setting[] Tremolo(float mix, float rate, float width = 0f) =>
        [(ParamId.TremoloMix, mix), (ParamId.TremoloRate, rate), (ParamId.TremoloWidth, width)];

    /// <summary>A square tremolo locked to the tempo: a rhythmic gate.</summary>
    public static Setting[] Gate(float mix, string division) =>
        [(ParamId.TremoloMix, mix), (ParamId.TremoloSync, 1), (ParamId.TremoloDivision, Division(division)), (ParamId.TremoloShape, (int)TremoloShape.Square)];

    public static Setting[] Phaser(float mix, float rate, float depth, float feedback, int stages = EngineDefaults.PhaserStages) =>
        [(ParamId.PhaserMix, mix), (ParamId.PhaserRate, rate), (ParamId.PhaserDepth, depth), (ParamId.PhaserFeedback, feedback), (ParamId.PhaserStages, stages)];

    public static Setting[] Crush(float mix, float bits, float rate, float noise = 0f) =>
        [(ParamId.CrushMix, mix), (ParamId.CrushBits, bits), (ParamId.CrushRate, rate), (ParamId.CrushNoise, noise)];

    /// <summary>Output volume; INIT is 0.5. Used to keep the factory patches about equally loud.</summary>
    public static Setting Volume(float level) => (ParamId.Osc1Level, level);

    private static int Division(string name)
    {
        int index = Array.IndexOf(NoteDivisions.Names, name);
        return index >= 0 ? index : throw new ArgumentException($"Unknown note division {name}.");
    }
}
