using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Every oscillator parameter control, shared by the pages that show them. Pages decide
/// layout and visibility; this decides ranges, defaults and display formats.
/// </summary>
public sealed class OscControls
{
    private static readonly string[] ModelCodes = ["VA", "WT", "FM", "GRAIN", "SMPL"];
    private static readonly string[] ModelNames = ["ANALOG", "WAVETABLE", "FREQ MOD", "GRANULAR", "SAMPLER"];
    private static readonly string[] WaveNames = ["SINE", "TRI", "SAW", "SQR"];
    private static readonly string[] ModCodes = ["OFF", "SYNC", "RING"];
    private static readonly string[] ModNames = ["FREE", "TO OSC 1", "X OSC 1"];

    public OscControls(ContentLibrary content)
    {
        Content = content;

        Model = ParamControl.Choice("MODEL", ParamId.OscModel, ModelCodes.Length, (int)EngineDefaults.Model,
            i => (ModelCodes[i], ModelNames[i]));
        // PITCH: turn for semitones, hold and turn for cents.
        Pitch = ParamControl.Linear("PITCH", ParamId.Osc1Pitch, -2400, 2400, 4800, 100, EngineDefaults.Osc1Pitch, Formats.Semitones);
        Wave = ParamControl.Choice("WAVE", ParamId.Osc1Waveform, WaveNames, (int)EngineDefaults.Osc1Waveform);
        PulseWidth = ParamControl.Linear("PW", ParamId.Osc1PulseWidth, 0.05f, 0.95f, 90, 2, EngineDefaults.PulseWidth, Formats.Percent);

        // Oscillator section: mixer levels, OSC 2 / OSC 3, noise.
        Osc1Mix = ParamControl.Linear("OSC 1", ParamId.Osc1Mix, 0, 1, 100, 2, EngineDefaults.Osc1Mix, Formats.Percent);
        for (int o = 0; o < 2; o++)
        {
            int stride = (ParamId.Osc3Wave - ParamId.Osc2Wave) * o;
            OscWave[o] = ParamControl.Choice("WAVE", ParamId.Osc2Wave + stride, WaveNames, (int)EngineDefaults.OtherOscWave);
            OscPitch[o] = ParamControl.Linear("PITCH", ParamId.Osc2Pitch + stride, -2400, 2400, 4800, 100, 0, Formats.Semitones);
            OscPulseWidth[o] = ParamControl.Linear("PW", ParamId.Osc2PulseWidth + stride, 0.05f, 0.95f, 90, 2, EngineDefaults.PulseWidth, Formats.Percent);
            OscMod[o] = ParamControl.Choice("MOD", ParamId.Osc2Mod + stride, ModCodes.Length, 0, i => (ModCodes[i], ModNames[i]));
            OscLevel[o] = ParamControl.Linear($"OSC {o + 2}", ParamId.Osc2Level + stride, 0, 1, 100, 2, 0, Formats.Percent);
        }
        NoiseLevel = ParamControl.Linear("NOISE", ParamId.NoiseLevel, 0, 1, 100, 2, 0, Formats.Percent);
        NoiseColor = ParamControl.Linear("COLOR", ParamId.NoiseColor, 0, 1, 100, 2, EngineDefaults.NoiseColor,
            v => ($"{MathF.Round(v * 100):0}", v < 0.05f ? "WHITE" : v < 0.5f ? "PINKISH" : "DARK"));
        Osc1Mix.ClickTarget = () => PageKeys.Osc;
        OscLevel[0].ClickTarget = OscLevel[1].ClickTarget = () => PageKeys.Osc23;

        WtTable = ParamControl.Choice("TABLE", ParamId.WtTable, content.Wavetables.Count, 0,
            i => Formats.Indexed(i, content.Wavetables.Name(i)));
        WtPosition = ParamControl.Linear("POSITION", ParamId.WtPosition, 0, 1, 200, 2, EngineDefaults.WtPosition, Formats.Percent);

        FmAlgorithm = ParamControl.Choice("ALGO", ParamId.FmAlgorithm, FmAlgorithms.Count, EngineDefaults.FmAlgorithm,
            i => ($"{i + 1}", FmAlgorithms.CarrierCount(i) == 1 ? "1 CARRIER" : $"{FmAlgorithms.CarrierCount(i)} CARRIERS"));
        FmFeedback = ParamControl.Linear("FEEDBACK", ParamId.FmFeedback, 0, 1, 100, 2, EngineDefaults.FmFeedback, Formats.Percent);
        for (int op = 0; op < FmAlgorithms.Operators; op++)
        {
            FmRatio[op] = ParamControl.Values($"RATIO {op + 1}", ParamId.FmRatio1 + op, FmAlgorithms.Ratios, EngineDefaults.FmRatio[op], Formats.Ratio);
            FmLevel[op] = ParamControl.Linear($"LEVEL {op + 1}", ParamId.FmLevel1 + op, 0, 1, 100, 2, EngineDefaults.FmLevel[op], Formats.Percent);
            FmDecay[op] = ParamControl.Exponential($"DECAY {op + 1}", ParamId.FmDecay1 + op, 0.005f, 20f, 200, 4, EngineDefaults.FmDecay[op], Formats.Time);
            FmSustain[op] = ParamControl.Linear($"SUST {op + 1}", ParamId.FmSustain1 + op, 0, 1, 100, 2, EngineDefaults.FmSustain[op], Formats.Percent);
        }

        GrSource = ParamControl.Choice("SOURCE", ParamId.GrSource, content.Samples.Count, 0,
            i => Formats.Indexed(i, content.Samples.Name(i)));
        GrPosition = ParamControl.Linear("POSITION", ParamId.GrPosition, 0, 1, 200, 2, EngineDefaults.GrPosition, Formats.Percent);
        GrSize = ParamControl.Exponential("SIZE", ParamId.GrSize, 0.005f, 2f, 200, 4, EngineDefaults.GrSize, Formats.Time);
        GrDensity = ParamControl.Exponential("DENSITY", ParamId.GrDensity, 1f, 200f, 200, 4, EngineDefaults.GrDensity, Formats.PerSecond);
        GrSpray = ParamControl.Linear("SPRAY", ParamId.GrSpray, 0, 1, 100, 2, EngineDefaults.GrSpray, Formats.Percent);
        GrScan = ParamControl.Linear("SCAN", ParamId.GrScan, -2, 2, 400, 5, EngineDefaults.GrScan, Formats.SignedPercent);
        GrPitchRandom = ParamControl.Linear("PITCH RND", ParamId.GrPitchRandom, 0, 1200, 240, 2, EngineDefaults.GrPitchRandom,
            c => ($"{c:0}", "CENT"));
        GrShape = ParamControl.Linear("SHAPE", ParamId.GrShape, 0, 1, 100, 2, EngineDefaults.GrShape,
            v => ($"{MathF.Round(v * 100):0}", v < 0.05f ? "SMOOTH" : v > 0.95f ? "HARD" : "%"));

        // Encoder clicks: the FM pages cycle OSC 1 → FM OPS (ratio, level) → FM ENV (decay,
        // sustain) → FM OPS; the granular controls flip between OSC 1 and GRAIN MOTION.
        FmAlgorithm.ClickTarget = FmFeedback.ClickTarget = () => PageKeys.FmOps;
        for (int op = 0; op < FmAlgorithms.Operators; op++)
        {
            FmRatio[op].ClickTarget = FmLevel[op].ClickTarget = () => PageKeys.FmEnv;
            FmDecay[op].ClickTarget = FmSustain[op].ClickTarget = () => PageKeys.FmOps;
        }
        foreach (ParamControl c in new[] { GrPosition, GrSize, GrDensity, GrSpray }) c.ClickTarget = () => PageKeys.GrainMotion;
        foreach (ParamControl c in new[] { GrScan, GrPitchRandom, GrShape }) c.ClickTarget = () => PageKeys.Osc;

        SmpSource = ParamControl.Choice("SOURCE", ParamId.SmpSource, content.Samples.Count, 0,
            i => Formats.Indexed(i, content.Samples.Name(i)));
        SmpStart = ParamControl.Linear("START", ParamId.SmpStart, 0, 1, 1000, 10, 0, Formats.Percent);
        SmpEnd = ParamControl.Linear("END", ParamId.SmpEnd, 0, 1, 1000, 10, EngineDefaults.SmpEnd, Formats.Percent);
        SmpLoop = ParamControl.Choice("LOOP", ParamId.SmpLoop, 2, 0, i => i == 0 ? ("OFF", "ONE SHOT") : ("ON", "LOOP REGION"));

        content.Samples.Added += count => // e.g. a fresh render, or a file picked in the library
        {
            GrSource.ExtendChoices(count);
            SmpSource.ExtendChoices(count);
        };
    }

    public ContentLibrary Content { get; }

    /// <summary>Every engine parameter here, for patches.</summary>
    public IEnumerable<ParamControl> All =>
    [
        Model, Pitch, Wave, PulseWidth, WtTable, WtPosition, FmAlgorithm, FmFeedback,
        Osc1Mix, .. OscWave, .. OscPitch, .. OscPulseWidth, .. OscMod, .. OscLevel, NoiseLevel, NoiseColor,
        .. FmRatio, .. FmLevel, .. FmDecay, .. FmSustain,
        GrSource, GrPosition, GrSize, GrDensity, GrSpray, GrScan, GrPitchRandom, GrShape,
        SmpSource, SmpStart, SmpEnd, SmpLoop,
    ];
    public OscModel CurrentModel => (OscModel)(int)Model.Value;

    public ParamControl Model { get; }
    public ParamControl Pitch { get; }
    public ParamControl Wave { get; }
    public ParamControl PulseWidth { get; }

    public ParamControl Osc1Mix { get; }
    /// <summary>OSC 2 at [0], OSC 3 at [1].</summary>
    public ParamControl[] OscWave { get; } = new ParamControl[2];
    public ParamControl[] OscPitch { get; } = new ParamControl[2];
    public ParamControl[] OscPulseWidth { get; } = new ParamControl[2];
    public ParamControl[] OscMod { get; } = new ParamControl[2];
    public ParamControl[] OscLevel { get; } = new ParamControl[2];
    public ParamControl NoiseLevel { get; }
    public ParamControl NoiseColor { get; }

    public ParamControl WtTable { get; }
    public ParamControl WtPosition { get; }

    public ParamControl FmAlgorithm { get; }
    public ParamControl FmFeedback { get; }
    public ParamControl[] FmRatio { get; } = new ParamControl[FmAlgorithms.Operators];
    public ParamControl[] FmLevel { get; } = new ParamControl[FmAlgorithms.Operators];
    public ParamControl[] FmDecay { get; } = new ParamControl[FmAlgorithms.Operators];
    public ParamControl[] FmSustain { get; } = new ParamControl[FmAlgorithms.Operators];

    public ParamControl SmpSource { get; }
    public ParamControl SmpStart { get; }
    public ParamControl SmpEnd { get; }
    public ParamControl SmpLoop { get; }

    public ParamControl GrSource { get; }
    public ParamControl GrPosition { get; }
    public ParamControl GrSize { get; }
    public ParamControl GrDensity { get; }
    public ParamControl GrSpray { get; }
    public ParamControl GrScan { get; }
    public ParamControl GrPitchRandom { get; }
    public ParamControl GrShape { get; }
}
