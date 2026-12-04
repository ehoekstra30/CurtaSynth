using CurtaSynth.Core;

namespace CurtaSynth.Ui.Patches;

/// <summary>
/// Built-in presets, written as differences from INIT, exactly as a saved patch file would be.
/// The first few show off each synthesis model; the rest are stock instruments, pads and grain
/// soundscapes built on the Factory samples (content/Samples/Stock, installed into the
/// user's Samples folder). Samples are referenced by name; a missing one loads as a warning.
/// </summary>
public static class FactoryPatches
{
    /// <summary>Read-only factory banks, in browsing order. FACTORY also holds INIT.</summary>
    public static readonly string[] Banks = [PatchLibrary.FactoryBank, "KEYS+WINDS", "STRINGS", "TUNED PERC", "PADS", "GRAINS", "NATURE"];

    private static readonly Dictionary<string, string> BankByName = new()
    {
        ["PIANO"] = "KEYS+WINDS", ["FM PIANO"] = "KEYS+WINDS", ["HARPSICHORD"] = "KEYS+WINDS", ["CHURCH ORGAN"] = "KEYS+WINDS",
        ["CHAPEL ORGAN"] = "KEYS+WINDS", ["RECORDER"] = "KEYS+WINDS", ["OCARINA"] = "KEYS+WINDS",
        ["NYLON GUITAR"] = "STRINGS", ["HARP"] = "STRINGS", ["STRUMSTICK"] = "STRINGS", ["DAN TRANH"] = "STRINGS",
        ["PSALTERY"] = "STRINGS",
        ["MARIMBA"] = "TUNED PERC", ["XYLOPHONE"] = "TUNED PERC", ["BALAFON"] = "TUNED PERC", ["VIBRAPHONE"] = "TUNED PERC",
        ["GLOCKENSPIEL"] = "TUNED PERC", ["TUBULAR BELLS"] = "TUNED PERC", ["HAND CHIMES"] = "TUNED PERC", ["KALIMBA"] = "TUNED PERC",
        ["MBIRA"] = "TUNED PERC",
        ["FORMANT PAD"] = "PADS", ["WARM STRINGS"] = "PADS", ["DARK PAD"] = "PADS", ["SUPERSAW AIR"] = "PADS",
        ["SWEEP PAD"] = "PADS", ["GLASS PAD"] = "PADS", ["CHOIR"] = "PADS", ["TAPE PAD"] = "PADS",
        ["DEEP DRONE"] = "PADS", ["SHIMMER"] = "PADS", ["BOWED METAL"] = "PADS", ["WINE GLASS"] = "PADS",
        ["BOWED VIBES"] = "PADS", ["OCARINA AIR"] = "PADS", ["ORGAN HAZE"] = "PADS",
        ["GRAIN CLOUD"] = "GRAINS", ["VOX DRIFT"] = "GRAINS", ["CHOIR GRAINS"] = "GRAINS", ["GLASS DUST"] = "GRAINS",
        ["PIANO DUST"] = "GRAINS", ["FROZEN BELLS"] = "GRAINS", ["METAL DRONE"] = "GRAINS", ["SHIMMER CLOUD"] = "GRAINS",
        ["GLASS HALO"] = "GRAINS", ["MBIRA RAIN"] = "GRAINS", ["GONG BLOOM"] = "GRAINS", ["PSALTERY MIST"] = "GRAINS",
        ["NIGHT INSECTS"] = "NATURE", ["RAIN CLOUD"] = "NATURE", ["OCEAN BREATH"] = "NATURE", ["CRICKET FIELD"] = "NATURE",
        ["FIRE SPARKS"] = "NATURE", ["WIND VOICES"] = "NATURE", ["TIDE DRUM"] = "NATURE",
        ["STARLING CLOUD"] = "NATURE", ["TOAD CHOIR"] = "NATURE", ["CICADA HAZE"] = "NATURE", ["PURR DRONE"] = "NATURE",
    };

    /// <summary>Which factory bank a preset lives in (the synth demos stay in FACTORY).</summary>
    public static string BankOf(PatchFile patch) => BankByName.GetValueOrDefault(patch.Name, PatchLibrary.FactoryBank);

    public static IReadOnlyList<PatchFile> All { get; } =
    [
        Patch("BRASS SAW", [
            (ParamId.OscModel, (int)OscModel.Analog), (ParamId.Osc1Waveform, (int)Waveform.Saw),
            (ParamId.FilterType, (int)FilterType.LowPass24), (ParamId.FilterCutoff, 600), (ParamId.FilterResonance, 0.25f),
            (ParamId.ModEnvAttack, 0.02f), (ParamId.ModEnvDecay, 0.4f), (ParamId.ModEnvSustain, 0.3f), (ParamId.ModEnvRelease, 0.3f),
            (ParamId.Mod1Amount, 0.45f),
            (ParamId.AmpAttack, 0.03f), (ParamId.AmpDecay, 0.3f), (ParamId.AmpSustain, 0.8f), (ParamId.AmpRelease, 0.25f),
            (ParamId.Spread, 0.4f), (ParamId.ChorusMix, 0.3f), (ParamId.ReverbMix, 0.2f),
        ]),
        Patch("PLUCK ECHO", [
            (ParamId.Osc1Waveform, (int)Waveform.Square),
            (ParamId.FilterType, (int)FilterType.LowPass24), (ParamId.FilterCutoff, 400), (ParamId.FilterResonance, 0.3f),
            (ParamId.ModEnvAttack, 0.001f), (ParamId.ModEnvDecay, 0.25f), (ParamId.ModEnvSustain, 0f), (ParamId.Mod1Amount, 0.6f),
            (ParamId.AmpAttack, 0.001f), (ParamId.AmpDecay, 0.35f), (ParamId.AmpSustain, 0f), (ParamId.AmpRelease, 0.3f),
            (ParamId.DelayMix, 0.4f), (ParamId.DelayTime, 0.375f), (ParamId.DelayFeedback, 0.45f), (ParamId.ReverbMix, 0.15f),
        ]),
        Patch("WOBBLE BASS", [
            (ParamId.Osc1Waveform, (int)Waveform.Saw), (ParamId.Osc1Level, 0.6f),
            (ParamId.FilterType, (int)FilterType.LowPass24), (ParamId.FilterCutoff, 300), (ParamId.FilterResonance, 0.5f), (ParamId.FilterDrive, 0.4f),
            (ParamId.Lfo1Shape, (int)LfoShape.Sine), (ParamId.Lfo1Rate, 4f), (ParamId.Mod2Dest, (int)ModDest.Cutoff), (ParamId.Mod2Amount, 0.5f),
            (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 0.1f),
        ]),
        Patch("GLASS KEYS", [
            (ParamId.OscModel, (int)OscModel.Fm), (ParamId.FmAlgorithm, 4), // 2→1 and 4→3: two tine pairs
            (ParamId.FmRatio1, 1), (ParamId.FmLevel1, 0.9f), (ParamId.FmDecay1, 3f), (ParamId.FmSustain1, 0.3f),
            (ParamId.FmRatio2, 1), (ParamId.FmLevel2, 0.35f), (ParamId.FmDecay2, 1.2f), (ParamId.FmSustain2, 0.1f),
            (ParamId.FmRatio3, 1), (ParamId.FmLevel3, 0.5f), (ParamId.FmDecay3, 0.8f), (ParamId.FmSustain3, 0f),
            (ParamId.FmRatio4, 14), (ParamId.FmLevel4, 0.35f), (ParamId.FmDecay4, 0.25f), (ParamId.FmSustain4, 0f),
            (ParamId.AmpAttack, 0.002f), (ParamId.AmpDecay, 3f), (ParamId.AmpSustain, 0f), (ParamId.AmpRelease, 0.4f),
            (ParamId.Spread, 0.3f), (ParamId.ChorusMix, 0.35f), (ParamId.ReverbMix, 0.25f),
        ]),
        Patch("BELL TREE", [
            (ParamId.OscModel, (int)OscModel.Fm), (ParamId.FmAlgorithm, 5), // 4 → 1, 2, 3
            (ParamId.FmRatio1, 1), (ParamId.FmLevel1, 1f), (ParamId.FmDecay1, 4f), (ParamId.FmSustain1, 0f),
            (ParamId.FmRatio2, 2.76f), (ParamId.FmLevel2, 0.5f), (ParamId.FmDecay2, 3f), (ParamId.FmSustain2, 0f),
            (ParamId.FmRatio3, 5.4f), (ParamId.FmLevel3, 0.3f), (ParamId.FmDecay3, 2f), (ParamId.FmSustain3, 0f),
            (ParamId.FmRatio4, 3.5f), (ParamId.FmLevel4, 0.45f), (ParamId.FmDecay4, 1.5f), (ParamId.FmSustain4, 0f),
            (ParamId.AmpAttack, 0.001f), (ParamId.AmpDecay, 4f), (ParamId.AmpSustain, 0f), (ParamId.AmpRelease, 2f),
            (ParamId.Spread, 0.6f), (ParamId.DelayMix, 0.2f), (ParamId.ReverbMix, 0.45f), (ParamId.ReverbDecay, 6f),
        ]),
        Patch("FORMANT PAD", [
            (ParamId.OscModel, (int)OscModel.Wavetable), (ParamId.WtPosition, 0.2f),
            (ParamId.Mod5Amount, 0.35f), // LFO 3 (slow drift) → wavetable position
            (ParamId.FilterCutoff, 5000),
            (ParamId.AmpAttack, 1.2f), (ParamId.AmpDecay, 1f), (ParamId.AmpSustain, 0.9f), (ParamId.AmpRelease, 2.5f),
            (ParamId.Spread, 0.6f), (ParamId.ChorusMix, 0.4f), (ParamId.ReverbMix, 0.4f), (ParamId.ReverbDecay, 5f),
        ], wavetable: "FORMANT"),
        Patch("GRAIN CLOUD", [
            (ParamId.OscModel, (int)OscModel.Granular), (ParamId.GrPosition, 0.3f), (ParamId.GrSize, 0.25f),
            (ParamId.GrDensity, 40f), (ParamId.GrSpray, 0.3f), (ParamId.GrScan, 0.05f), (ParamId.GrPitchRandom, 15f), (ParamId.GrShape, 0.2f),
            (ParamId.Mod6Amount, 0.2f), // LFO 3 → grain position
            (ParamId.AmpAttack, 1.5f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 3f),
            (ParamId.Spread, 0.8f), (ParamId.ReverbMix, 0.5f), (ParamId.ReverbDecay, 8f), (ParamId.ReverbSize, 0.9f),
        ], source: "PAD"),
        Patch("NIGHT INSECTS", [
            // The layered-oscillation idea: a fast square pulse and a slow swell, both on LEVEL.
            (ParamId.OscModel, (int)OscModel.Granular), (ParamId.GrSize, 0.03f), (ParamId.GrDensity, 120f),
            (ParamId.GrSpray, 0.5f), (ParamId.GrPitchRandom, 300f),
            (ParamId.FilterType, (int)FilterType.BandPass), (ParamId.FilterCutoff, 4000), (ParamId.FilterResonance, 0.6f),
            (ParamId.Lfo1Shape, (int)LfoShape.Square), (ParamId.Lfo1Rate, 12f), (ParamId.Mod2Dest, (int)ModDest.Level), (ParamId.Mod2Amount, 0.6f),
            (ParamId.Lfo2Shape, (int)LfoShape.Sine), (ParamId.Lfo2Rate, 0.15f), (ParamId.Mod4Amount, 0.5f),
            (ParamId.AmpAttack, 0.5f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 2f),
            (ParamId.Spread, 1f), (ParamId.ReverbMix, 0.4f), (ParamId.ReverbDecay, 4f),
        ], source: "AIR"),
        Patch("VOX DRIFT", [
            (ParamId.OscModel, (int)OscModel.Granular), (ParamId.GrPosition, 0.4f), (ParamId.GrSize, 0.18f),
            (ParamId.GrDensity, 25f), (ParamId.GrSpray, 0.1f), (ParamId.GrScan, 0.3f),
            (ParamId.AmpAttack, 0.3f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 1.5f),
            (ParamId.Spread, 0.5f), (ParamId.ReverbMix, 0.35f), (ParamId.DelayMix, 0.25f), (ParamId.DelayTime, 0.5f), (ParamId.DelayFeedback, 0.5f),
        ], source: "VOX"),

        // ---- instruments (public-domain recordings from VCSL; NYLON GUITAR is modelled) ----
        Patch("PIANO", Instrument(0.5f, 0.15f), sample: "PIANO C4"),
        Patch("NYLON GUITAR", Instrument(0.3f, 0.15f), sample: "NYLON GUITAR G3"),
        Patch("HARP", Instrument(1.2f, 0.3f), sample: "HARP D4"),
        Patch("MARIMBA", Instrument(0.4f, 0.15f), sample: "MARIMBA C5"),
        Patch("KALIMBA", Instrument(0.6f, 0.2f, (ParamId.DelayMix, 0.2f), (ParamId.DelayTime, 0.375f), (ParamId.DelayFeedback, 0.35f)), sample: "KALIMBA B4"),
        Patch("STRUMSTICK", Instrument(0.4f, 0.15f), sample: "STRUMSTICK D4"),
        Patch("GLOCKENSPIEL", Instrument(1.5f, 0.3f), sample: "GLOCKENSPIEL C7"),
        Patch("TUBULAR BELLS", Instrument(2.5f, 0.35f, (ParamId.ReverbDecay, 6f)), sample: "TUBULAR BELLS C5"),
        Patch("HAND CHIMES", Instrument(2f, 0.4f, (ParamId.ReverbDecay, 6f)), sample: "HAND CHIMES C5"),
        Patch("CHURCH ORGAN", [.. Instrument(0.35f, 0.45f, (ParamId.ReverbDecay, 5f), (ParamId.ReverbSize, 0.9f)),
            (ParamId.SmpLoop, 1), (ParamId.AmpAttack, 0.06f)], sample: "ORGAN C4"),
        Patch("RECORDER", [.. Instrument(0.2f, 0.25f), (ParamId.SmpLoop, 1), (ParamId.AmpAttack, 0.08f),
            (ParamId.Lfo1Rate, 5f), (ParamId.Mod2Amount, 0.01f)], sample: "RECORDER C5"), // gentle vibrato
        Patch("HARPSICHORD", Instrument(0.25f, 0.25f, (ParamId.ReverbSize, 0.6f)), sample: "HARPSICHORD C4"),
        Patch("VIBRAPHONE", Instrument(1.5f, 0.3f, (ParamId.Lfo1Rate, 5.5f), (ParamId.Mod2Dest, (int)ModDest.Level), (ParamId.Mod2Amount, 0.15f)),
            sample: "VIBRAPHONE SOFT C4"), // motor tremolo
        Patch("XYLOPHONE", Instrument(0.3f, 0.2f), sample: "XYLOPHONE SOFT C5"),
        Patch("FM PIANO", Instrument(0.5f, 0.25f, (ParamId.ChorusMix, 0.3f)), sample: "FM PIANO C4"),
        Patch("MBIRA", Instrument(0.8f, 0.25f, (ParamId.DelayMix, 0.15f), (ParamId.DelayTime, 0.25f), (ParamId.DelayFeedback, 0.3f)), sample: "MBIRA E4"),
        Patch("BALAFON", Instrument(0.4f, 0.2f), sample: "BALAFON C5"),
        Patch("DAN TRANH", Instrument(1f, 0.3f), sample: "DAN TRANH C#4"),
        Patch("OCARINA", [.. Instrument(0.25f, 0.3f), (ParamId.SmpLoop, 1), (ParamId.AmpAttack, 0.05f),
            (ParamId.Lfo1Rate, 5f), (ParamId.Mod2Amount, 0.008f)], sample: "OCARINA C#5"),
        Patch("CHAPEL ORGAN", [.. Instrument(0.3f, 0.35f, (ParamId.ReverbDecay, 3.5f)), (ParamId.SmpLoop, 1), (ParamId.AmpAttack, 0.04f)],
            sample: "RENAISSANCE ORGAN C4"),
        Patch("PSALTERY", [.. Instrument(1.2f, 0.4f, (ParamId.ReverbDecay, 5f)), (ParamId.AmpAttack, 0.15f)], sample: "BOWED PSALTERY D5"),

        // ---- pads ----
        Patch("WARM STRINGS", [
            (ParamId.Osc1Waveform, (int)Waveform.Saw), (ParamId.Unison, 4), (ParamId.UnisonDetune, 25), (ParamId.Drift, 0.3f),
            (ParamId.FilterType, (int)FilterType.LowPass24), (ParamId.FilterCutoff, 2200), (ParamId.Mod1Amount, 0f),
            (ParamId.AmpAttack, 1.2f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 2.5f),
            (ParamId.Spread, 0.8f), (ParamId.ChorusMix, 0.4f), (ParamId.ReverbMix, 0.45f), (ParamId.ReverbDecay, 5f),
        ]),
        Patch("DARK PAD", [
            (ParamId.Osc1Waveform, (int)Waveform.Saw), (ParamId.Osc2Wave, (int)Waveform.Square), (ParamId.Osc2Pitch, -1200), (ParamId.Osc2Level, 0.6f),
            (ParamId.Unison, 2), (ParamId.UnisonDetune, 15), (ParamId.Drift, 0.4f),
            (ParamId.FilterType, (int)FilterType.LowPass24), (ParamId.FilterCutoff, 500), (ParamId.FilterResonance, 0.2f),
            (ParamId.ModEnvAttack, 3f), (ParamId.ModEnvSustain, 0.6f), (ParamId.ModEnvRelease, 4f), (ParamId.Mod1Amount, 0.35f),
            (ParamId.AmpAttack, 2f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 4f),
            (ParamId.Spread, 0.7f), (ParamId.ChorusMix, 0.3f), (ParamId.ReverbMix, 0.6f), (ParamId.ReverbDecay, 8f), (ParamId.ReverbSize, 0.9f),
        ]),
        Patch("SUPERSAW AIR", [
            (ParamId.Osc1Waveform, (int)Waveform.Saw), (ParamId.Unison, 7), (ParamId.UnisonDetune, 40), (ParamId.NoiseLevel, 0.08f),
            (ParamId.FilterType, (int)FilterType.LowPass12), (ParamId.FilterCutoff, 6000), (ParamId.Mod1Amount, 0f),
            (ParamId.AmpAttack, 0.8f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 3f),
            (ParamId.Spread, 1f), (ParamId.ChorusMix, 0.3f), (ParamId.ReverbMix, 0.5f), (ParamId.ReverbDecay, 6f),
        ]),
        Patch("SWEEP PAD", [
            (ParamId.OscModel, (int)OscModel.Wavetable), (ParamId.WtPosition, 0f), (ParamId.Unison, 3), (ParamId.UnisonDetune, 18),
            (ParamId.Lfo3Rate, 0.05f), (ParamId.Mod5Amount, 0.8f), // a 20 s sweep through the table
            (ParamId.FilterCutoff, 4000),
            (ParamId.AmpAttack, 1.5f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 3f),
            (ParamId.Spread, 0.8f), (ParamId.ChorusMix, 0.35f), (ParamId.ReverbMix, 0.5f), (ParamId.ReverbDecay, 6f),
        ], wavetable: "HARMONIC"),
        Patch("GLASS PAD", SampledPad(1.5f, 3f, 0.5f), sample: "GLASS PAD A3"),
        Patch("CHOIR", SampledPad(1f, 3f, 0.55f), sample: "CHOIR AIR A3"),
        Patch("TAPE PAD", SampledPad(0.8f, 2.5f, 0.4f, (ParamId.Drift, 0.5f), (ParamId.FilterCutoff, 3000)), sample: "WARM PAD C3"),
        Patch("DEEP DRONE", SampledPad(3f, 6f, 0.5f, (ParamId.FilterCutoff, 900), (ParamId.Lfo3Rate, 0.07f), (ParamId.Mod5Dest, (int)ModDest.Cutoff), (ParamId.Mod5Amount, 0.3f)),
            sample: "DARK DRONE A1"),
        Patch("SHIMMER", SampledPad(2f, 5f, 0.7f, (ParamId.DelayMix, 0.3f), (ParamId.DelayTime, 0.5f), (ParamId.DelayFeedback, 0.55f), (ParamId.ReverbDecay, 10f)),
            sample: "SHIMMER E4"),
        Patch("BOWED METAL", SampledPad(1.5f, 4f, 0.55f, (ParamId.ReverbDecay, 8f)), sample: "BOWED METAL D3"),
        Patch("WINE GLASS", SampledPad(1.2f, 3.5f, 0.6f, (ParamId.ReverbDecay, 8f)), sample: "WINE GLASSES F#5"),
        Patch("BOWED VIBES", SampledPad(1.5f, 4f, 0.55f, (ParamId.ChorusMix, 0.4f)), sample: "VIBRAPHONE BOWED D4"),
        Patch("OCARINA AIR", SampledPad(0.9f, 3f, 0.6f, (ParamId.NoiseLevel, 0.04f), (ParamId.Lfo1Rate, 4.5f), (ParamId.Mod2Amount, 0.006f)),
            sample: "OCARINA C#5"),
        Patch("ORGAN HAZE", SampledPad(2f, 4f, 0.55f, (ParamId.FilterCutoff, 1800), (ParamId.Drift, 0.4f), (ParamId.ReverbDecay, 9f)),
            sample: "RENAISSANCE ORGAN C3"),

        // ---- grain soundscapes ----
        Patch("RAIN CLOUD", Grains(0.5f, 0.08f, 60f, 0.8f, 0.1f, 200f, 0.5f), source: "RAIN"),
        Patch("OCEAN BREATH", Grains(0.3f, 0.4f, 15f, 0.3f, 0.1f, 50f, 0.5f), source: "OCEAN"),
        Patch("CHOIR GRAINS", Grains(0.4f, 0.3f, 30f, 0.2f, 0.05f, 10f, 0.6f), source: "CHOIR AIR A3"),
        Patch("GLASS DUST", Grains(0.5f, 0.15f, 50f, 0.4f, 0.02f, 8f, 0.6f, (ParamId.DelayMix, 0.25f), (ParamId.DelayFeedback, 0.5f)), source: "GLASS PAD A3"),
        Patch("PIANO DUST", Grains(0.08f, 0.12f, 25f, 0.5f, 0f, 10f, 0.7f, (ParamId.ReverbDecay, 10f)), source: "PIANO C4"),
        Patch("FROZEN BELLS", Grains(0.15f, 0.3f, 20f, 0.15f, 0f, 5f, 0.6f), source: "TUBULAR BELLS C5"),
        Patch("CRICKET FIELD", Grains(0.5f, 0.05f, 80f, 1f, 0.2f, 100f, 0.4f, (ParamId.AmpAttack, 0.5f)), source: "NIGHT CRICKETS"),
        Patch("FIRE SPARKS", Grains(0.5f, 0.02f, 100f, 1f, 0.3f, 600f, 0.4f, (ParamId.AmpAttack, 0.3f)), source: "CAMPFIRE"),
        Patch("METAL DRONE", Grains(0.3f, 0.5f, 12f, 0.3f, 0.05f, 15f, 0.6f, (ParamId.AmpAttack, 3f), (ParamId.AmpRelease, 6f)), source: "BOWED METAL D3"),
        Patch("WIND VOICES", Grains(0.5f, 0.3f, 20f, 0.6f, 0.1f, 30f, 0.5f,
            (ParamId.FilterType, (int)FilterType.BandPass), (ParamId.FilterCutoff, 900), (ParamId.FilterResonance, 0.7f),
            (ParamId.Lfo3Rate, 0.06f), (ParamId.Mod5Dest, (int)ModDest.Cutoff), (ParamId.Mod5Amount, 0.4f)), source: "WIND"),
        Patch("GLASS HALO", Grains(0.5f, 0.35f, 25f, 0.3f, 0.03f, 5f, 0.7f, (ParamId.ReverbDecay, 10f)), source: "WINE GLASSES D#5"),
        Patch("MBIRA RAIN", Grains(0.05f, 0.1f, 30f, 0.6f, 0.1f, 1200f, 0.55f, (ParamId.DelayMix, 0.25f), (ParamId.DelayFeedback, 0.45f)), source: "MBIRA E4"),
        Patch("GONG BLOOM", Grains(0.3f, 0.45f, 18f, 0.4f, 0.04f, 20f, 0.6f, (ParamId.AmpAttack, 3f), (ParamId.AmpRelease, 6f)), source: "GONG 3"),
        Patch("TIDE DRUM", Grains(0.5f, 0.4f, 14f, 0.8f, 0.08f, 40f, 0.5f, (ParamId.FilterCutoff, 2500)), source: "OCEAN DRUM 1"),
        Patch("PSALTERY MIST", Grains(0.25f, 0.3f, 22f, 0.25f, 0.02f, 8f, 0.65f, (ParamId.ReverbDecay, 10f)), source: "BOWED PSALTERY D5"),
        Patch("STARLING CLOUD", Grains(0.5f, 0.12f, 50f, 0.8f, 0.1f, 300f, 0.5f), source: "STARLINGS"),
        Patch("TOAD CHOIR", Grains(0.5f, 0.35f, 14f, 1f, 0.05f, 30f, 0.65f, (ParamId.ReverbDecay, 8f)), source: "TOADS"),
        Patch("CICADA HAZE", Grains(0.5f, 0.3f, 25f, 0.6f, 0.1f, 20f, 0.5f, (ParamId.FilterCutoff, 5000)), source: "CICADA SONG"),
        Patch("PURR DRONE", Grains(0.5f, 0.4f, 15f, 0.5f, 0.03f, 10f, 0.4f, (ParamId.AmpAttack, 2f), (ParamId.FilterCutoff, 1500)),
            source: "CAT PURR"),
        Patch("SHIMMER CLOUD", Grains(0.5f, 0.25f, 40f, 0.5f, 0.05f, 1200f, 0.7f, (ParamId.ReverbDecay, 12f)), source: "SHIMMER E4"),
    ];

    private static PatchFile Patch(string name, (ParamId Id, float Value)[] values, string? wavetable = null, string? source = null, string? sample = null)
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
    private static (ParamId, float)[] Instrument(float release, float reverb, params (ParamId, float)[] extra) =>
    [
        (ParamId.OscModel, (int)OscModel.Sampler),
        (ParamId.AmpAttack, 0.001f), (ParamId.AmpDecay, 1f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, release),
        (ParamId.Spread, 0.2f), (ParamId.ReverbMix, reverb), (ParamId.ReverbDecay, 3f), (ParamId.VelocitySens, 0.6f),
        .. extra,
    ];

    /// <summary>A pad on a looping texture or sustained instrument: slow attack, long release, room.</summary>
    private static (ParamId, float)[] SampledPad(float attack, float release, float reverb, params (ParamId, float)[] extra) =>
    [
        (ParamId.OscModel, (int)OscModel.Sampler), (ParamId.SmpLoop, 1),
        (ParamId.AmpAttack, attack), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, release),
        (ParamId.Spread, 0.6f), (ParamId.ChorusMix, 0.25f), (ParamId.ReverbMix, reverb), (ParamId.ReverbDecay, 6f), (ParamId.ReverbSize, 0.85f),
        .. extra,
    ];

    /// <summary>A granular soundscape: overlapping grains, slow swell, a big space.</summary>
    private static (ParamId, float)[] Grains(float position, float size, float density, float spray, float scan, float pitchRandom,
        float reverb, params (ParamId, float)[] extra) =>
    [
        (ParamId.OscModel, (int)OscModel.Granular), (ParamId.GrPosition, position), (ParamId.GrSize, size), (ParamId.GrDensity, density),
        (ParamId.GrSpray, spray), (ParamId.GrScan, scan), (ParamId.GrPitchRandom, pitchRandom),
        (ParamId.AmpAttack, 1.5f), (ParamId.AmpSustain, 1f), (ParamId.AmpRelease, 4f),
        (ParamId.Spread, 0.9f), (ParamId.ReverbMix, reverb), (ParamId.ReverbDecay, 8f), (ParamId.ReverbSize, 0.9f),
        .. extra,
    ];
}
