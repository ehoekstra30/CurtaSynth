namespace CurtaSynth.Core;

/// <summary>Musical note lengths for tempo sync, in beats (quarter notes).</summary>
public static class NoteDivisions
{
    public static readonly string[] Names =
        ["8 BAR", "4 BAR", "2 BAR", "1 BAR", "1/2", "1/4.", "1/4", "1/4T", "1/8.", "1/8", "1/8T", "1/16.", "1/16", "1/16T", "1/32"];

    public static readonly float[] Beats =
        [32f, 16f, 8f, 4f, 2f, 1.5f, 1f, 2f / 3f, 0.75f, 0.5f, 1f / 3f, 0.375f, 0.25f, 1f / 6f, 0.125f];

    public static float BeatsOf(int index) => Beats[Math.Clamp(index, 0, Beats.Length - 1)];

    public static float Seconds(int index, float bpm) => BeatsOf(index) * 60f / Math.Max(1f, bpm);
}

/// <summary>Engine → UI: the arpeggiator's current pattern and step, for the ARP page.</summary>
public sealed class ArpMonitor
{
    public const int MaxSteps = 64;

    private readonly int[] _sequence = new int[MaxSteps];
    private int _length, _step = -1;
    private long _steps;

    public void Publish(ReadOnlySpan<int> sequence, int step, long totalSteps)
    {
        int n = Math.Min(MaxSteps, sequence.Length);
        sequence[..n].CopyTo(_sequence);
        Volatile.Write(ref _step, step);
        Volatile.Write(ref _steps, totalSteps);
        Volatile.Write(ref _length, n);
    }

    /// <summary>Copies the pattern; returns its length. <paramref name="step"/> is the playing position (−1 = stopped).</summary>
    public int Read(Span<int> sequence, out int step, out long totalSteps)
    {
        int n = Math.Min(Volatile.Read(ref _length), sequence.Length);
        _sequence.AsSpan(0, n).CopyTo(sequence);
        step = Volatile.Read(ref _step);
        totalSteps = Volatile.Read(ref _steps);
        return n;
    }

    /// <summary>The note playing now, or null.</summary>
    public int? Current
    {
        get
        {
            int step = Volatile.Read(ref _step), n = Volatile.Read(ref _length);
            return step >= 0 && step < n ? _sequence[step] : null;
        }
    }
}
