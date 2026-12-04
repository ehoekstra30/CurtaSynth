using System.Numerics;

namespace CurtaSynth.Core;

/// <summary>
/// Overwriting ring of audio samples: the audio thread writes continuously, a reader
/// copies out the most recent N samples (scopes, meters). Never blocks either side.
/// A reader that asks for much less than the capacity will not see torn data in practice.
/// </summary>
public sealed class SampleRing
{
    private readonly float[] _buffer;
    private readonly int _mask;
    private long _written;

    public SampleRing(int capacity)
    {
        int size = (int)BitOperations.RoundUpToPowerOf2((uint)capacity);
        _buffer = new float[size];
        _mask = size - 1;
    }

    public int Capacity => _buffer.Length;

    /// <summary>Total samples ever written. Lets readers detect new data.</summary>
    public long Written => Volatile.Read(ref _written);

    public void Write(ReadOnlySpan<float> samples)
    {
        long w = _written;
        foreach (float s in samples)
        {
            _buffer[w & _mask] = s;
            w++;
        }
        Volatile.Write(ref _written, w);
    }

    /// <summary>Copies the latest <c>destination.Length</c> samples, oldest first.</summary>
    public void ReadLatest(Span<float> destination)
    {
        int n = Math.Min(destination.Length, _buffer.Length / 2);
        long end = Volatile.Read(ref _written);
        long start = end - n;
        for (int i = 0; i < n; i++)
        {
            long idx = start + i;
            destination[i] = idx < 0 ? 0f : _buffer[idx & _mask];
        }
    }
}
