namespace CurtaSynth.Content;

/// <summary>
/// Everything the synth plays from that isn't a parameter: wavetables and granular sources.
/// User content lives under the content root (default <c>~/CurtaSynth</c>, override with the
/// <c>CURTASYNTH_HOME</c> environment variable):
///   Wavetables/*.wav   Serum-style wavetables (or single cycles)
///   Samples/**/*.wav   granular sources
/// </summary>
public sealed class ContentLibrary
{
    private ContentLibrary(WavetableBank wavetables, SampleBank samples, string? root, IReadOnlyList<string> warnings, Decoders? decoders = null)
    {
        Decoders = decoders ?? Decoders.Default;
        Wavetables = wavetables;
        Samples = samples;
        Root = root;
        Warnings = warnings;
    }

    /// <summary>Audio decoders available for samples (WAV always; FLAC/MP3 when the host provides them).</summary>
    public Decoders Decoders { get; }

    public WavetableBank Wavetables { get; }

    private SampleLibrary? _library;

    /// <summary>The browsable sample library (Samples folder + library.json); null without a content folder.</summary>
    public SampleLibrary? Library => Root is null ? null : _library ??= new SampleLibrary(Path.Combine(Root, "Samples"), Decoders);
    public SampleBank Samples { get; }
    public string? Root { get; }

    /// <summary>Files that were found but couldn't be used.</summary>
    public IReadOnlyList<string> Warnings { get; }

    public static string DefaultRoot =>
        Environment.GetEnvironmentVariable("CURTASYNTH_HOME") is { Length: > 0 } env
            ? env
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CurtaSynth");

    private static readonly Lazy<ContentLibrary> SharedBuiltIns = new(BuiltInOnly);

    /// <summary>One shared built-in-only library (generating the built-ins takes a moment).</summary>
    public static ContentLibrary BuiltIn => SharedBuiltIns.Value;

    /// <summary>A library with exactly the given content (tests, tools).</summary>
    internal static ContentLibrary Create(IEnumerable<Wavetable> tables, IEnumerable<SampleSource> samples) =>
        new(new WavetableBank(tables.ToList()), new SampleBank(samples, []), null, []);

    public static ContentLibrary BuiltInOnly() =>
        new(new WavetableBank(BuiltInContent.Wavetables().ToList()), new SampleBank(BuiltInContent.Samples(), []), null, []);

    /// <summary>Built-ins plus whatever is under <paramref name="root"/>. Missing folders are fine.</summary>
    /// <param name="decoders">Sample decoders; WAV-only if not given.</param>
    public static ContentLibrary Load(string? root = null, Decoders? decoders = null)
    {
        decoders ??= Decoders.Default;
        root ??= DefaultRoot;
        var warnings = new List<string>();

        var tables = BuiltInContent.Wavetables().ToList();
        foreach (string file in WavFiles(Path.Combine(root, "Wavetables"), recursive: false))
        {
            try
            {
                tables.Add(Wavetable.FromWav(Path.GetFileNameWithoutExtension(file), WavFile.Read(file)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                warnings.Add($"{file}: {ex.Message}");
            }
        }

        var samples = new SampleBank(BuiltInContent.Samples(), AudioFiles(Path.Combine(root, "Samples"), decoders), decoders);
        return new ContentLibrary(new WavetableBank(tables), samples, root, warnings, decoders);
    }

    private static IEnumerable<string> AudioFiles(string dir, Decoders decoders)
    {
        if (!Directory.Exists(dir)) return [];
        var extensions = decoders.Extensions;
        return Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f)))
            .Order(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> WavFiles(string dir, bool recursive) =>
        Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Where(f => f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
            : [];
}
