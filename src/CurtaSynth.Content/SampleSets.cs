namespace CurtaSynth.Content;

/// <summary>A multisample set: one instrument recorded at several notes ("PIANO C3", "PIANO C4"…), or a single file.</summary>
/// <param name="Name">What to show: the shared name ("PIANO"), or the file's own name.</param>
/// <param name="Files">The files, lowest root note first.</param>
/// <param name="Representative">The file to use where one is needed (a CREATE bed, the SAMPLER source): the one nearest middle C.</param>
public sealed record SampleSet(string Name, IReadOnlyList<string> Files, string Representative)
{
    public bool IsMulti => Files.Count > 1;
}

/// <summary>
/// Files in one folder whose names differ only in a note word belong together. Pickers show
/// a set as one entry; the sampler plays the recording nearest each key.
/// </summary>
public static class SampleSets
{
    /// <summary>The name without its note word (and anything after it, e.g. a take number), or null if it has no note.</summary>
    public static string? BaseName(string name)
    {
        string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int w = words.Length - 1; w >= Math.Max(1, words.Length - 2); w--)
            if (SampleSource.ParseRoot(words[w]) is not null) return string.Join(' ', words[..w]);
        return null;
    }

    /// <summary>Groups files (paths; one folder's worth) into sets, in name order.</summary>
    public static IReadOnlyList<SampleSet> Group(IEnumerable<string> files)
    {
        var sets = new List<SampleSet>();
        foreach (var group in files.GroupBy(f => BaseName(Path.GetFileNameWithoutExtension(f)) is { } b ? "\u0001" + b : f,
                     StringComparer.OrdinalIgnoreCase))
        {
            var members = group.OrderBy(f => SampleSource.ParseRoot(Path.GetFileNameWithoutExtension(f)) ?? 0).ToList();
            string name = members.Count > 1 ? group.Key[1..] : Path.GetFileNameWithoutExtension(members[0]);
            string representative = members.MinBy(f => Math.Abs((SampleSource.ParseRoot(Path.GetFileNameWithoutExtension(f)) ?? 60) - 60))!;
            sets.Add(new SampleSet(name.ToUpperInvariant(), members, representative));
        }
        return [.. sets.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
    }
}
