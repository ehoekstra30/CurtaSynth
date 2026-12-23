using CurtaSynth.Core;
using static CurtaSynth.Ui.Patches.PatchBuilder;

namespace CurtaSynth.Ui.Patches;

/// <summary>
/// The factory banks played by the synth models rather than by stock recordings: basses, leads,
/// keys, tempo-locked patterns and drones. <see cref="FactoryPatches"/> adds them to its list.
/// </summary>
internal static class SynthPatches
{
    public static readonly (string Bank, PatchFile[] Patches)[] Banks =
    [
        ("SYNTH BASS", Basses()), ("SYNTH LEAD", Leads()), ("SYNTH KEYS", Keys()), ("MOTION", Motion()), ("DRONES", Drones()),
    ];

    // Mostly monophonic, with a little glide on overlapping notes. Made for C1–C3.
    private static PatchFile[] Basses() =>
    [
        Patch("SUB BASS", [
            .. Osc1(Waveform.Sine), .. Osc2(Waveform.Triangle, 0, 0.3f), .. Filter(FilterType.LowPass12, 700, 0f, 0.15f),
            .. Amp(0.004f, 0.3f, 0.9f, 0.12f), .. Mono(0.04f),
        ]),
        Patch("ACID LINE", [
            .. Osc1(Waveform.Saw), .. Filter(FilterType.LowPass24, 220, 0.66f, 0.3f), .. FilterEnv(0.001f, 0.22f, 0f, 0.1f, 0.5f),
            .. Route(7, ModSource.Velocity, ModDest.Cutoff, 0.15f), .. Route(8, ModSource.ModWheel, ModDest.Cutoff, 0.4f),
            .. Amp(0.001f, 0.4f, 0.6f, 0.06f), .. Mono(0.06f), .. Drive(0.4f, 10, 7000, DriveShape.Soft), .. SyncedDelay(0.12f, "1/8.", 0.3f, 3000),
        ]),
        Patch("REESE", [
            .. Osc1(Waveform.Saw, 0.6f), .. Osc2(Waveform.Saw, 22, 0.6f), .. Osc3(Waveform.Saw, -19, 0.6f),
            .. Filter(FilterType.LowPass24, 650, 0.15f, 0.25f), .. Route(7, ModSource.Lfo3, ModDest.Cutoff, 0.15f), (ParamId.Lfo3Rate, 0.2f),
            .. Amp(0.01f, 0.3f, 1f, 0.15f), .. Mono(0.08f), .. Chorus(0.2f, 0.3f),
        ]),
        Patch("FAT MONO", [
            .. Osc1(Waveform.Saw, 0.8f), .. Osc2(Waveform.Square, -1200, 0.5f), .. Osc3(Waveform.Saw, 7, 0.5f), (ParamId.Drift, 0.2f),
            .. Filter(FilterType.LowPass24, 280, 0.3f, 0.35f), .. FilterEnv(0.002f, 0.35f, 0.15f, 0.2f, 0.45f), (ParamId.Mod3Amount, 0.4f),
            .. Amp(0.003f, 0.4f, 0.75f, 0.12f), .. Mono(0.05f),
        ]),
        Patch("DISCO BASS", [
            .. Osc1(Waveform.Saw, 0.7f), .. Osc2(Waveform.Square, 1200, 0.3f, pulseWidth: 0.35f),
            .. Filter(FilterType.LowPass24, 350, 0.35f), .. FilterEnv(0.001f, 0.15f, 0f, 0.1f, 0.5f),
            .. Amp(0.001f, 0.35f, 0.3f, 0.07f), (ParamId.Polyphony, 1), .. Chorus(0.12f), Volume(1),
        ]),
        Patch("SOLID BASS", [
            // A hard two-stage FM pluck: the modulators die away and leave a round sine.
            .. Fm(1, 0.2f), .. Op(1, 1, 1f, 2f, 0.5f), .. Op(2, 1, 0.45f, 0.4f, 0.25f), .. Op(3, 2, 0.4f, 0.12f, 0f), .. Op(4, 1, 0.2f, 0.1f, 0f),
            .. Amp(0.001f, 1.2f, 0.4f, 0.08f), .. Route(7, ModSource.Velocity, ModDest.FmAmount, 0.2f), (ParamId.Polyphony, 1), Volume(0.75f),
        ]),
        Patch("SLAP FM", [
            .. Fm(5, 0.1f), .. Op(1, 1, 1f, 1.5f, 0.3f), .. Op(2, 1, 0.5f, 0.25f, 0.15f), .. Op(3, 2, 0.4f, 0.3f, 0f), .. Op(4, 7, 0.4f, 0.04f, 0f),
            .. Amp(0.001f, 0.9f, 0.25f, 0.06f), .. Route(7, ModSource.Velocity, ModDest.FmAmount, 0.25f), (ParamId.Polyphony, 1), .. Reverb(0.06f, 0.8f, 0.35f), Volume(0.9f),
        ]),
        Patch("GROWL BASS", [
            .. Wavetable(0.3f), .. Osc2(Waveform.Sine, 0, 0.4f), .. SyncedLfo(1, LfoShape.Triangle, "1/8"),
            .. Route(2, ModSource.Lfo1, ModDest.WtPosition, 0.28f), .. Route(7, ModSource.Lfo1, ModDest.Cutoff, 0.2f),
            .. Filter(FilterType.LowPass24, 1100, 0.3f, 0.3f), .. Amp(0.003f, 0.3f, 1f, 0.1f), .. Mono(0.05f),
        ], wavetable: "FOLD"),
        Patch("TALKING BASS", [
            .. Wavetable(0.4f), .. Osc2(Waveform.Square, 0, 0.25f), .. SyncedLfo(1, LfoShape.Sine, "1/4"),
            .. Route(2, ModSource.Lfo1, ModDest.WtPosition, 0.4f), .. Route(8, ModSource.ModWheel, ModDest.WtPosition, 0.5f),
            .. Filter(FilterType.LowPass12, 2800, 0.2f, 0.4f), .. Amp(0.004f, 0.3f, 1f, 0.12f), .. Mono(0.07f),
        ], wavetable: "FORMANT"),
        Patch("DUB BASS", [
            .. Osc1(Waveform.Triangle), .. Osc2(Waveform.Sine, -1200, 0.35f), .. Filter(FilterType.LowPass24, 260, 0.2f, 0.3f),
            .. FilterEnv(0.005f, 0.2f, 0f, 0.2f, 0.2f), .. Amp(0.006f, 0.6f, 0.7f, 0.2f), .. Mono(0.09f), .. SyncedDelay(0.08f, "1/8.", 0.35f, 1200),
        ]),
        Patch("PWM BASS", [
            .. Osc1(Waveform.Square, 0.7f), .. Osc2(Waveform.Square, 9, 0.5f), .. Lfo(2, LfoShape.Triangle, 0.5f),
            .. Route(7, ModSource.Lfo2, ModDest.PulseWidth, 0.6f), .. Filter(FilterType.LowPass24, 600, 0.2f, 0.15f), .. FilterEnv(0.002f, 0.4f, 0.3f, 0.2f, 0.3f),
            .. Amp(0.004f, 0.3f, 0.85f, 0.15f), .. Mono(0.04f),
        ]),
        Patch("FUZZ BASS", [
            .. Osc1(Waveform.Saw, 0.7f), .. Osc2(Waveform.Square, -1200, 0.5f), .. Filter(FilterType.LowPass12, 1400, 0.15f),
            .. Amp(0.002f, 0.3f, 0.9f, 0.1f), .. Mono(0.04f), .. Drive(0.85f, 24, 2600, DriveShape.Hard), Volume(0.35f),
        ]),
        Patch("CHIP BASS", [
            .. Osc1(Waveform.Square, 0.9f, 0.25f), .. Amp(0.001f, 0.2f, 0.6f, 0.03f), (ParamId.Polyphony, 1), .. Crush(1f, 6, 11000), Volume(0.35f),
        ]),
        Patch("UPRIGHT BASS", [
            // The modelled guitar an octave down, with the pick rounded off.
            .. Instrument(0.12f, 0.1f), (ParamId.Osc1Pitch, -1200), .. Filter(FilterType.LowPass12, 900, 0.1f, 0.1f),
            (ParamId.AmpDecay, 1.5f), (ParamId.AmpSustain, 0.3f), (ParamId.Spread, 0f), (ParamId.ReverbDecay, 0.9f), (ParamId.ReverbSize, 0.35f), Volume(0.8f),
        ], sample: "NYLON GUITAR G3"),
    ];

    private static PatchFile[] Leads() =>
    [
        Patch("SOLO SAW", [
            .. Osc1(Waveform.Saw, 0.7f), .. Osc2(Waveform.Saw, 9, 0.6f), .. Filter(FilterType.LowPass24, 1800, 0.25f, 0.2f), .. FilterEnv(0.005f, 0.5f, 0.5f, 0.3f, 0.3f),
            .. Vibrato(5.2f, 0.008f), .. Route(8, ModSource.ModWheel, ModDest.Cutoff, 0.3f),
            .. Amp(0.006f, 0.3f, 0.85f, 0.2f), .. Mono(0.08f), .. SyncedDelay(0.25f, "1/8.", 0.35f), .. Reverb(0.18f, 2.5f),
        ]),
        Patch("SQUARE LEAD", [
            .. Osc1(Waveform.Square), .. Filter(FilterType.LowPass12, 3000, 0.15f), .. Vibrato(5.5f, 0.01f),
            .. Amp(0.008f, 0.2f, 0.8f, 0.15f), .. Mono(0.05f), .. SyncedDelay(0.2f, "1/8", 0.3f), .. Reverb(0.2f, 2f),
        ]),
        Patch("SYNC LEAD", [
            // OSC 2 is restarted by OSC 1's cycle while the mod envelope bends its pitch: the classic tearing sweep.
            .. Osc1(Waveform.Saw, 0.25f), .. Osc2(Waveform.Saw, 500, 0.8f, OscMod.Sync), .. ModEnv(0.002f, 0.6f, 0.2f, 0.3f),
            .. Route(7, ModSource.ModEnv, ModDest.Osc2Pitch, 0.8f), .. Route(8, ModSource.ModWheel, ModDest.Osc2Pitch, 0.6f),
            .. Filter(FilterType.LowPass12, 7000, 0.1f), .. Amp(0.002f, 0.4f, 0.8f, 0.15f), .. Mono(0.05f), .. SyncedDelay(0.2f, "1/8.", 0.35f), .. Reverb(0.15f, 2f),
        ]),
        Patch("WHISTLE", [
            .. Osc1(Waveform.Sine), (ParamId.Osc1Pitch, 1200), (ParamId.NoiseLevel, 0.05f), (ParamId.NoiseColor, 0.2f), .. Vibrato(5.5f, 0.008f),
            .. Amp(0.05f, 0.3f, 0.9f, 0.2f), .. Mono(0.1f), .. Reverb(0.35f, 3f), .. SyncedDelay(0.15f, "1/4", 0.3f),
        ]),
        Patch("THEREMIN", [
            .. Fm(1), .. Op(1, 1, 1f), .. Op(2, 1, 0.22f), .. Op(3, 1, 0f), .. Op(4, 1, 0f), .. Vibrato(6f, 0.018f),
            .. Amp(0.12f, 0.3f, 1f, 0.3f), .. Mono(0.3f), .. Reverb(0.4f, 4f),
        ]),
        Patch("CHIP LEAD", [
            .. Osc1(Waveform.Square, 1f, 0.25f), .. Vibrato(7f, 0.012f), .. Amp(0.001f, 0.15f, 0.65f, 0.05f), (ParamId.Polyphony, 1),
            .. Crush(1f, 7, 16000), .. SyncedDelay(0.2f, "1/8", 0.3f), Volume(0.35f),
        ]),
        Patch("RAVE HOOVER", [
            // Pulse-width-modulated saws with a pitch dive into each note.
            .. Osc1(Waveform.Saw, 0.6f), .. Osc2(Waveform.Square, -1200, 0.5f), .. Osc3(Waveform.Square, 1200, 0.25f), .. Unison(3, 45), (ParamId.Polyphony, 1), (ParamId.Glide, 0.06f),
            .. Lfo(2, LfoShape.Triangle, 3.5f), .. Route(7, ModSource.Lfo2, ModDest.PulseWidth, 0.7f),
            .. ModEnv(0.001f, 0.12f, 0f, 0.1f), .. Route(8, ModSource.ModEnv, ModDest.Pitch, 0.25f),
            .. Filter(FilterType.LowPass12, 5000, 0.1f), .. Amp(0.005f, 0.3f, 1f, 0.25f), (ParamId.Spread, 0.8f), .. Chorus(0.5f, 0.8f, 0.7f), .. Reverb(0.2f, 2f), Volume(0.4f),
        ]),
        Patch("TRANCE LEAD", [
            .. Osc1(Waveform.Saw), .. Unison(5, 32), (ParamId.Polyphony, 3), .. Filter(FilterType.LowPass12, 7000, 0.15f), .. FilterEnv(0.001f, 0.3f, 0.3f, 0.3f, 0.15f),
            .. Amp(0.003f, 0.35f, 0.7f, 0.3f), (ParamId.Spread, 0.9f), .. SyncedDelay(0.3f, "1/8.", 0.45f), .. Reverb(0.3f, 3.5f, 0.8f),
        ]),
        Patch("REED LEAD", [
            .. Fm(3, 0.25f), .. Op(1, 1, 1f), .. Op(2, 2, 0.28f, 0.5f, 0.75f), .. Op(3, 1, 0.3f, 0.3f, 0.8f), .. Op(4, 3, 0.15f, 0.2f, 0.4f),
            .. Vibrato(5f, 0.007f), .. Route(8, ModSource.ModWheel, ModDest.FmAmount, 0.6f),
            .. Amp(0.03f, 0.2f, 0.9f, 0.15f), .. Mono(0.05f), .. Reverb(0.22f, 2f),
        ]),
        Patch("FIFTH LEAD", [
            .. Osc1(Waveform.Saw, 0.7f), .. Osc2(Waveform.Saw, 700, 0.5f), .. Osc3(Waveform.Square, -1200, 0.3f), .. Filter(FilterType.LowPass24, 2200, 0.25f, 0.2f),
            .. FilterEnv(0.003f, 0.4f, 0.3f, 0.3f, 0.3f), .. Amp(0.004f, 0.3f, 0.8f, 0.2f), .. Mono(0.06f), .. SyncedDelay(0.2f, "1/8.", 0.4f), .. Reverb(0.15f, 2f),
        ]),
        Patch("SCREAMER", [
            .. Osc1(Waveform.Saw, 0.8f), .. Osc2(Waveform.Square, 5, 0.4f, pulseWidth: 0.35f), .. Filter(FilterType.LowPass12, 2500, 0.3f), .. Vibrato(5.8f, 0.012f),
            .. Amp(0.004f, 0.3f, 1f, 0.2f), .. Mono(0.07f), .. Drive(1f, 26, 4200, DriveShape.Tube), .. SyncedDelay(0.25f, "1/4", 0.35f, 3500), .. Reverb(0.15f, 2f), Volume(0.35f),
        ]),
        Patch("VOWEL LEAD", [
            .. Wavetable(0.1f), .. Vibrato(5f, 0.01f), .. ModEnv(0.15f, 0.6f, 0.4f, 0.3f), .. Route(7, ModSource.ModEnv, ModDest.WtPosition, 0.45f),
            .. Route(8, ModSource.ModWheel, ModDest.WtPosition, 0.6f), .. Filter(FilterType.LowPass12, 6000),
            .. Amp(0.03f, 0.3f, 0.95f, 0.2f), .. Mono(0.09f), .. Chorus(0.3f), .. Reverb(0.3f, 3f),
        ], wavetable: "FORMANT"),
        Patch("SOFT LEAD", [
            .. Osc1(Waveform.Triangle, 0.9f), .. Osc2(Waveform.Sine, 1200, 0.25f), .. Osc3(Waveform.Triangle, 6, 0.4f), .. Vibrato(4.8f, 0.006f),
            .. Filter(FilterType.LowPass12, 4000), .. Amp(0.03f, 0.3f, 0.85f, 0.3f), .. Mono(0.07f), .. SyncedDelay(0.22f, "1/4", 0.35f, 4000), .. Reverb(0.3f, 3f),
        ]),
    ];

    private static PatchFile[] Keys() =>
    [
        Patch("WARM EP", [
            .. Fm(5), .. Op(1, 1, 1f, 4f, 0.15f), .. Op(2, 1, 0.32f, 1.5f, 0.1f), .. Op(3, 1, 0.45f, 2f, 0f), .. Op(4, 9, 0.2f, 0.12f, 0f),
            .. Amp(0.002f, 4f, 0f, 0.35f), .. Route(7, ModSource.Velocity, ModDest.FmAmount, 0.3f), (ParamId.VelocitySens, 0.6f),
            .. Filter(FilterType.LowPass12, 5000), .. Tremolo(0.35f, 4.5f, 1f), .. Chorus(0.2f), .. Reverb(0.18f, 1.8f),
        ]),
        Patch("CLAV", [
            .. Osc1(Waveform.Square, 0.8f, 0.18f), .. Osc2(Waveform.Saw, 1200, 0.2f), .. Filter(FilterType.LowPass24, 900, 0.4f), .. FilterEnv(0.001f, 0.18f, 0.1f, 0.1f, 0.4f),
            .. Route(7, ModSource.Velocity, ModDest.Cutoff, 0.2f), (ParamId.Mod3Amount, 0.5f), .. Amp(0.001f, 0.9f, 0f, 0.05f), (ParamId.VelocitySens, 0.7f),
            (ParamId.EqMix, 1f), (ParamId.EqLow, -5), (ParamId.EqMid, 4), (ParamId.EqMidFreq, 1800), .. Phaser(0.4f, 0.4f, 0.6f, 0.4f, 4), Volume(0.55f),
        ]),
        Patch("DRAWBARS", [
            // FM algorithm 8 has no modulation: four sines, like four organ drawbars.
            .. Fm(8), .. Op(1, 0.5f, 0.8f), .. Op(2, 1, 1f), .. Op(3, 1.5f, 0.6f), .. Op(4, 4, 0.35f),
            .. Amp(0.004f, 0.1f, 1f, 0.05f), (ParamId.VelocitySens, 0f), .. Drive(0.6f, 8, 7000, DriveShape.Tube), .. Tremolo(0.3f, 6.5f, 0.6f), .. Chorus(0.5f, 4f, 0.2f), .. Reverb(0.2f, 2f),
        ]),
        Patch("PERC ORGAN", [
            .. Fm(8), .. Op(1, 1, 1f), .. Op(2, 2, 0.5f), .. Op(3, 0.5f, 0.6f), .. Op(4, 3, 0.8f, 0.3f, 0f),
            .. Amp(0.001f, 0.1f, 1f, 0.06f), (ParamId.VelocitySens, 0f), .. Drive(0.4f, 10, 6000, DriveShape.Tube), .. Tremolo(0.2f, 1.1f, 0.6f), .. Reverb(0.18f, 1.6f),
        ]),
        Patch("HOUSE ORGAN", [
            .. Fm(5), .. Op(1, 1, 1f, 0.8f, 0.4f), .. Op(2, 2, 0.3f, 0.15f, 0.1f), .. Op(3, 2, 0.5f, 0.4f, 0.2f), .. Op(4, 3, 0.35f, 0.08f, 0.1f),
            .. Amp(0.001f, 0.5f, 0.35f, 0.08f), (ParamId.VelocitySens, 0.3f), .. Chorus(0.2f), .. Reverb(0.2f, 1.5f), Volume(0.6f),
        ]),
        Patch("WIDE BRASS", [
            .. Osc1(Waveform.Saw, 0.6f), .. Osc2(Waveform.Saw, 11, 0.6f), .. Osc3(Waveform.Saw, -1191, 0.35f), (ParamId.Drift, 0.2f),
            .. Filter(FilterType.LowPass24, 500, 0.15f), .. FilterEnv(0.06f, 0.7f, 0.55f, 0.4f, 0.5f), .. Route(7, ModSource.Velocity, ModDest.Cutoff, 0.15f),
            .. Amp(0.03f, 0.4f, 0.85f, 0.35f), (ParamId.Spread, 0.5f), .. Chorus(0.35f), .. Reverb(0.25f, 2.8f), Volume(0.45f),
        ]),
        Patch("STRING MACHINE", [
            .. Osc1(Waveform.Saw, 0.6f), .. Osc2(Waveform.Saw, 1200, 0.5f), .. Filter(FilterType.LowPass12, 4500), .. Amp(0.15f, 0.3f, 1f, 0.8f), (ParamId.VelocitySens, 0.1f),
            .. Chorus(0.7f, 0.7f, 0.7f), .. Phaser(0.5f, 0.15f, 0.6f, 0.4f), .. Reverb(0.3f, 3f), Volume(0.4f),
        ]),
        Patch("POLY PLUCK", [
            .. Osc1(Waveform.Saw, 0.7f), .. Osc2(Waveform.Saw, 8, 0.6f), .. Filter(FilterType.LowPass24, 450, 0.25f), .. FilterEnv(0.001f, 0.3f, 0f, 0.25f, 0.65f), (ParamId.Mod3Amount, 0.4f),
            .. Amp(0.001f, 0.7f, 0f, 0.4f), (ParamId.Spread, 0.5f), .. SyncedDelay(0.25f, "1/8.", 0.4f), .. Reverb(0.25f, 2.5f), Volume(0.5f),
        ]),
        Patch("SOFT PLUCK", [
            .. Osc1(Waveform.Triangle), .. Osc2(Waveform.Square, 1200, 0.12f), .. Filter(FilterType.LowPass12, 900, 0.1f), .. FilterEnv(0.001f, 0.2f, 0f, 0.2f, 0.4f), (ParamId.Mod3Amount, 0.6f),
            .. Amp(0.002f, 1f, 0f, 0.5f), (ParamId.Spread, 0.4f), .. Chorus(0.2f), .. Reverb(0.35f, 3.5f), Volume(0.65f),
        ]),
        Patch("CRYSTAL KEYS", [
            .. Fm(5), .. Op(1, 1, 0.9f, 3f, 0f), .. Op(2, 3.5f, 0.25f, 1f, 0f), .. Op(3, 2, 0.6f, 2f, 0f), .. Op(4, 7, 0.3f, 0.6f, 0f),
            .. Amp(0.001f, 4f, 0f, 1f), (ParamId.Spread, 0.5f), .. Chorus(0.3f), .. SyncedDelay(0.18f, "1/8.", 0.35f), .. Reverb(0.35f, 4f, 0.8f),
        ]),
        Patch("TOY PIANO", [
            .. Fm(7), .. Op(1, 1, 0.8f, 1.2f, 0f), .. Op(2, 5.4f, 0.3f, 0.4f, 0f), .. Op(3, 2.76f, 0.4f, 0.6f, 0f), .. Op(4, 9, 0.3f, 0.06f, 0f),
            .. Amp(0.001f, 1.5f, 0f, 0.3f), (ParamId.Spread, 0.3f), .. Reverb(0.15f, 1f, 0.4f), Volume(0.85f),
        ]),
        Patch("MORPH KEYS", [
            .. Wavetable(0.05f), .. ModEnv(0.001f, 0.9f, 0f, 0.4f), .. Route(7, ModSource.ModEnv, ModDest.WtPosition, 0.6f), .. Route(8, ModSource.Velocity, ModDest.WtPosition, 0.15f),
            .. Filter(FilterType.LowPass12, 6000), .. Amp(0.002f, 2f, 0.15f, 0.4f), (ParamId.Spread, 0.4f), .. Chorus(0.3f), .. Reverb(0.22f, 2.2f),
        ], wavetable: "CLASSIC"),
        Patch("MINOR STAB", [
            // One key plays a minor chord.
            .. Osc1(Waveform.Saw, 0.6f), .. Osc2(Waveform.Saw, 300, 0.55f), .. Osc3(Waveform.Saw, 700, 0.55f), .. Filter(FilterType.LowPass24, 700, 0.3f, 0.2f), .. FilterEnv(0.001f, 0.25f, 0f, 0.2f, 0.5f),
            .. Amp(0.001f, 0.45f, 0f, 0.2f), .. Chorus(0.25f), .. Reverb(0.3f, 2f), Volume(0.5f),
        ]),
        Patch("LOFI KEYS", [
            .. Instrument(0.4f, 0.2f), (ParamId.Drift, 0.6f), .. Vibrato(0.7f, 0.004f), .. Filter(FilterType.LowPass12, 2400, 0.1f), .. Crush(0.8f, 11, 20000, 0.1f), .. Chorus(0.2f), Volume(0.6f),
        ], sample: "FM PIANO C4"),
    ];

    // Locked to TEMPO: hold a note or a chord.
    private static PatchFile[] Motion() =>
    [
        Patch("PULSE ARP", [
            .. Osc1(Waveform.Square, 0.8f, 0.35f), .. Osc2(Waveform.Saw, 6, 0.4f), .. Filter(FilterType.LowPass24, 600, 0.3f), .. FilterEnv(0.001f, 0.18f, 0f, 0.15f, 0.5f),
            .. Lfo(3, LfoShape.Drift, 0.15f), .. Route(7, ModSource.Lfo3, ModDest.Cutoff, 0.15f), .. Amp(0.001f, 0.3f, 0.2f, 0.15f), .. Arp(ArpMode.Up, "1/16", 2, 0.5f),
            (ParamId.Spread, 0.4f), .. SyncedDelay(0.28f, "1/8.", 0.45f), .. Reverb(0.2f, 2.5f), Volume(0.6f),
        ]),
        Patch("GLASS ARP", [
            .. Fm(5), .. Op(1, 1, 0.9f, 1.5f, 0f), .. Op(2, 4, 0.2f, 0.4f, 0f), .. Op(3, 2, 0.5f, 1f, 0f), .. Op(4, 7, 0.28f, 0.2f, 0f), .. Amp(0.001f, 1.5f, 0f, 0.6f),
            .. Arp(ArpMode.UpDown, "1/16", 2, 0.6f), (ParamId.Spread, 0.7f), .. SyncedDelay(0.25f, "1/8.", 0.45f), .. Reverb(0.35f, 4f, 0.8f),
        ]),
        Patch("STARDUST", [
            .. Fm(6), .. Op(1, 1, 0.7f, 2f, 0f), .. Op(2, 2, 0.5f, 1.2f, 0f), .. Op(3, 4, 0.3f, 0.7f, 0f), .. Op(4, 3.5f, 0.25f, 0.5f, 0f), .. Amp(0.001f, 2f, 0f, 1.2f),
            .. Arp(ArpMode.Random, "1/16", 3, 0.4f), (ParamId.Spread, 1f), .. SyncedDelay(0.35f, "1/4", 0.55f), .. Reverb(0.5f, 7f, 0.9f),
        ]),
        Patch("ACID ARP", [
            .. Osc1(Waveform.Saw), .. Filter(FilterType.LowPass24, 260, 0.62f, 0.3f), .. FilterEnv(0.001f, 0.16f, 0f, 0.1f, 0.45f), .. SyncedLfo(2, LfoShape.Triangle, "4 BAR"),
            .. Route(7, ModSource.Lfo2, ModDest.Cutoff, 0.25f), .. Amp(0.001f, 0.25f, 0.4f, 0.05f), .. Arp(ArpMode.UpDown, "1/16", 2, 0.55f),
            .. Drive(0.35f, 10, 7000, DriveShape.Soft), .. SyncedDelay(0.2f, "1/8.", 0.4f, 4000),
        ]),
        Patch("OCTAVE RUNNER", [
            .. Osc1(Waveform.Saw, 0.7f), .. Osc2(Waveform.Square, -1200, 0.4f), .. Filter(FilterType.LowPass24, 380, 0.3f, 0.2f), .. FilterEnv(0.001f, 0.14f, 0f, 0.1f, 0.45f),
            .. Amp(0.001f, 0.3f, 0.5f, 0.05f), .. Arp(ArpMode.Up, "1/8", 2, 0.6f), .. Chorus(0.1f),
        ]),
        Patch("KALIMBA LOOP", [
            .. Instrument(0.6f, 0.25f), .. Arp(ArpMode.UpDown, "1/8", 2, 0.8f), .. SyncedDelay(0.35f, "1/8.", 0.45f), (ParamId.Spread, 0.5f), Volume(0.75f),
        ], sample: "KALIMBA B4"),
        Patch("HARP RIPPLE", [
            .. Instrument(1.2f, 0.4f), .. Arp(ArpMode.UpDown, "1/16", 3, 0.9f), (ParamId.Spread, 0.6f), (ParamId.ReverbDecay, 4.5f),
        ], sample: "HARP D4"),
        Patch("TRANCE GATE", [
            .. Osc1(Waveform.Saw), .. Unison(3, 28), (ParamId.Polyphony, 5), .. Filter(FilterType.LowPass12, 4000, 0.1f), .. SyncedLfo(2, LfoShape.Sine, "4 BAR"),
            .. Route(7, ModSource.Lfo2, ModDest.Cutoff, 0.2f), .. Amp(0.02f, 0.3f, 1f, 0.5f), (ParamId.Spread, 0.9f), .. Gate(0.95f, "1/8"), .. SyncedDelay(0.2f, "1/8.", 0.4f), .. Reverb(0.3f, 3f), Volume(0.4f),
        ]),
        Patch("PUMPING PAD", [
            // LFO 2 ramps the level up once a beat, as if ducked by a kick drum.
            .. Osc1(Waveform.Saw, 0.7f), .. Osc2(Waveform.Saw, 12, 0.6f), .. Filter(FilterType.LowPass24, 1800, 0.1f), .. SyncedLfo(2, LfoShape.RampUp, "1/4"), (ParamId.Mod4Amount, 0.8f),
            .. Amp(0.1f, 0.3f, 1f, 1f), (ParamId.Spread, 0.6f), .. Chorus(0.35f), .. Reverb(0.25f, 3f), Volume(0.35f),
        ]),
        Patch("RANDOM STEPS", [
            .. Osc1(Waveform.Saw, 0.6f), .. Osc2(Waveform.Square, -1200, 0.5f), .. Filter(FilterType.LowPass24, 900, 0.5f, 0.1f), .. SyncedLfo(2, LfoShape.SampleHold, "1/16"),
            .. Route(7, ModSource.Lfo2, ModDest.Cutoff, 0.4f), .. Amp(0.01f, 0.3f, 1f, 0.3f), (ParamId.Spread, 0.4f), .. SyncedDelay(0.25f, "1/8.", 0.4f), .. Reverb(0.2f, 2f), Volume(0.28f),
        ]),
        Patch("TABLE STEPS", [
            .. Wavetable(0.45f), .. SyncedLfo(3, LfoShape.SampleHold, "1/8"), (ParamId.Mod5Amount, 0.45f), .. Filter(FilterType.LowPass12, 5000, 0.1f),
            .. Amp(0.01f, 0.3f, 1f, 0.6f), (ParamId.Spread, 0.5f), .. Chorus(0.3f), .. SyncedDelay(0.25f, "1/4", 0.4f), .. Reverb(0.3f, 3f),
        ], wavetable: "SYNC"),
        Patch("DUB CHORDS", [
            // One key plays a minor chord into a long, dark delay.
            .. Osc1(Waveform.Saw, 0.6f), .. Osc2(Waveform.Saw, 300, 0.5f), .. Osc3(Waveform.Saw, 700, 0.5f), .. Filter(FilterType.BandPass, 700, 0.35f), .. FilterEnv(0.001f, 0.2f, 0f, 0.2f, 0.25f),
            .. Lfo(3, LfoShape.Drift, 0.1f), .. Route(7, ModSource.Lfo3, ModDest.Cutoff, 0.2f), .. Amp(0.002f, 0.25f, 0f, 0.2f),
            .. SyncedDelay(0.7f, "1/8.", 0.82f, 3500), .. Reverb(0.35f, 4f, 0.8f), Volume(0.8f),
        ]),
        Patch("VOX STUTTER", [
            .. Grains(0.4f, 0.12f, 35f, 0.05f, 0.25f, 0f, 0.3f), .. Amp(0.02f, 0.3f, 1f, 0.5f), .. Gate(0.95f, "1/8T"), .. SyncedDelay(0.3f, "1/8.", 0.45f), (ParamId.ReverbDecay, 3f), Volume(1),
        ], source: "VOX"),
    ];

    // Slow, evolving sounds: hold one low note for a long time.
    private static PatchFile[] Drones() =>
    [
        Patch("ABYSS", [
            .. Osc1(Waveform.Saw, 0.6f), .. Osc2(Waveform.Saw, -1194, 0.6f), .. Osc3(Waveform.Sine, -1200, 0.5f), (ParamId.Drift, 0.5f),
            .. Filter(FilterType.LowPass24, 260, 0.3f, 0.2f), .. Lfo(3, LfoShape.Drift, 0.08f), .. Route(7, ModSource.Lfo3, ModDest.Cutoff, 0.35f),
            .. Amp(4f, 1f, 1f, 7f), (ParamId.Spread, 0.4f), .. Reverb(0.55f, 12f, 1f), Volume(0.26f),
        ]),
        Patch("TANPURA", [
            // A buzzing root, a fifth and an octave, with a resonance that keeps moving across the overtones.
            .. Osc1(Waveform.Square, 0.5f, 0.08f), .. Osc2(Waveform.Square, 702, 0.35f, pulseWidth: 0.1f), .. Osc3(Waveform.Saw, -1200, 0.35f), (ParamId.Drift, 0.25f),
            .. Filter(FilterType.LowPass12, 1400, 0.72f), .. Lfo(2, LfoShape.Sine, 0.17f), .. Route(7, ModSource.Lfo2, ModDest.Cutoff, 0.2f),
            .. Lfo(3, LfoShape.Drift, 0.12f), .. Route(8, ModSource.Lfo3, ModDest.Osc2Pitch, 0.002f),
            .. Amp(1.5f, 1f, 1f, 4f), .. Chorus(0.25f), .. Reverb(0.35f, 5f, 0.8f), Volume(0.4f),
        ]),
        Patch("HARMONIC DRIFT", [
            .. Wavetable(0.35f), .. Osc2(Waveform.Sine, -1200, 0.4f), .. Lfo(3, LfoShape.Drift, 0.07f), (ParamId.Mod5Amount, 0.35f), .. Unison(2, 10),
            .. Filter(FilterType.LowPass12, 3500, 0.1f), .. Amp(3f, 1f, 1f, 6f), (ParamId.Spread, 0.8f), .. Phaser(0.4f, 0.05f, 0.8f, 0.4f), .. Reverb(0.5f, 9f, 0.95f), Volume(0.2f),
        ], wavetable: "HARMONIC"),
        Patch("THROAT SONG", [
            .. Wavetable(0.6f), .. Osc2(Waveform.Saw, 0, 0.25f), .. Lfo(3, LfoShape.Drift, 0.15f), (ParamId.Mod5Amount, 0.4f), (ParamId.Drift, 0.3f),
            .. Filter(FilterType.LowPass12, 1200, 0.68f), .. Lfo(2, LfoShape.SampleHold, 0.4f), .. Route(7, ModSource.Lfo2, ModDest.Cutoff, 0.12f), .. Route(8, ModSource.Lfo3, ModDest.Cutoff, 0.15f),
            .. Amp(0.8f, 1f, 1f, 2.5f), .. Reverb(0.45f, 6f, 0.9f),
        ], wavetable: "FORMANT"),
        Patch("FOLDED EARTH", [
            .. Wavetable(0.12f), .. Osc2(Waveform.Sine, -1200, 0.4f), .. Lfo(3, LfoShape.Drift, 0.06f), (ParamId.Mod5Amount, 0.2f), .. Filter(FilterType.LowPass24, 900, 0.15f, 0.2f),
            .. Lfo(2, LfoShape.Sine, 0.09f), .. Route(7, ModSource.Lfo2, ModDest.Cutoff, 0.2f), .. Amp(3f, 1f, 1f, 6f), .. Reverb(0.5f, 10f, 1f), Volume(0.33f),
        ], wavetable: "FOLD"),
        Patch("METAL SKY", [
            .. Fm(6), .. Op(1, 1, 0.8f), .. Op(2, 1.41f, 0.5f), .. Op(3, 2.76f, 0.35f), .. Op(4, 0.5f, 0.3f), .. Lfo(2, LfoShape.Drift, 0.12f), .. Route(7, ModSource.Lfo2, ModDest.FmAmount, 0.7f),
            .. Filter(FilterType.LowPass12, 3500), .. Amp(4f, 1f, 1f, 7f), (ParamId.Spread, 0.5f), .. Chorus(0.4f, 0.2f, 0.8f), .. Reverb(0.6f, 12f, 1f), Volume(0.45f),
        ]),
        Patch("SINGING BOWL", [
            // Each pair of partials sits a little off the other, so the bowl beats as it rings.
            .. Fm(8), .. Op(1, 1, 1f, 14f, 0f), .. Op(2, 2.76f, 0.5f, 9f, 0f), .. Op(3, 5.4f, 0.25f, 5f, 0f), .. Op(4, 9, 0.12f, 2f, 0f), .. Osc2(Waveform.Sine, 5, 0.4f),
            .. Amp(0.02f, 14f, 0f, 6f), .. Tremolo(0.25f, 0.7f, 0.5f), .. Reverb(0.45f, 8f, 0.9f),
        ]),
        Patch("SOLAR WIND", [
            // Two filtered noise sweeps with no pitch of their own; the key only shifts the filter.
            .. Osc1(Waveform.Sine, 0f), (ParamId.NoiseLevel, 0.8f), (ParamId.NoiseColor, 0.3f), .. Filter(FilterType.BandPass, 700, 0.8f), (ParamId.Mod3Amount, 1f),
            .. Lfo(3, LfoShape.Drift, 0.1f), .. Route(7, ModSource.Lfo3, ModDest.Cutoff, 0.35f), .. Lfo(2, LfoShape.Drift, 0.23f), (ParamId.Mod4Amount, 0.4f),
            .. Amp(3f, 1f, 1f, 5f), (ParamId.Spread, 0.7f), .. Phaser(0.6f, 0.06f, 0.9f, 0.5f, 8), .. Reverb(0.6f, 9f, 1f), Volume(0.8f),
        ]),
        Patch("ENGINE ROOM", [
            .. Osc1(Waveform.Square, 0.5f, 0.3f), .. Osc2(Waveform.Saw, -1208, 0.5f), (ParamId.NoiseLevel, 0.25f), (ParamId.NoiseColor, 0.8f), .. Filter(FilterType.LowPass24, 320, 0.35f, 0.4f),
            .. Lfo(1, LfoShape.Triangle, 3.2f), .. Route(2, ModSource.Lfo1, ModDest.Cutoff, 0.1f), .. Lfo(3, LfoShape.Drift, 0.1f), .. Route(7, ModSource.Lfo3, ModDest.Cutoff, 0.2f),
            .. Amp(2f, 1f, 1f, 3f), .. Drive(0.4f, 10, 2500, DriveShape.Tube), .. Reverb(0.35f, 4f, 0.8f), Volume(0.32f),
        ]),
        Patch("RADIO GHOST", [
            .. Fm(2, 0.3f), .. Op(1, 1, 1f), .. Op(2, 1.5f, 0.3f), .. Op(3, 0.25f, 0.25f), .. Op(4, 3.5f, 0.2f), .. Lfo(2, LfoShape.Drift, 0.5f), .. Route(7, ModSource.Lfo2, ModDest.FmAmount, 0.8f),
            (ParamId.NoiseLevel, 0.08f), .. Filter(FilterType.BandPass, 800, 0.2f), (ParamId.Mod3Amount, 0.8f), .. Lfo(3, LfoShape.Drift, 0.2f), .. Route(8, ModSource.Lfo3, ModDest.Cutoff, 0.25f),
            .. Amp(1.5f, 1f, 1f, 3f), .. Crush(0.6f, 7, 9000, 0.15f), .. SyncedDelay(0.3f, "1/4", 0.5f, 2500), (ParamId.DelayMode, (int)DelayMode.Stereo), .. Reverb(0.5f, 7f, 0.9f), Volume(0.65f),
        ]),
        Patch("GLACIER", [
            .. SampledPad(4f, 8f, 0.65f), (ParamId.Spread, 0.25f), (ParamId.Osc1Pitch, -1200), .. Filter(FilterType.LowPass12, 4000, 0.1f), .. Lfo(3, LfoShape.Drift, 0.07f), .. Route(7, ModSource.Lfo3, ModDest.Cutoff, 0.25f),
            (ParamId.FlangerMix, 0.4f), (ParamId.FlangerRate, 0.04f), (ParamId.FlangerDepth, 0.8f), (ParamId.ReverbDecay, 14f), (ParamId.ReverbSize, 1f), Volume(1),
        ], sample: "SHIMMER E4"),
        Patch("CATHEDRAL HUM", [
            .. SampledPad(2.5f, 6f, 0.7f), .. Osc2(Waveform.Sine, -1200, 0.06f), .. Filter(FilterType.LowPass12, 1600, 0.1f),
            .. Lfo(3, LfoShape.Drift, 0.09f), .. Route(7, ModSource.Lfo3, ModDest.Cutoff, 0.2f), (ParamId.ReverbDecay, 14f), (ParamId.ReverbSize, 1f), Volume(0.4f),
        ], sample: "ORGAN C4"),
    ];
}
