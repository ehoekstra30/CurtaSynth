using CurtaSynth.Content;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui.Create;

/// <summary>
/// Picking a layer's source one folder at a time, so nobody scrolls through hundreds of items:
/// samples by library folder (instrument sets shown once, e.g. PIANO rather than PIANO C2…C6),
/// patches by bank. ".." goes up a level.
/// </summary>
public sealed class SourcePicker(ProjectSession project)
{
    public enum Kind { Up, Folder, Item }

    /// <param name="Key">Folder path or bank (Up/Folder); the sample file or "BANK/NAME" (Item).</param>
    /// <param name="Files">For sample sets: every file in the set (to recognise the current source).</param>
    public sealed record Entry(string Label, Kind Kind, string Key, IReadOnlyList<string>? Files = null, PatchEntry? Patch = null);

    private readonly List<Entry> _entries = [];

    public bool ForPatches { get; private set; }

    /// <summary>Sample folder ("" = Samples), or the bank being browsed ("" = the list of banks).</summary>
    public string Folder { get; private set; } = "";

    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>The folder for display: "SAMPLES/FACTORY/INSTRUMENTS" or "PATCHES/PADS".</summary>
    public string Location => ForPatches
        ? Folder.Length == 0 ? "PATCH BANKS" : $"PATCHES/{Folder}"
        : Folder.Length == 0 ? "SAMPLES" : $"SAMPLES/{Folder}".ToUpperInvariant();

    /// <summary>Opens at the folder (or bank) holding the layer's current source. Returns the index of that source.</summary>
    public int Open(LayerFile layer)
    {
        ForPatches = layer.Type == Core.LayerType.Synth;
        if (ForPatches) Folder = layer.PatchName is { } p && p.Contains('/') ? p[..p.LastIndexOf('/')] : "";
        else Folder = layer.Sample is { } s && s.Contains('/') ? s[..s.LastIndexOf('/')] : "";
        Refresh();
        // The sample may sit in a one-instrument folder shown from its parent: open the parent instead.
        if (!ForPatches && IndexOfCurrent(layer) < 0 && Folder.Length > 0)
        {
            Folder = Folder.Contains('/') ? Folder[..Folder.LastIndexOf('/')] : "";
            Refresh();
        }
        return IndexOfCurrent(layer);
    }

    /// <summary>Into a folder or up a level. Returns the index to select (where we came from, when going up).</summary>
    public int Enter(Entry entry, LayerFile layer)
    {
        string from = Folder;
        Folder = entry.Kind == Kind.Up ? (Folder.Contains('/') ? Folder[..Folder.LastIndexOf('/')] : "") : entry.Key;
        Refresh();
        if (entry.Kind == Kind.Up) return Math.Max(0, _entries.FindIndex(e => e.Kind == Kind.Folder && e.Key == from));
        int current = IndexOfCurrent(layer);
        return current >= 0 ? current : _entries.FindIndex(e => e.Kind == Kind.Item) is >= 0 and var first ? first : 0;
    }

    public int IndexOfCurrent(LayerFile layer) => _entries.FindIndex(e => e.Kind == Kind.Item &&
        (ForPatches ? e.Key == layer.PatchName : layer.Sample is { } s && (e.Files?.Contains(s) ?? e.Key == s)));

    public void Refresh()
    {
        _entries.Clear();
        if (ForPatches) RefreshPatches();
        else RefreshSamples();
    }

    private void RefreshSamples()
    {
        if (project.Library is not { } library) return;
        if (Folder.Length > 0) _entries.Add(new Entry("..", Kind.Up, ""));
        AddSampleFolder(_entries, library, Folder);
    }

    /// <summary>
    /// One library folder's entries: subfolders, then sample sets (an instrument's notes shown
    /// once). A subfolder that is a single instrument shows as that instrument. Shared with the
    /// SAMPLER and GRAIN source knobs.
    /// </summary>
    public static void AddSampleFolder(List<Entry> entries, SampleLibrary library, string folder)
    {
        foreach (string sub in library.FoldersIn(folder))
        {
            // A folder that is just one instrument (PIANO/ holding PIANO C2…C6) shows as that instrument: one click less.
            if (library.FoldersIn(sub).Count == 0 && SampleSets.Group(library.FilesIn(sub)) is [{ } only])
                entries.Add(new Entry(only.Name, Kind.Item, only.Representative, only.Files));
            else
                entries.Add(new Entry(Path.GetFileName(sub).ToUpperInvariant(), Kind.Folder, sub));
        }
        foreach (SampleSet set in SampleSets.Group(library.FilesIn(folder)))
            entries.Add(new Entry(set.Name, Kind.Item, set.Representative, set.Files));
    }

    private void RefreshPatches()
    {
        PatchBank? bank = project.Patches.Banks.FirstOrDefault(b => b.Name == Folder);
        if (bank is null)
        {
            Folder = "";
            foreach (PatchBank b in project.Patches.Banks) _entries.Add(new Entry(b.Name, Kind.Folder, b.Name));
            return;
        }
        _entries.Add(new Entry("..", Kind.Up, ""));
        foreach (PatchEntry p in bank.Patches) _entries.Add(new Entry(p.Name, Kind.Item, $"{p.Bank}/{p.Name}", Patch: p));
    }
}
