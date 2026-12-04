using System.Text.Json;
using System.Text.Json.Serialization;

namespace CurtaSynth.Content;

/// <summary>What the library remembers about one file (cached so browsing never decodes).</summary>
public sealed class SampleRecord
{
    public List<string> Tags { get; set; } = [];
    public double Seconds { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }
    public long Size { get; set; }
    public long Modified { get; set; }

    /// <summary>Waveform peaks (0..255), <see cref="SampleLibrary.OverviewPoints"/> of them, base64.</summary>
    public string? Overview { get; set; }

    public bool HasDetails => SampleRate > 0;
}

/// <summary>library.json: tags and cached details, keyed by path relative to the Samples folder ('/' separators).</summary>
public sealed class LibraryIndexFile
{
    public int Version { get; set; } = 1;
    public List<string> Tags { get; set; } = [];
    public Dictionary<string, SampleRecord> Samples { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LibraryIndexFile))]
internal sealed partial class LibraryJson : JsonSerializerContext;

/// <summary>
/// The sample library: the user's own folder tree under &lt;content root&gt;/Samples, plus one
/// index file (library.json) holding tags and cached details (length, rate, channels, a
/// waveform overview). The files themselves are never moved or rewritten.
/// - Paths are relative to the Samples folder, with '/' separators.
/// - Decoding happens on worker threads; the last few decoded samples are kept in memory
///   for instant re-preview.
/// </summary>
public sealed class SampleLibrary
{
    public const string IndexFileName = "library.json";
    public const int OverviewPoints = 160;
    private const int CacheSize = 8;

    private readonly object _gate = new();
    private readonly Decoders _decoders;
    private LibraryIndexFile _index = new();
    private List<string> _files = [];
    private readonly LinkedList<(string Path, SampleSource Source)> _cache = new();

    public SampleLibrary(string samplesDirectory, Decoders decoders)
    {
        Directory = samplesDirectory;
        _decoders = decoders;
        LoadIndex();
        Rescan();
    }

    public string Directory { get; }

    public string FullPath(string relative) => System.IO.Path.Combine(Directory, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>Re-reads the folder tree (new files, deleted files). Cheap: no decoding.</summary>
    public void Rescan()
    {
        var files = System.IO.Directory.Exists(Directory)
            ? System.IO.Directory.EnumerateFiles(Directory, "*.*", SearchOption.AllDirectories)
                .Where(_decoders.CanDecode)
                .Select(f => System.IO.Path.GetRelativePath(Directory, f).Replace(System.IO.Path.DirectorySeparatorChar, '/'))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList()
            : [];
        lock (_gate) _files = files;
    }

    public IReadOnlyList<string> AllFiles { get { lock (_gate) return _files.ToList(); } }

    /// <summary>Immediate subfolders of a folder ("" = the Samples folder itself).</summary>
    public IReadOnlyList<string> FoldersIn(string folder)
    {
        string prefix = folder.Length == 0 ? "" : folder + "/";
        lock (_gate)
            return _files.Where(f => f.StartsWith(prefix, StringComparison.Ordinal))
                .Select(f => f[prefix.Length..])
                .Where(rest => rest.Contains('/'))
                .Select(rest => prefix + rest[..rest.IndexOf('/')])
                .Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Files directly in a folder.</summary>
    public IReadOnlyList<string> FilesIn(string folder)
    {
        string prefix = folder.Length == 0 ? "" : folder + "/";
        lock (_gate)
            return _files.Where(f => f.StartsWith(prefix, StringComparison.Ordinal) && !f[prefix.Length..].Contains('/')).ToList();
    }

    public IReadOnlyList<string> FilesTagged(string tag)
    {
        lock (_gate)
            return _files.Where(f => _index.Samples.TryGetValue(f, out var r) && r.Tags.Contains(tag)).ToList();
    }

    public IReadOnlyList<string> Find(string text)
    {
        string t = text.Trim();
        if (t.Length == 0) return AllFiles;
        lock (_gate)
            return _files.Where(f => System.IO.Path.GetFileNameWithoutExtension(f).Contains(t, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Where deleted files go: the freedesktop Trash ($XDG_DATA_HOME/Trash, usually
    /// ~/.local/share/Trash), so a deletion can be undone from the file manager.
    /// </summary>
    public string TrashDirectory { get; set; } = OperatingSystem.IsWindows()
        ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CurtaSynth", "Trash") // no freedesktop Trash on Windows
        : System.IO.Path.Combine(
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg
            ? xdg
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"),
        "Trash");

    /// <summary>Moves a file to the Trash and forgets its tags and details. False if it couldn't be moved.</summary>
    public bool Trash(string file)
    {
        try
        {
            string source = FullPath(file);
            string files = System.IO.Path.Combine(TrashDirectory, "files"), info = System.IO.Path.Combine(TrashDirectory, "info");
            System.IO.Directory.CreateDirectory(files);
            System.IO.Directory.CreateDirectory(info);

            string name = System.IO.Path.GetFileName(source), stem = System.IO.Path.GetFileNameWithoutExtension(source), ext = System.IO.Path.GetExtension(source);
            for (int n = 2; File.Exists(System.IO.Path.Combine(files, name)) || File.Exists(System.IO.Path.Combine(info, name + ".trashinfo")); n++)
                name = $"{stem}.{n}{ext}";

            string escaped = string.Join('/', System.IO.Path.GetFullPath(source).Split('/').Select(Uri.EscapeDataString));
            File.WriteAllText(System.IO.Path.Combine(info, name + ".trashinfo"),
                $"[Trash Info]\nPath={escaped}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n");
            File.Move(source, System.IO.Path.Combine(files, name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        lock (_gate)
        {
            _index.Samples.Remove(file);
            _cache.Remove(_cache.FirstOrDefault(c => c.Path == file));
        }
        Save();
        Rescan();
        return true;
    }

    // ---- tags --------------------------------------------------------------------------------

    public IReadOnlyList<string> AllTags { get { lock (_gate) return _index.Tags.Order(StringComparer.Ordinal).ToList(); } }

    public IReadOnlyList<string> TagsOf(string file)
    {
        lock (_gate) return _index.Samples.TryGetValue(file, out var r) ? r.Tags.Order(StringComparer.Ordinal).ToList() : [];
    }

    /// <summary>Adds a tag to the known list (upper case, trimmed). Returns the stored form.</summary>
    public string AddTag(string tag)
    {
        string clean = tag.Trim().ToUpperInvariant();
        if (clean.Length == 0) return clean;
        lock (_gate)
            if (!_index.Tags.Contains(clean)) _index.Tags.Add(clean);
        Save();
        return clean;
    }

    /// <summary>Puts the tag on the file if it isn't there, takes it off if it is. Returns whether it's on now.</summary>
    public bool ToggleTag(string file, string tag)
    {
        bool on;
        lock (_gate)
        {
            if (!_index.Tags.Contains(tag)) _index.Tags.Add(tag);
            SampleRecord r = RecordFor(file);
            on = !r.Tags.Remove(tag);
            if (on) r.Tags.Add(tag);
        }
        Save();
        return on;
    }

    // ---- details and decoding ----------------------------------------------------------------

    /// <summary>Cached details, or null if the file has never been loaded.</summary>
    public SampleRecord? Details(string file)
    {
        lock (_gate) return _index.Samples.TryGetValue(file, out var r) && r.HasDetails && IsCurrent(file, r) ? r : null;
    }

    public float[]? Overview(string file)
    {
        string? b64 = Details(file)?.Overview;
        return b64 is null ? null : Convert.FromBase64String(b64).Select(b => b / 255f).ToArray();
    }

    /// <summary>Decodes (or reuses) a file, caching its details. Null if it can't be decoded.</summary>
    public Task<SampleSource?> LoadAsync(string file) => Task.Run(() => Load(file));

    public SampleSource? Load(string file)
    {
        lock (_gate)
        {
            var hit = _cache.FirstOrDefault(c => c.Path == file);
            if (hit.Source is not null)
            {
                _cache.Remove(hit);
                _cache.AddFirst(hit);
                return hit.Source;
            }
        }

        SampleSource source;
        try
        {
            string path = FullPath(file);
            source = SampleSource.FromDecoded(System.IO.Path.GetFileNameWithoutExtension(file), _decoders.Decode(path), SampleBank.MaxSeconds);
            var info = new FileInfo(path);
            lock (_gate)
            {
                SampleRecord r = RecordFor(file);
                r.Seconds = source.Seconds;
                r.SampleRate = source.SampleRate;
                r.Channels = source.IsStereo ? 2 : 1;
                r.Size = info.Length;
                r.Modified = info.LastWriteTimeUtc.Ticks;
                r.Overview = Convert.ToBase64String(OverviewOf(source));
                _cache.AddFirst((file, source));
                while (_cache.Count > CacheSize) _cache.RemoveLast();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
        Save();
        return source;
    }

    private static byte[] OverviewOf(SampleSource s)
    {
        var peaks = new byte[OverviewPoints];
        for (int p = 0; p < OverviewPoints; p++)
        {
            float o = s.Overview[p * SampleSource.OverviewBuckets / OverviewPoints];
            peaks[p] = (byte)Math.Clamp((int)(o * 255), 0, 255);
        }
        return peaks;
    }

    private bool IsCurrent(string file, SampleRecord r)
    {
        try
        {
            var info = new FileInfo(FullPath(file));
            return info.Exists && info.Length == r.Size && info.LastWriteTimeUtc.Ticks == r.Modified;
        }
        catch (IOException) { return false; }
    }

    private SampleRecord RecordFor(string file)
    {
        if (!_index.Samples.TryGetValue(file, out var r)) _index.Samples[file] = r = new SampleRecord();
        return r;
    }

    // ---- index file --------------------------------------------------------------------------

    private string IndexPath => System.IO.Path.Combine(Directory, IndexFileName);

    private void LoadIndex()
    {
        try
        {
            if (File.Exists(IndexPath))
                _index = JsonSerializer.Deserialize(File.ReadAllText(IndexPath), LibraryJson.Default.LibraryIndexFile) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _index = new(); // unreadable: start fresh (the files themselves are untouched)
        }
    }

    private void Save()
    {
        try
        {
            string json;
            lock (_gate) json = JsonSerializer.Serialize(_index, LibraryJson.Default.LibraryIndexFile);
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(IndexPath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not fatal: tags still work this session.
        }
    }
}
