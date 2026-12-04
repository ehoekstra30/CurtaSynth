namespace CurtaSynth.Content;

/// <summary>
/// The list of granular sources: built-ins (always loaded) followed by WAV files found on disk.
/// Files are decoded on a worker thread the first time they're <see cref="Request"/>ed; until
/// then <see cref="Get"/> returns null and the engine plays silence for that source.
/// </summary>
public sealed class SampleBank
{
    /// <summary>Longer files are truncated: keeps memory bounded on small boards.</summary>
    public const double MaxSeconds = 120;

    private readonly Decoders _decoders;

    private sealed class Entry(string name, string? path, SampleSource? loaded)
    {
        public readonly string Name = name;
        public readonly string? Path = path;
        public SampleSource? Loaded = loaded;
        public int Loading;
        public string? Error;
        public readonly int? Root = SampleSource.ParseRoot(name);  // from the name, so sets work before decoding
        public int[] Family = [];                                   // multisample set (indices, incl. itself); replaced, never mutated
    }

    private Entry[] _entries; // replaced (copy-on-write) when a file is added, so the audio thread never sees a half-built list

    internal SampleBank(IEnumerable<SampleSource> builtIns, IEnumerable<string> files, Decoders? decoders = null)
    {
        _decoders = decoders ?? Decoders.Default;
        _entries =
        [
            .. builtIns.Select(s => new Entry(s.Name, null, s)),
            .. files.Select(f => new Entry(Path.GetFileNameWithoutExtension(f), f, null)),
        ];
        LinkFamilies(_entries);
    }

    /// <summary>
    /// Multisample sets: files in the same folder whose names differ only in a note
    /// ("PIANO C3", "PIANO C4", "INIT D3 2"…) belong together; the sampler plays the nearest one.
    /// </summary>
    private static void LinkFamilies(Entry[] entries)
    {
        var groups = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < entries.Length; i++)
        {
            Entry e = entries[i];
            string? key = e.Root is null ? null : FamilyKey(e);
            if (key is null)
            {
                e.Family = [i];
                continue;
            }
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
            list.Add(i);
        }
        foreach (List<int> list in groups.Values)
        {
            int[] family = [.. list];
            foreach (int i in family) entries[i].Family = family;
        }
    }

    /// <summary>Folder + the name without its note word (see <see cref="SampleSets.BaseName"/>).</summary>
    private static string? FamilyKey(Entry e) =>
        SampleSets.BaseName(e.Name) is { } baseName
            ? (e.Path is null ? "" : System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(e.Path))) + "|" + baseName
            : null;

    /// <summary>How many samples are in this one's multisample set (1 = just itself).</summary>
    public int FamilySize(int index) => (uint)index < (uint)Entries.Length ? Entries[index].Family.Length : 0;

    /// <summary>
    /// The loaded sample of <paramref name="index"/>'s set whose root is nearest <paramref name="note"/>
    /// (or <paramref name="index"/> itself). Audio-thread safe: no allocation.
    /// </summary>
    public int Nearest(int index, float note)
    {
        Entry[] entries = Entries;
        if ((uint)index >= (uint)entries.Length) return index;
        int best = index;
        float bestDistance = float.MaxValue;
        foreach (int i in entries[index].Family)
        {
            if ((uint)i >= (uint)entries.Length || entries[i].Root is not int root || Volatile.Read(ref entries[i].Loaded) is null) continue;
            float d = MathF.Abs(note - root);
            if (d < bestDistance) { bestDistance = d; best = i; }
        }
        return best;
    }

    private Entry[] Entries => Volatile.Read(ref _entries);

    public int Count => Entries.Length;

    /// <summary>Raised (on the caller's thread) after <see cref="Add"/>, with the new count.</summary>
    public event Action<int>? Added;

    /// <summary>The file a source was loaded from, or null for a built-in.</summary>
    public string? PathOf(int index) => (uint)index < (uint)Entries.Length ? Entries[index].Path : null;

    public string Name(int index) => (uint)index < (uint)Entries.Length ? Entries[index].Name : "";

    /// <summary>Index of the source loaded from this file, or -1.</summary>
    public int IndexOfPath(string path) =>
        Array.FindIndex(Entries, e => e.Path is not null && string.Equals(System.IO.Path.GetFullPath(e.Path), System.IO.Path.GetFullPath(path), StringComparison.Ordinal));

    /// <summary>Index of the first source with this name, or -1.</summary>
    public int IndexOf(string name) => Array.FindIndex(Entries, e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Loaded source, or null if not (yet) available. Safe from the audio thread.</summary>
    public SampleSource? Get(int index)
    {
        Entry[] entries = Entries;
        return (uint)index < (uint)entries.Length ? Volatile.Read(ref entries[index].Loaded) : null;
    }

    public string? Error(int index) => (uint)index < (uint)Entries.Length ? Entries[index].Error : null;

    /// <summary>Appends a WAV file (e.g. a fresh render). UI thread. Returns its index.</summary>
    public int Add(string path)
    {
        Entry[] next = [.. Entries, new Entry(Path.GetFileNameWithoutExtension(path), path, null)];
        LinkFamilies(next);
        Volatile.Write(ref _entries, next);
        Added?.Invoke(next.Length);
        return next.Length - 1;
    }

    /// <summary>Starts loading a file-backed source (and the rest of its multisample set) in the background. Safe to call repeatedly.</summary>
    public void Request(int index)
    {
        Entry[] entries = Entries;
        if ((uint)index >= (uint)entries.Length) return;
        foreach (int i in entries[index].Family) RequestOne(entries[i]);
        RequestOne(entries[index]);
    }

    private void RequestOne(Entry e)
    {
        if (e.Path is null || Volatile.Read(ref e.Loaded) is not null) return;
        if (Interlocked.Exchange(ref e.Loading, 1) == 1) return;

        Task.Run(() =>
        {
            try
            {
                DecodedAudio audio = _decoders.Decode(e.Path);
                Volatile.Write(ref e.Loaded, SampleSource.FromDecoded(e.Name, audio, MaxSeconds));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                e.Error = ex.Message;
            }
        });
    }
}
