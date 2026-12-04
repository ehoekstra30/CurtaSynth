namespace CurtaSynth.Core;

/// <summary>Mod matrix sources. LFOs, random and note are bipolar (-1..1); envelopes and velocity are 0..1.</summary>
public enum ModSource
{
    None,
    Lfo1,
    Lfo2,
    Lfo3,
    ModEnv,
    AmpEnv,
    Velocity,
    Note,    // keyboard tracking: (note − C4) / 60, so +100% amount on CUTOFF tracks the keyboard 1:1
    Random,  // fixed random value per note
    ModWheel,   // 0..1, MIDI CC 1
    Aftertouch, // 0..1, MIDI channel pressure
    PitchBend,  // −1..1 (bend also moves pitch by BEND RANGE on its own)
}

/// <summary>
/// Mod matrix destinations. What "amount = 100%" means for each:
/// PITCH ±24 semitones, LEVEL ×(1 ± 1), PAN ±full width, CUTOFF ±60 semitones,
/// RESO / WT POS / FM FB / GR POS / GR SPRAY ±full range,
/// FM AMT scales every modulator's level ×(1 ± 1), GR SIZE / GR DENS ×2^(±3),
/// PW ±0.45 (all oscillators), OSC2/OSC3 PITCH ±24 semitones.
/// New destinations are only ever appended: patches store them as numbers.
/// </summary>
public enum ModDest
{
    None,
    Pitch,
    Level,
    Pan,
    Cutoff,
    Resonance,
    WtPosition,
    FmAmount,
    FmFeedback,
    GrPosition,
    GrSize,
    GrDensity,
    GrSpray,
    PulseWidth,
    Osc2Pitch,
    Osc3Pitch,
}

public static class ModMatrix
{
    public const int Slots = 8;
    public const int LfoCount = 3;
    public const int SourceCount = (int)ModSource.PitchBend + 1;
    public const int DestCount = (int)ModDest.Osc3Pitch + 1;

    public static readonly string[] SourceCodes = ["OFF", "LFO1", "LFO2", "LFO3", "MENV", "AENV", "VELO", "NOTE", "RAND", "MWHL", "AFTER", "BEND"];
    public static readonly string[] SourceNames = ["NONE", "LFO 1", "LFO 2", "LFO 3", "MOD ENV", "AMP ENV", "VELOCITY", "KEYTRACK", "RANDOM", "MOD WHEEL", "AFTERTOUCH", "PITCH BEND"];
    public static readonly string[] DestCodes = ["OFF", "PITCH", "LEVEL", "PAN", "CUTOFF", "RESO", "WTPOS", "FMAMT", "FMFB", "GRPOS", "GRSIZE", "GRDENS", "SPRAY", "PW", "O2PIT", "O3PIT"];
    public static readonly string[] DestNames = ["NONE", "PITCH", "LEVEL", "PAN", "FILTER CUT", "FILTER RES", "WT POSITION", "FM AMOUNT", "FM FEEDBACK", "GRAIN POS", "GRAIN SIZE", "GRAIN DENS", "GRAIN SPRAY", "PULSE WIDTH", "OSC 2 PITCH", "OSC 3 PITCH"];

    public static ParamId SourceParam(int slot) => ParamId.Mod1Source + slot * 3;
    public static ParamId DestParam(int slot) => ParamId.Mod1Dest + slot * 3;
    public static ParamId AmountParam(int slot) => ParamId.Mod1Amount + slot * 3;

    public static ParamId LfoParam(int lfo, int field) => ParamId.Lfo1Shape + lfo * 4 + field; // field: 0 shape, 1 rate, 2 mode, 3 phase
}

/// <summary>The six orders the three effects can run in. C = chorus, D = delay, R = reverb.</summary>
/// <summary>
/// The effects chain: every effect always has a place in it (an effect at mix 0 is skipped).
/// The order is one parameter, <see cref="ParamId.FxChain"/>: the permutation's index
/// (Lehmer code), so a reorder is a single atomic, undoable change. Patches store it by name.
/// </summary>
public static class FxChain
{
    public const int Chorus = 0, Delay = 1, Reverb = 2, Tremolo = 3, Drive = 4, Phaser = 5, Flanger = 6, Crush = 7, Eq = 8;
    public const int Count = 9;

    /// <summary>Number of possible orders (9!).</summary>
    public const int Orders = 362880;

    public static readonly string[] Names = ["CHORUS", "DELAY", "REVERB", "TREMOLO", "DRIVE", "PHASER", "FLANGER", "CRUSH", "EQ"];

    /// <summary>INIT order: tone shaping first, then modulation, then time-based effects.</summary>
    public static readonly int[] Default = [Drive, Crush, Eq, Tremolo, Phaser, Flanger, Chorus, Delay, Reverb];

    /// <summary>The three-effect orders patches stored before the chain grew (the old FxOrder parameter).</summary>
    private static readonly int[][] LegacyOrders =
    [
        [Chorus, Delay, Reverb], [Chorus, Reverb, Delay], [Delay, Chorus, Reverb],
        [Delay, Reverb, Chorus], [Reverb, Chorus, Delay], [Reverb, Delay, Chorus],
    ];

    public static int Encode(ReadOnlySpan<int> order)
    {
        Span<bool> used = stackalloc bool[Count];
        int code = 0;
        for (int i = 0; i < Count; i++)
        {
            int rank = 0;
            for (int j = 0; j < order[i]; j++) if (!used[j]) rank++;
            used[order[i]] = true;
            code = code * (Count - i) + rank;
        }
        return code;
    }

    /// <summary>Allocation-free (safe on the audio thread). Out-of-range codes are clamped.</summary>
    public static void Decode(int code, Span<int> order)
    {
        code = Math.Clamp(code, 0, Orders - 1);
        Span<int> ranks = stackalloc int[Count];
        for (int i = Count - 1; i >= 0; i--)
        {
            ranks[i] = code % (Count - i);
            code /= Count - i;
        }
        Span<bool> used = stackalloc bool[Count];
        for (int i = 0; i < Count; i++)
        {
            int fx = 0;
            for (int rank = ranks[i]; ; fx++)
                if (!used[fx] && rank-- == 0) break;
            used[fx] = true;
            order[i] = fx;
        }
    }

    public static int[] Decode(int code)
    {
        var order = new int[Count];
        Decode(code, order);
        return order;
    }

    /// <summary>"DRIVE, CRUSH, ..., REVERB": how patches store the order.</summary>
    public static string Describe(int code) => string.Join(", ", Decode(code).Select(i => Names[i]));

    /// <summary>Parses <see cref="Describe"/>. Effects it doesn't name keep their default places at the front. -1 if unreadable.</summary>
    public static int Parse(string text)
    {
        var named = new List<int>();
        foreach (string part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int fx = Array.IndexOf(Names, part.ToUpperInvariant());
            if (fx < 0 || named.Contains(fx)) return -1;
            named.Add(fx);
        }
        return Encode([.. Default.Where(fx => !named.Contains(fx)), .. named]);
    }

    /// <summary>The old three-effect order index → a full chain (the new effects in front, at their default order).</summary>
    public static int FromLegacyOrder(int order) =>
        Encode([.. Default.Where(fx => fx > Reverb), .. LegacyOrders[Math.Clamp(order, 0, LegacyOrders.Length - 1)]]);
}

/// <summary>Engine → UI: each LFO's current phase and value (newest voice for retriggered LFOs).</summary>
public sealed class LfoMonitor
{
    private readonly float[] _phase = new float[ModMatrix.LfoCount];
    private readonly float[] _value = new float[ModMatrix.LfoCount];

    public void Publish(int lfo, float phase, float value)
    {
        Volatile.Write(ref _phase[lfo], phase);
        Volatile.Write(ref _value[lfo], value);
    }

    public (float Phase, float Value) Read(int lfo) => (Volatile.Read(ref _phase[lfo]), Volatile.Read(ref _value[lfo]));
}

/// <summary>Engine → UI: output peak levels, decaying, for meters.</summary>
public sealed class LevelMonitor
{
    private float _left, _right;

    public void Publish(float left, float right)
    {
        Volatile.Write(ref _left, left);
        Volatile.Write(ref _right, right);
    }

    public (float Left, float Right) Read() => (Volatile.Read(ref _left), Volatile.Read(ref _right));
}
