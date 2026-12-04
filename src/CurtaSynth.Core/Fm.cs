namespace CurtaSynth.Core;

/// <summary>
/// The 8 four-operator FM algorithms (TX81Z / Digitone family). Operators are numbered 1..4
/// in the UI and 0..3 here; a modulator always has a higher number than its targets, so
/// computing 4 → 1 in order is always valid. Shared by the engine and the algorithm diagram.
/// </summary>
public static class FmAlgorithms
{
    public const int Count = 8;
    public const int Operators = 4;

    private const byte Op1 = 1, Op2 = 2, Op3 = 4, Op4 = 8;

    /// <summary>[algorithm][target op] = bitmask of the ops that modulate it.</summary>
    private static readonly byte[][] ModulatorMasks =
    [
        [Op2, Op3, Op4, 0],                   // 1: 4→3→2→1
        [Op2, Op3 | Op4, 0, 0],               // 2: (3+4)→2→1
        [Op2 | Op3, 0, Op4, 0],               // 3: 4→3→1, 2→1
        [Op3, Op3, Op4, 0],                   // 4: 4→3→(1,2)
        [Op2, 0, Op4, 0],                     // 5: 2→1, 4→3
        [Op4, Op4, Op4, 0],                   // 6: 4→(1,2,3)
        [0, 0, Op4, 0],                       // 7: 4→3, 1, 2
        [0, 0, 0, 0],                         // 8: all carriers (additive)
    ];

    private static readonly byte[] CarrierMasks =
    [
        Op1, Op1, Op1, Op1 | Op2, Op1 | Op3, Op1 | Op2 | Op3, Op1 | Op2 | Op3, Op1 | Op2 | Op3 | Op4,
    ];

    public static int Modulators(int algorithm, int op) => ModulatorMasks[Clamp(algorithm)][op];

    public static bool IsCarrier(int algorithm, int op) => (CarrierMasks[Clamp(algorithm)] & (1 << op)) != 0;

    public static int CarrierCount(int algorithm) => System.Numerics.BitOperations.PopCount(CarrierMasks[Clamp(algorithm)]);

    private static int Clamp(int algorithm) => Math.Clamp(algorithm, 0, Count - 1);

    /// <summary>Musically useful operator ratios, including a few inharmonic ones for bells and metals.</summary>
    public static readonly float[] Ratios =
        [0.25f, 0.5f, 0.75f, 1f, 1.41f, 1.5f, 2f, 2.5f, 2.76f, 3f, 3.5f, 4f, 4.5f, 5f, 5.4f, 6f, 7f, 8f, 9f, 10f, 11f, 12f, 13f, 14f, 15f, 16f];
}
