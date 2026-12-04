using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Shared state of the library pages: where you are (a folder, a tag, or a search), what's
/// highlighted, and the preview. Selecting a file with auto-preview on decodes it in the
/// background and plays it on the engine's preview player as soon as it's ready.
/// </summary>
public sealed class LibraryBrowser
{
    /// <summary>Folder: browse the tree. Filter: a flat list matching FIND text and/or a tag.</summary>
    public enum Mode { Folder, Filter }

    /// <summary>One row: a folder to open, ".." to go up, or a file.</summary>
    public sealed record Entry(string Name, string? File = null, string? Folder = null, bool Up = false);

    private readonly IEngineLink _engine;
    private readonly OscControls _osc;
    private readonly PatchSession _session;
    private readonly SystemSettings _settings;
    private readonly string? _root;
    private readonly List<Entry> _entries = [];
    private Task<SampleSource?>? _loading;
    private string? _wanted;

    public LibraryBrowser(SampleLibrary library, IEngineLink engine, OscControls osc, PatchSession session, SystemSettings settings, string? root)
    {
        Library = library;
        _engine = engine;
        _osc = osc;
        _session = session;
        _settings = settings;
        _root = root;
        Refresh();
    }

    public SampleLibrary Library { get; }
    public Mode Current { get; private set; }
    public string Folder { get; private set; } = "";
    public string? Tag { get; private set; }
    public string FindText { get; private set; } = "";
    public IReadOnlyList<Entry> Entries => _entries;
    public int Selected { get; private set; }
    public string? SelectedFile => Selected < _entries.Count ? _entries[Selected].File : null;
    public string? PlayingFile { get; private set; }
    public SampleSource? LastLoaded { get; private set; }
    public string? Notice { get; private set; }

    public bool AutoPreview
    {
        get => _settings.AutoPreview;
        set
        {
            _settings.AutoPreview = value;
            _settings.Save(_root);
        }
    }

    public string Location => Current == Mode.Filter
        ? string.Join("  ", new[] { FindText.Length > 0 ? $"FIND {FindText}" : null, Tag is null ? null : $"TAG {Tag}" }.OfType<string>())
        : Folder.Length == 0 ? "SAMPLES" : $"SAMPLES/{Folder}".ToUpperInvariant();

    public void Refresh()
    {
        string? keep = SelectedFile;
        _entries.Clear();
        switch (Current)
        {
            case Mode.Filter:
                IEnumerable<string> files = Library.Find(FindText);
                if (Tag is not null) files = files.Intersect(Library.FilesTagged(Tag));
                _entries.AddRange(files.Select(f => new Entry(Path.GetFileNameWithoutExtension(f), File: f)));
                break;
            default:
                if (Folder.Length > 0) _entries.Add(new Entry("..", Up: true));
                _entries.AddRange(Library.FoldersIn(Folder).Select(d => new Entry(Path.GetFileName(d) + "/", Folder: d)));
                _entries.AddRange(Library.FilesIn(Folder).Select(f => new Entry(Path.GetFileNameWithoutExtension(f), File: f)));
                break;
        }
        int index = keep is null ? -1 : _entries.FindIndex(e => e.File == keep);
        Selected = index >= 0 ? index : Math.Clamp(Selected, 0, Math.Max(0, _entries.Count - 1));
    }

    /// <summary>Back to plain folder browsing (no search, no tag filter), keeping the current folder.</summary>
    public void ClearFilters()
    {
        FindText = "";
        Tag = null;
        Current = Mode.Folder;
        Refresh();
    }

    /// <summary>Filters by tag (null = any), combined with the FIND text.</summary>
    public void SetTag(string? tag)
    {
        Tag = tag;
        ApplyFilters();
    }

    /// <summary>Filters by name, combined with the tag.</summary>
    public void ShowFind(string text)
    {
        FindText = text;
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        Current = FindText.Length > 0 || Tag is not null ? Mode.Filter : Mode.Folder;
        Selected = 0;
        Refresh();
    }

    /// <summary>Moves the highlighted file to the Trash. Returns its name, or null if nothing was deleted.</summary>
    public string? DeleteSelected()
    {
        if (SelectedFile is not { } file) return null;
        if (PlayingFile == file) Stop();
        if (!Library.Trash(file))
        {
            Notice = "COULDN'T DELETE";
            return null;
        }
        Refresh();
        string name = Path.GetFileNameWithoutExtension(file).ToUpperInvariant();
        Notice = $"TRASHED {name}";
        return name;
    }

    public void Select(int index)
    {
        Selected = Math.Clamp(index, 0, Math.Max(0, _entries.Count - 1));
        Notice = null;
        if (SelectedFile is { } file && AutoPreview) Play(file);
    }

    /// <summary>Click on the list: open a folder, go up, or play / stop a file.</summary>
    public void Activate()
    {
        if (Selected >= _entries.Count) return;
        Entry e = _entries[Selected];
        if (e.Up)
        {
            string from = Folder;
            Folder = Folder.Contains('/') ? Folder[..Folder.LastIndexOf('/')] : "";
            Selected = 0;
            Refresh();
            Selected = Math.Max(0, _entries.FindIndex(x => x.Folder == from));
        }
        else if (e.Folder is { } folder)
        {
            Folder = folder;
            Selected = 0;
            Refresh();
        }
        else if (e.File is { } file)
        {
            if (PlayingFile == file && IsPlaying) Stop();
            else Play(file);
        }
    }

    public bool IsPlaying => PlayingFile is not null && _engine.PreviewPlayback.Position is not null;

    public void Play(string file)
    {
        _wanted = file;
        _loading = Library.LoadAsync(file);
    }

    public void Stop()
    {
        _wanted = null;
        PlayingFile = null;
        _engine.Preview(null);
    }

    /// <summary>Each UI frame: start the preview once its file has finished decoding.</summary>
    public void Update()
    {
        if (_loading is not { IsCompleted: true } done) return;
        _loading = null;
        SampleSource? source = done.Result;
        LastLoaded = source ?? LastLoaded;
        if (_wanted is null) return;
        if (source is null)
        {
            Notice = "CAN'T DECODE THIS FILE";
            return;
        }
        _engine.Preview(new PreviewClip(source.Left ?? source.Data, source.Right, source.SampleRate));
        PlayingFile = _wanted;
        _wanted = null;
    }

    /// <summary>Loads the highlighted file into the synth as the granular or sampler source (an undoable edit).</summary>
    public void Use(bool sampler)
    {
        if (SelectedFile is not { } file) return;
        string full = Library.FullPath(file);
        SampleBank bank = _osc.Content.Samples;
        int index = bank.IndexOfPath(full);
        if (index < 0) index = bank.Add(full);
        bank.Request(index);

        ParamControl source = sampler ? _osc.SmpSource : _osc.GrSource;
        var model = sampler ? OscModel.Sampler : OscModel.Granular;
        foreach (var (control, value) in new[] { (source, index), (_osc.Model, (int)model) })
        {
            _session.BeforeChange(control);
            control.SetIndex(value);
            if (control.Command is { } cmd) _engine.Send(cmd);
        }
        Notice = $"IN SYNTH: {(sampler ? "SAMPLER" : "GRANULAR")}";
    }
}

/// <summary>
/// Library home: BROWSE scrolls folders and files (click: open / play), DELETE moves the
/// highlighted file to the Trash (two clicks), PREVIEW toggles auto-play (click: play / stop),
/// USE picks GRAIN or SAMPLER (click: load into the synth). Shows the list and the highlighted
/// file's waveform. Filtering by name and tag lives on FIND.
/// </summary>
public sealed class BrowsePage : ParamPage
{
    private const int Rows = 7;

    private readonly LibraryBrowser _browser;
    private readonly ParamControl _list, _preview, _use;
    private bool _deleteArmed;

    private BrowsePage(IEngineLink engine, LibraryBrowser browser, ParamControl list, ParamControl delete, ParamControl preview, ParamControl use)
        : base(engine, list, delete, preview, use)
    {
        _browser = browser;
        _list = list;
        _preview = preview;
        _use = use;
    }

    public static BrowsePage Create(IEngineLink engine, LibraryBrowser b)
    {
        var list = ParamControl.Choice("BROWSE", null, 1, 0, i => i < b.Entries.Count
            ? ($"{i + 1:00}", Trim(b.Entries[i].Name)) : ("--", "EMPTY"));
        BrowsePage? page = null;
        var delete = ParamControl.Button("DELETE", () => page is { _deleteArmed: true } ? ("SURE?", "CLICK AGAIN")
            : b.SelectedFile is null ? ("DEL", "PICK A FILE") : ("DEL", "TO TRASH"));
        var preview = ParamControl.Choice("PREVIEW", null, 2, b.AutoPreview ? 1 : 0,
            i => (i == 1 ? "AUTO" : "MAN", b.IsPlaying ? "PLAYING" : "CLICK: PLAY"));
        var use = ParamControl.Choice("USE", null, 2, 1, i => (i == 0 ? "GRAIN" : "SMPL", "CLICK: LOAD"));
        page = new BrowsePage(engine, b, list, delete, preview, use);
        return page;
    }

    private static string Trim(string s) => s.Length > 12 ? s[..12] : s;

    public override string Title => PageKeys.Browse;

    public override void Enter(IPanelFeedback panel)
    {
        _browser.Library.Rescan(); // pick up files added since last time
        _browser.Refresh();
        _deleteArmed = false;
        Sync();
        base.Enter(panel);
    }

    private void Sync()
    {
        _list.SetChoiceCount(Math.Max(1, _browser.Entries.Count));
        _list.SetIndex(_browser.Selected);
        RefreshEncoder(0);
        RefreshEncoder(1);
    }

    protected override bool HasClickAction(int encoder) => encoder != 1 || _browser.SelectedFile is not null;

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _list)
        {
            _deleteArmed = false; // moving on cancels a pending delete
            _browser.Select(_list.Index);
        }
        else if (control == _preview) _browser.AutoPreview = _preview.Index == 1;
    }

    protected override void OnEncoderClick(int encoder)
    {
        switch (encoder)
        {
            case 0:
                _deleteArmed = false;
                _browser.Activate();
                Sync();
                break;
            case 1 when _browser.SelectedFile is not null:
                if (!_deleteArmed)
                {
                    _deleteArmed = true; // destructive: needs a second click
                    break;
                }
                _deleteArmed = false;
                _browser.DeleteSelected();
                Sync();
                break;
            case 2:
                if (_browser.IsPlaying) _browser.Stop();
                else if (_browser.SelectedFile is { } file) _browser.Play(file);
                break;
            case 3:
                _browser.Use(sampler: _use.Index == 1);
                break;
        }
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DotFont.Draw(fb, 4, BodyTop + 2, _browser.Location, 9);
        if (_deleteArmed) DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 2, "CLICK DELETE AGAIN: TO TRASH", Framebuffer.Max);
        else if (_browser.Notice is { } notice) DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 2, notice, Framebuffer.Max);
        else DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 2, $"{_browser.Library.AllFiles.Count} FILES", 5);

        var entries = _browser.Entries;
        int top = BodyTop + 14, rowH = 12;
        if (entries.Count == 0)
            DotFont.Draw(fb, 8, top + 4, _browser.Current == LibraryBrowser.Mode.Folder
                ? "EMPTY - PUT WAV FLAC MP3 IN ~/CURTASYNTH/SAMPLES" : "NOTHING MATCHES", 6);
        int first = Math.Clamp(_browser.Selected - Rows / 2, 0, Math.Max(0, entries.Count - Rows));
        for (int r = 0; r < Rows && first + r < entries.Count; r++)
        {
            int i = first + r, y = top + r * rowH;
            var e = entries[i];
            bool selected = i == _browser.Selected;
            if (selected) fb.Rect(2, y - 2, fb.Width - 4, rowH, 9);
            byte ink = (byte)(selected ? Framebuffer.Max : e.File is null ? 10 : 7);
            DotFont.Draw(fb, 8, y, e.File is not null && e.File == _browser.PlayingFile && _browser.IsPlaying ? ">" : " ", Framebuffer.Max);
            DotFont.Draw(fb, 18, y, e.Name.Length > 34 ? e.Name[..34] : e.Name, ink);
            if (e.File is { } f && _browser.Current != LibraryBrowser.Mode.Folder && f.Contains('/'))
                DotFont.DrawRight(fb, fb.Width - 6, y, Path.GetDirectoryName(f)!.ToUpperInvariant(), 4);
        }

        DrawWaveform(fb, BodyTop + 104, 54);
    }

    /// <summary>The highlighted file: waveform (from the cached overview), playhead, details and tags.</summary>
    private void DrawWaveform(Framebuffer fb, int top, int height)
    {
        fb.HLine(0, top - 3, fb.Width, 4);
        if (_browser.SelectedFile is not { } file) return;
        float[]? overview = _browser.Library.Overview(file);
        int left = 6, width = fb.Width - 12, mid = top + height / 2 - 4, half = height / 2 - 8;
        if (overview is null)
        {
            DotFont.DrawCentered(fb, fb.Width / 2, mid - 3, _browser.AutoPreview ? "LOADING..." : "CLICK PREVIEW TO LOAD", 5);
        }
        else
        {
            float scale = 1f / MathF.Max(0.05f, overview.Max()); // shape, not loudness: fill the height
            for (int x = 0; x < width; x++)
            {
                int h = Math.Max(1, (int)(overview[x * overview.Length / width] * scale * half));
                for (int y = mid - h; y <= mid + h; y += 2) fb.Plot(left + x, y, 7);
            }
            if (file == _browser.PlayingFile && Engine.PreviewPlayback.Position is float p)
                fb.VLine(left + (int)(p * width), mid - half - 2, 2 * half + 4, Framebuffer.Max);
        }

        SampleRecord? d = _browser.Library.Details(file);
        var tags = _browser.Library.TagsOf(file);
        string info = d is null ? "" : $"{d.Seconds:0.0} S  {d.SampleRate / 1000.0:0.#}K  {(d.Channels == 2 ? "ST" : "MONO")}";
        DotFont.Draw(fb, 6, top + height - 9, info, 8);
        DotFont.DrawRight(fb, fb.Width - 6, top + height - 9, tags.Count == 0 ? "NO TAGS" : string.Join(" ", tags), (byte)(tags.Count == 0 ? 4 : 11));
    }
}

/// <summary>
/// Tagging: SAMPLE moves through the same list as BROWSE (so many files can be tagged in a row);
/// TAG picks a tag, click to put it on or take it off. "+NEW" names a new tag.
/// </summary>
public sealed class TagsPage : ParamPage
{
    private readonly LibraryBrowser _browser;
    private readonly ParamControl _sample, _tag;
    private readonly TextEntryPage _newTag;

    private TagsPage(IEngineLink engine, LibraryBrowser browser, TextEntryPage newTag, ParamControl sample, ParamControl tag)
        : base(engine, sample, tag, null, null)
    {
        _browser = browser;
        _newTag = newTag;
        _sample = sample;
        _tag = tag;
    }

    public static TagsPage Create(IEngineLink engine, LibraryBrowser b, TextEntryPage newTag)
    {
        var sample = ParamControl.Choice("SAMPLE", null, 1, 0, i => i < b.Entries.Count ? ($"{i + 1:00}", Trim(b.Entries[i].Name)) : ("--", ""));
        var tag = ParamControl.Choice("TAG", null, 1, 0, i =>
        {
            var tags = b.Library.AllTags;
            if (i >= tags.Count) return ("+NEW", "CLICK: NAME");
            bool on = b.SelectedFile is { } f && b.Library.TagsOf(f).Contains(tags[i]);
            return (tags[i].Length > 6 ? tags[i][..6] : tags[i], on ? "ON - CLICK OFF" : "CLICK: ADD");
        });
        return new TagsPage(engine, b, newTag, sample, tag);
    }

    private static string Trim(string s) => s.Length > 12 ? s[..12] : s;

    public override string Title => PageKeys.Tags;

    public override void Enter(IPanelFeedback panel)
    {
        _sample.SetChoiceCount(Math.Max(1, _browser.Entries.Count));
        _sample.SetIndex(_browser.Selected);
        _tag.SetChoiceCount(_browser.Library.AllTags.Count + 1);
        base.Enter(panel);
    }

    protected override bool HasClickAction(int encoder) => encoder == 1;

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _sample) _browser.Select(_sample.Index);
        RefreshEncoder(1);
    }

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder != 1) return;
        var tags = _browser.Library.AllTags;
        if (_tag.Index >= tags.Count)
        {
            _newTag.Begin("");
            Navigator?.GoTo(PageKeys.NewTag);
        }
        else if (_browser.SelectedFile is { } file)
        {
            _browser.Library.ToggleTag(file, tags[_tag.Index]);
            RefreshEncoder(1);
        }
    }

    /// <summary>Called when NEW TAG finishes: create the tag and put it on the highlighted file.</summary>
    public void AddNewTag(string name)
    {
        if (name.Length == 0) return;
        string tag = _browser.Library.AddTag(name);
        if (_browser.SelectedFile is { } file && !_browser.Library.TagsOf(file).Contains(tag)) _browser.Library.ToggleTag(file, tag);
        _tag.SetChoiceCount(_browser.Library.AllTags.Count + 1);
        _tag.SetIndex(_browser.Library.AllTags.ToList().IndexOf(tag));
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        string? file = _browser.SelectedFile;
        DotFont.Draw(fb, 6, BodyTop + 4, file is null ? "PICK A FILE" : Path.GetFileNameWithoutExtension(file).ToUpperInvariant(), Framebuffer.Max, 2);
        if (file is null) return;

        var tags = _browser.Library.AllTags;
        var on = _browser.Library.TagsOf(file);
        int x = 6, y = BodyTop + 30;
        if (tags.Count == 0) DotFont.Draw(fb, 6, y, "NO TAGS YET - TURN TAG TO +NEW AND CLICK", 6);
        for (int i = 0; i < tags.Count; i++)
        {
            int w = DotFont.Measure(tags[i]) + 10;
            if (x + w > fb.Width - 4) { x = 6; y += 16; }
            if (y > BodyTop + BodyHeight - 14) break;
            bool isOn = on.Contains(tags[i]), selected = i == _tag.Index;
            if (isOn) fb.FillRect(x, y - 2, w - 4, 11, 9);
            else fb.Rect(x, y - 2, w - 4, 11, 4);
            if (selected) fb.Rect(x - 2, y - 4, w, 15, Framebuffer.Max);
            DotFont.Draw(fb, x + 3, y, tags[i], (byte)(isOn ? 0 : 9));
            x += w + 2;
        }
    }
}
