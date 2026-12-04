namespace CurtaSynth.Content;

/// <summary>Built-in wavetables followed by WAV wavetables found on disk. Fully loaded at startup.</summary>
public sealed class WavetableBank(IReadOnlyList<Wavetable> tables)
{
    public int Count => tables.Count;
    public Wavetable this[int index] => tables[Math.Clamp(index, 0, tables.Count - 1)];
    public string Name(int index) => (uint)index < (uint)tables.Count ? tables[index].Name : "";

    public int IndexOf(string name)
    {
        for (int i = 0; i < tables.Count; i++)
            if (string.Equals(tables[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
