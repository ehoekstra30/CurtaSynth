using CurtaSynth.Content;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Create;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// The SOURCE knob of the SAMPLER and GRAIN pages: browses the sample library one folder at a
/// time (instrument sets shown once, built-in sources in BUILT-IN/), and sets the real source
/// parameter (the patch's, with undo) when it lands on a sample. Click opens a folder or goes up.
/// </summary>
public sealed class BankSourceKnob
{
    private const string BuiltIn = "\u0001BUILT-IN"; // a key no library folder can have
    private const double BrowseSeconds = 2.0;

    private readonly ContentLibrary _content;
    private readonly ParamControl _source;
    private readonly List<SourcePicker.Entry> _entries = [];
    private string _folder = "";
    private double _lastTouched = double.NegativeInfinity;

    public BankSourceKnob(ContentLibrary content, ParamControl source)
    {
        _content = content;
        _source = source;
        Knob = ParamControl.Choice("SOURCE", null, 1, 0, i => Display(i));
    }

    /// <summary>The UI-only knob the page puts on its encoder.</summary>
    public ParamControl Knob { get; }

    public IReadOnlyList<SourcePicker.Entry> Entries => _entries;

    public string Location => _folder == BuiltIn ? "SAMPLES/BUILT-IN" : _folder.Length == 0 ? "SAMPLES" : $"SAMPLES/{_folder}".ToUpperInvariant();

    /// <summary>Recently turned: the page shows the folder list instead of its usual picture.</summary>
    public bool Browsing => Environment.TickCount64 / 1000.0 - _lastTouched < BrowseSeconds || Selected is not { Kind: SourcePicker.Kind.Item };

    private SourcePicker.Entry? Selected => Knob.Index < _entries.Count ? _entries[Knob.Index] : null;

    private SampleLibrary? Library => _content.Library;

    /// <summary>The library path of a bank source, or null (built-in, or outside the library).</summary>
    private string? RelativeOf(int bankIndex)
    {
        if (_content.Samples.PathOf(bankIndex) is not { } full || Library is not { } lib) return null;
        string rel = Path.GetRelativePath(lib.Directory, full).Replace('\\', '/');
        return rel.StartsWith("..", StringComparison.Ordinal) ? null : rel;
    }

    /// <summary>Opens at the current source's folder, highlighting it.</summary>
    public void Open()
    {
        int index = (int)_source.Value;
        string? rel = RelativeOf(index);
        _folder = rel is null ? BuiltIn : rel.Contains('/') ? rel[..rel.LastIndexOf('/')] : "";
        Refresh();
        int current = IndexOfCurrent();
        if (current < 0 && _folder != BuiltIn && _folder.Length > 0) // sitting in a one-instrument folder shown from its parent
        {
            _folder = _folder.Contains('/') ? _folder[.._folder.LastIndexOf('/')] : "";
            Refresh();
            current = IndexOfCurrent();
        }
        Knob.SetIndex(Math.Max(0, current));
    }

    private int IndexOfCurrent()
    {
        int index = (int)_source.Value;
        string? rel = RelativeOf(index);
        return _entries.FindIndex(e => e.Kind == SourcePicker.Kind.Item &&
            (rel is null ? e.Key == BuiltIn + "/" + index : e.Files?.Contains(rel) ?? e.Key == rel));
    }

    private void Refresh()
    {
        _entries.Clear();
        if (_folder == BuiltIn)
        {
            _entries.Add(new SourcePicker.Entry("..", SourcePicker.Kind.Up, ""));
            for (int i = 0; i < _content.Samples.Count; i++)
                if (_content.Samples.PathOf(i) is null) _entries.Add(new SourcePicker.Entry(_content.Samples.Name(i), SourcePicker.Kind.Item, BuiltIn + "/" + i));
        }
        else
        {
            if (_folder.Length > 0) _entries.Add(new SourcePicker.Entry("..", SourcePicker.Kind.Up, ""));
            if (_folder.Length == 0) _entries.Add(new SourcePicker.Entry("BUILT-IN", SourcePicker.Kind.Folder, BuiltIn));
            if (Library is { } lib) SourcePicker.AddSampleFolder(_entries, lib, _folder);
        }
        Knob.SetChoiceCount(Math.Max(1, _entries.Count));
    }

    private (string, string) Display(int i)
    {
        if (i >= _entries.Count) return ("EMPTY", "");
        SourcePicker.Entry e = _entries[i];
        static string Trim(string s) => s.Length > 6 ? s[..6] : s; // 6 big letters fit a knob cell
        return e.Kind switch
        {
            SourcePicker.Kind.Up => ("..", "CLICK: BACK"),
            SourcePicker.Kind.Folder => (Trim(e.Label), "CLICK: OPEN"),
            _ => (Trim(e.Label), e.Files is { Count: > 1 } f ? $"{f.Count} NOTES" : e.Label.Length > 6 ? e.Label[..Math.Min(12, e.Label.Length)] : ""),
        };
    }

    /// <summary>Call after the knob turned. Returns the bank index to set the source to, or null (a folder).</summary>
    public int? Turned()
    {
        _lastTouched = Environment.TickCount64 / 1000.0;
        if (Selected is not { Kind: SourcePicker.Kind.Item } item) return null;
        if (item.Key.StartsWith(BuiltIn + "/", StringComparison.Ordinal)) return int.Parse(item.Key[(BuiltIn.Length + 1)..]);
        if (Library is not { } lib) return null;
        string full = lib.FullPath(item.Key);
        int index = _content.Samples.IndexOfPath(full);
        return index >= 0 ? index : _content.Samples.Add(full); // new file since start: join the bank
    }

    /// <summary>Click: open the highlighted folder or go up. False if it's a sample (the page's own click applies).</summary>
    public bool Clicked()
    {
        if (Selected is not { Kind: not SourcePicker.Kind.Item } entry) return false;
        _lastTouched = Environment.TickCount64 / 1000.0;
        string from = _folder;
        _folder = entry.Kind == SourcePicker.Kind.Up ? (_folder == BuiltIn || !_folder.Contains('/') ? "" : _folder[.._folder.LastIndexOf('/')]) : entry.Key;
        Refresh();
        int select = entry.Kind == SourcePicker.Kind.Up
            ? _entries.FindIndex(e => e.Kind == SourcePicker.Kind.Folder && e.Key == from)
            : IndexOfCurrent() is >= 0 and var c ? c : _entries.FindIndex(e => e.Kind == SourcePicker.Kind.Item);
        Knob.SetIndex(Math.Max(0, select));
        return true;
    }

    public bool OnFolder => Selected is { Kind: not SourcePicker.Kind.Item };

    /// <summary>The folder list, for the page body while browsing.</summary>
    public void Draw(Framebuffer fb, int top, int height)
    {
        DotFont.Draw(fb, 6, top, Location, 7);
        int rows = (height - 14) / 12;
        int first = Math.Clamp(Knob.Index - rows / 2, 0, Math.Max(0, _entries.Count - rows));
        int current = IndexOfCurrent();
        for (int r = 0; r < rows && first + r < _entries.Count; r++)
        {
            int i = first + r, y = top + 14 + r * 12;
            SourcePicker.Entry e = _entries[i];
            bool sel = i == Knob.Index;
            if (sel) fb.Rect(2, y - 2, fb.Width - 4, 11, 8);
            string label = e.Kind == SourcePicker.Kind.Folder ? e.Label + "/" : e.Files is { Count: > 1 } f ? $"{e.Label}  ({f.Count} NOTES)" : e.Label;
            DotFont.Draw(fb, 8, y, label, (byte)(sel ? Framebuffer.Max : e.Kind == SourcePicker.Kind.Item ? 8 : 6));
            if (i == current) DotFont.DrawRight(fb, fb.Width - 8, y, "< NOW", Framebuffer.Max);
        }
    }
}
