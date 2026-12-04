using System.Numerics;

namespace CurtaSynth.Core;

/// <summary>
/// Lock-free, allocation-free single-producer / single-consumer queue.
/// One thread may call <see cref="TryEnqueue"/>, one other thread may call <see cref="TryDequeue"/>.
/// </summary>
public sealed class SpscQueue<T> where T : struct
{
    private readonly T[] _items;
    private readonly int _mask;
    private long _head; // next slot to read  (written by consumer)
    private long _tail; // next slot to write (written by producer)

    public SpscQueue(int capacity)
    {
        if (capacity < 2) throw new ArgumentOutOfRangeException(nameof(capacity));
        int size = (int)BitOperations.RoundUpToPowerOf2((uint)capacity);
        _items = new T[size];
        _mask = size - 1;
    }

    public int Capacity => _items.Length;

    public bool TryEnqueue(in T item)
    {
        long tail = _tail;
        if (tail - Volatile.Read(ref _head) >= _items.Length) return false;
        _items[tail & _mask] = item;
        Volatile.Write(ref _tail, tail + 1);
        return true;
    }

    public bool TryDequeue(out T item)
    {
        long head = _head;
        if (head >= Volatile.Read(ref _tail))
        {
            item = default;
            return false;
        }
        item = _items[head & _mask];
        Volatile.Write(ref _head, head + 1);
        return true;
    }
}
