using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>Master tempo and the arpeggiator.</summary>
public sealed class ClockControls
{
    private static readonly string[] ModeCodes = ["OFF", "UP", "DOWN", "UP/DN", "RAND", "PLAYED"];

    public ParamControl Tempo { get; } = ParamControl.Linear("TEMPO", ParamId.Tempo, 40, 240, 200, 1, EngineDefaults.Tempo,
        v => ($"{v:0}", "BPM"));
    public ParamControl Swing { get; } = ParamControl.Linear("SWING", ParamId.Swing, 0, 0.5f, 50, 1, 0,
        v => ($"{MathF.Round(50 + v * 50):0}", "% LONG"));
    public ParamControl Mode { get; }
    public ParamControl Division { get; } = ParamControl.Choice("RATE", ParamId.ArpDivision, NoteDivisions.Names.Length,
        EngineDefaults.ArpDivision, i => (NoteDivisions.Names[i], "STEP"));
    public ParamControl Octaves { get; } = ParamControl.Linear("OCT", ParamId.ArpOctaves, 1, 4, 3, 1, 1,
        v => ($"{v:0}", v <= 1 ? "OCTAVE" : "OCTAVES"));
    public ParamControl Gate { get; } = ParamControl.Linear("GATE", ParamId.ArpGate, 0.05f, 1, 95, 2, EngineDefaults.ArpGate, Formats.Percent);
    public ParamControl Latch { get; } = ParamControl.Choice("LATCH", ParamId.ArpLatch, 2, 0, i => (i == 0 ? "OFF" : "ON", "LATCH"));

    public ClockControls()
    {
        Mode = ParamControl.Choice("MODE", ParamId.ArpMode, ModeCodes.Length, 0,
            i => (ModeCodes[i], i == 0 ? "ARP OFF" : IsLatched ? "LATCHED" : "CLICK:LATCH"));
    }

    public bool IsOn => Mode.Value >= 1;
    public bool IsLatched => Latch.Value >= 0.5f;

    public IEnumerable<ParamControl> All => [Tempo, Swing, Mode, Division, Octaves, Gate, Latch];
}
