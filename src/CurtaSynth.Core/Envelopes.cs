namespace CurtaSynth.Core;

public enum EnvelopeStage
{
    Idle,
    Attack,
    Hold,
    Decay,
    Sustain,
    Release,
}

/// <summary>
/// Segment shape shared by the engine (which renders it) and the UI (which draws it).
/// <c>curve</c> is -1..+1: positive = fast start / slow finish (analog RC feel),
/// 0 = linear, negative = slow start / fast finish.
/// </summary>
public static class EnvelopeCurve
{
    public const float MaxSteepness = 8f;

    /// <summary>Exponent k for <c>(e^(k·p) − 1) / (e^k − 1)</c>.</summary>
    public static float Steepness(float curve) => -Math.Clamp(curve, -1f, 1f) * MaxSteepness;

    public static bool IsLinear(float k) => MathF.Abs(k) < 1e-4f;

    /// <summary>Normalized progress 0..1 through a segment → normalized output 0..1.</summary>
    public static float Shape(float progress, float curve)
    {
        float k = Steepness(curve);
        float p = Math.Clamp(progress, 0f, 1f);
        return IsLinear(k) ? p : (MathF.Exp(k * p) - 1f) / (MathF.Exp(k) - 1f);
    }
}

/// <summary>
/// Engine → UI telemetry for one envelope (the most recently played voice). Written by the
/// audio thread once per block; read by the UI. A torn read only misplaces a playhead for one frame.
/// </summary>
public sealed class EnvelopeMonitor
{
    private int _stage;
    private float _progress;
    private float _level;

    public void Publish(EnvelopeStage stage, float progress, float level)
    {
        Volatile.Write(ref _progress, progress);
        Volatile.Write(ref _level, level);
        Volatile.Write(ref _stage, (int)stage);
    }

    public (EnvelopeStage Stage, float Progress, float Level) Read() =>
        ((EnvelopeStage)Volatile.Read(ref _stage), Volatile.Read(ref _progress), Volatile.Read(ref _level));
}
