namespace CurtaSynth.Core;

/// <summary>
/// Engine → UI telemetry: the grains currently sounding in the newest voice. Written once per
/// block by the audio thread; a torn read just misdraws a grain for one frame.
/// </summary>
public sealed class GrainMonitor
{
    public const int MaxGrains = 32;

    private readonly float[] _positions = new float[MaxGrains];
    private readonly float[] _amplitudes = new float[MaxGrains];
    private int _count;

    /// <summary>Audio thread: publish up to <see cref="MaxGrains"/> grains (position 0..1 in the source, amplitude 0..1).</summary>
    public void Publish(ReadOnlySpan<float> positions, ReadOnlySpan<float> amplitudes)
    {
        int n = Math.Min(MaxGrains, positions.Length);
        positions[..n].CopyTo(_positions);
        amplitudes[..n].CopyTo(_amplitudes);
        Volatile.Write(ref _count, n);
    }

    public int Read(Span<float> positions, Span<float> amplitudes)
    {
        int n = Math.Min(Volatile.Read(ref _count), Math.Min(positions.Length, amplitudes.Length));
        _positions.AsSpan(0, n).CopyTo(positions);
        _amplitudes.AsSpan(0, n).CopyTo(amplitudes);
        return n;
    }
}
