using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Home page: browse and load patches, save or delete, compare against the saved version, undo;
/// and on the second bank, render the patch to a sample (<see cref="PatchRender"/>).
///   BANK: turn to pick a bank (FACTORY, USER, your folders).
///   PATCH: turn to browse the bank; the highlighted patch loads as you go. With unsaved edits
///   (or while comparing) turning only browses, and a click loads, so edits are never lost by a turn.
///   FILE: turn to choose SAVE or DELETE, click to do it (SAVE opens NAME; DELETE asks for a second click).
///   A/B UNDO: click to flip between your edits and the saved version; turn left to undo, right to redo.
/// </summary>
public sealed class PatchPage : ParamPage
{
    private const int Rows = 9;
    private const int FileSave = 0, FileDelete = 1;

    private readonly PatchSession _session;
    private readonly ParamControl _bank, _patch, _file;
    private readonly NamePage _namePage;
    private readonly PatchRender _render;
    private const int RenderKnob = 7;
    private bool _deleteArmed;
    private string? _notice;
    private PatchEntry? _pendingLoad; // the patch turned to, loaded on the next Update (once per frame however fast the turn)

    private PatchPage(IEngineLink engine, PatchSession session, NamePage namePage,
        ParamControl bank, ParamControl patch, ParamControl file, ParamControl compare, PatchRender render)
        : base(engine, bank, patch, file, compare, render.Note, render.Hold, render.Tail, render.Go)
    {
        _render = render;
        _session = session;
        _bank = bank;
        _patch = patch;
        _file = file;
        _namePage = namePage;
    }

    public static PatchPage Create(IEngineLink engine, PatchSession session, NamePage namePage, ContentLibrary content, IOfflineRenderer? renderer)
    {
        PatchLibrary lib = session.Library;
        PatchPage? page = null;
        var bank = ParamControl.Choice("BANK", null, Math.Max(1, lib.Banks.Count), 0,
            i => ($"{i + 1:00}", Trim(i < lib.Banks.Count ? lib.Banks[i].Name : "")));
        var patch = ParamControl.Choice("PATCH", null, 1, 0,
            i => page?.BrowsedBank is { } b && i < b.Patches.Count ? ($"{i + 1:00}", Trim(b.Patches[i].Name)) : ("--", "EMPTY"));
        var file = ParamControl.Choice("FILE", null, 2, FileSave, i => i == FileSave
            ? ("SAVE", lib.Directory is null ? "NO FOLDER" : session.IsModified ? "MODIFIED" : "SAVED")
            : ("DEL", page is { _deleteArmed: true } ? "CLICK AGAIN" : session.Current.Kind == PatchKind.User ? "THIS PATCH" : "STOCK: NO"));
        var compare = ParamControl.Button("A/B  UNDO", () =>
            (session.IsComparing ? "B" : "A", $"U:{session.UndoCount} R:{session.RedoCount}"));
        page = new PatchPage(engine, session, namePage, bank, patch, file, compare, new PatchRender(content, renderer));
        return page;
    }

    private static string Trim(string s) => s.Length > 12 ? s[..12] : s;

    private PatchBank? BrowsedBank => _bank.Index < _session.Library.Banks.Count ? _session.Library.Banks[_bank.Index] : null;
    private bool CanDelete => _session.Current.Kind == PatchKind.User;

    private bool IsLoaded(int patch)
    {
        var (b, p) = _session.Library.Locate(_session.Current);
        return b == _bank.Index && p == patch;
    }

    public override string Title => PageKeys.Patch;

    public override void Enter(IPanelFeedback panel)
    {
        // Browse from wherever the current patch lives.
        var (b, p) = _session.Library.Locate(_session.Current);
        if (b < 0) b = Math.Max(0, _session.Library.BankIndex(_session.Current.Bank));
        _bank.SetChoiceCount(_session.Library.Banks.Count);
        _bank.SetIndex(Math.Max(0, b));
        SyncPatchList();
        _patch.SetIndex(Math.Max(0, p));
        _deleteArmed = false;
        base.Enter(panel);
    }

    private void SyncPatchList() => _patch.SetChoiceCount(Math.Max(1, BrowsedBank?.Patches.Count ?? 0));

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _patch)
        {
            // Load what's highlighted, unless that would throw away unsaved edits: then a click loads.
            if (!_session.IsModified && BrowsedBank is { Patches.Count: > 0 } browsed)
                _pendingLoad = browsed.Patches[_patch.Index];
            return;
        }
        if (control != _bank) return;
        SyncPatchList();
        _patch.SetIndex(0);
        RefreshEncoder(1);
    }

    protected override bool HasClickAction(int encoder) => encoder switch
    {
        0 => false,
        1 => BrowsedBank is { Patches.Count: > 0 },
        2 => (int)_file.Value == FileSave ? _session.Library.Directory is not null : CanDelete,
        3 => true,
        RenderKnob => _render.CanRender && !_render.Busy,
        _ => false,
    };

    public override void Update(double dt)
    {
        if (_pendingLoad is { } entry)
        {
            _pendingLoad = null;
            if (entry != _session.Current)
            {
                _session.Load(entry);
                _notice = null;
            }
        }
        if (_render.Update()) RefreshEncoder(RenderKnob);
        else if (_render.Busy) RefreshEncoder(RenderKnob); // progress
    }

    protected override void RenderSideBody(Framebuffer fb) => _render.Draw(fb, SideBodyTop, SideBodyHeight);

    protected override bool OnTurn(int encoder, int delta, bool fine)
    {
        switch (encoder)
        {
            case 2:
                _deleteArmed = false;
                return false; // FILE turns normally between SAVE and DELETE
            case 3:
                if (delta < 0) _session.Undo(); else _session.Redo();
                return true;
            default:
                return false;
        }
    }

    protected override void OnEncoderClick(int encoder)
    {
        switch (encoder)
        {
            case 1 when BrowsedBank is { Patches.Count: > 0 } bank:
                _session.Load(bank.Patches[_patch.Index]);
                _notice = null;
                break;
            case 2 when (int)_file.Value == FileSave && _session.Library.Directory is not null:
                _namePage.BeginPatch(_session.Current.Kind == PatchKind.Init ? "MY PATCH" : _session.Name, _session.DefaultSaveBank);
                Navigator?.GoTo(PageKeys.Name);
                break;
            case 2 when (int)_file.Value == FileDelete && CanDelete:
                if (!_deleteArmed)
                {
                    _deleteArmed = true; // destructive: needs a second click
                    break;
                }
                string name = _session.Name;
                _session.DeleteCurrent(); // triggers a refresh, which re-enters this page
                _deleteArmed = false;
                _file.SetIndex(FileSave);
                RefreshEncoder(2);
                _notice = $"DELETED {name}";
                break;
            case 3:
                _session.ToggleCompare();
                break;
            case RenderKnob:
                _render.Start(_session);
                break;
        }
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        string title = _session.Name + (_session.IsModified ? " *" : "");
        DotFont.Draw(fb, 6, BodyTop + 4, title, Framebuffer.Max, 2);
        DotFont.Draw(fb, 6, BodyTop + 22, $"IN {_session.Current.Bank}", 7);
        if (_deleteArmed) DotFont.DrawRight(fb, fb.Width - 6, BodyTop + 8, "CLICK FILE AGAIN TO DELETE", Framebuffer.Max);
        else if (_session.IsComparing) DotFont.DrawRight(fb, fb.Width - 6, BodyTop + 8, "COMPARING SAVED", 12);
        else if (_notice is not null) DotFont.DrawRight(fb, fb.Width - 6, BodyTop + 8, _notice, 9);
        else if (_session.IsModified && !IsLoaded(_patch.Index)) DotFont.DrawRight(fb, fb.Width - 6, BodyTop + 8, "UNSAVED - CLICK PATCH TO LOAD", 9);
        else if (_session.LastWarnings.Count > 0) DotFont.DrawRight(fb, fb.Width - 6, BodyTop + 8, _session.LastWarnings[0], 9);

        PatchBank? bank = BrowsedBank;
        int top = BodyTop + 40, rowH = 13;
        fb.HLine(4, top - 4, fb.Width - 8, 4);
        DotFont.DrawRight(fb, fb.Width - 6, BodyTop + 22, bank is null ? "" : $"BANK {bank.Name}{(bank.ReadOnly ? "  READ ONLY" : "")}", 7);
        if (bank is null || bank.Patches.Count == 0)
        {
            DotFont.Draw(fb, 20, top + 4, "EMPTY BANK - SAVE A PATCH INTO IT", 6);
            return;
        }

        var (loadedBank, loadedPatch) = _session.Library.Locate(_session.Current);
        int cursor = _patch.Index;
        int first = Math.Clamp(cursor - Rows / 2, 0, Math.Max(0, bank.Patches.Count - Rows));
        for (int r = 0; r < Rows && first + r < bank.Patches.Count; r++)
        {
            int i = first + r, y = top + r * rowH;
            bool selected = i == cursor;
            if (selected) fb.Rect(3, y - 2, fb.Width - 6, rowH, 9);
            byte ink = (byte)(selected ? Framebuffer.Max : 8);
            bool loaded = loadedBank == _bank.Index && loadedPatch == i;
            DotFont.Draw(fb, 8, y + 1, loaded ? ">" : " ", Framebuffer.Max);
            DotFont.Draw(fb, 20, y + 1, $"{i + 1:00}  {bank.Patches[i].Name}", ink);
        }
    }
}

/// <summary>
/// Naming a patch (or a new bank). With encoders: POSITION moves the cursor (click clears),
/// CHAR picks the letter there, BANK picks where to save (+ NEW, click: name a new bank),
/// SAVE writes it. With a keyboard: type; Backspace/Delete edit, arrows move, Enter saves, Esc cancels.
/// Only visible while naming.
/// </summary>
public sealed class NamePage : ParamPage
{
    public const string Charset = " ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-#.";

    private readonly char[] _name = new char[PatchLibrary.MaxNameLength];
    private readonly ParamControl _position, _char, _bank;
    private readonly List<string> _banks = [];
    private bool _active, _namingBank;
    private string _stashedPatchName = "";

    private NamePage(IEngineLink engine, ParamControl position, ParamControl character, ParamControl bank, ParamControl save)
        : base(engine, position, character, bank, save)
    {
        _position = position;
        _char = character;
        _bank = bank;
    }

    public static NamePage Create(IEngineLink engine)
    {
        NamePage? page = null;
        var position = ParamControl.Choice("POSITION", null, PatchLibrary.MaxNameLength, 0, i => ($"{i + 1}", "CLICK: CLEAR"));
        var character = ParamControl.Choice("CHAR", null, Charset.Length, 1, i => (Charset[i] == ' ' ? "SPC" : Charset[i].ToString(), "LETTER"));
        var bank = ParamControl.Choice("BANK", null, 1, 0, i => page is null || i >= page._banks.Count
            ? ("+NEW", "CLICK: NAME IT")
            : ($"{i + 1:00}", page._banks[i].Length > 12 ? page._banks[i][..12] : page._banks[i]));
        var save = ParamControl.Button("SAVE", () => page is { _namingBank: true } ? ("MAKE", "NEW BANK") : ("SAVE", "CLICK"));
        page = new NamePage(engine, position, character, bank, save);
        return page;
    }

    public override string Title => PageKeys.Name;
    public override string? Parent => PageKeys.Patch;
    public override bool IsVisible => _active;
    public override bool AcceptsText => true;

    public string CurrentName => new string(_name).Trim();

    /// <summary>Starts naming a patch, prefilled, saving into <paramref name="bank"/> unless changed.</summary>
    public void BeginPatch(string initial, string bank)
    {
        _active = true;
        _namingBank = false;
        SetName(initial);
        _pendingBank = bank;
    }

    private string? _pendingBank;

    private void SetName(string text)
    {
        Array.Fill(_name, ' ');
        string clean = PatchLibrary.CleanName(text);
        clean.AsSpan(0, Math.Min(clean.Length, _name.Length)).CopyTo(_name);
        _position.SetIndex(Math.Min(clean.Length, _name.Length - 1));
    }

    public override void Enter(IPanelFeedback panel)
    {
        RefreshBanks(_pendingBank);
        _pendingBank = null;
        SyncChar();
        base.Enter(panel);
        SetControl(2, _namingBank ? null : _bank);
    }

    /// <summary>Lists writable banks (plus "+ NEW" at the end) and selects <paramref name="select"/> if given.</summary>
    private void RefreshBanks(string? select)
    {
        if (Session is null) return;
        string? keep = select ?? (_bank.Index < _banks.Count ? _banks[_bank.Index] : null);
        _banks.Clear();
        _banks.AddRange(Session.Library.WritableBanks.Select(b => b.Name));
        _bank.SetChoiceCount(_banks.Count + 1);
        int index = keep is null ? -1 : _banks.IndexOf(keep);
        _bank.SetIndex(Math.Max(0, index));
    }

    /// <summary>Leaving without saving cancels: the page hides again.</summary>
    public override void Leave()
    {
        _active = false;
        _namingBank = false;
    }

    public override void HandleEvent(in ControlEvent e, IPanelFeedback panel)
    {
        if (e.Kind != ControlKind.Text)
        {
            base.HandleEvent(e, panel);
            return;
        }

        int cursor = _position.Index, last = _name.Length - 1;
        char c = (char)e.Index;
        switch (c)
        {
            case TextKeys.Enter: Save(); return;
            case TextKeys.Cancel: Cancel(); return;
            case TextKeys.Left: cursor--; break;
            case TextKeys.Right: cursor++; break;
            case TextKeys.Backspace:
                if (cursor == 0) return;
                cursor--;
                RemoveAt(cursor);
                break;
            case TextKeys.Delete:
                RemoveAt(cursor);
                break;
            default:
                char upper = char.ToUpperInvariant(c);
                if (Charset.IndexOf(upper) < 0) return;
                _name[cursor] = upper;
                if (cursor < last) cursor++;
                break;
        }
        _position.SetIndex(Math.Clamp(cursor, 0, last));
        RefreshEncoder(0);
        SyncChar();
    }

    private void RemoveAt(int index)
    {
        Array.Copy(_name, index + 1, _name, index, _name.Length - index - 1);
        _name[^1] = ' ';
    }

    protected override bool HasClickAction(int encoder) => encoder switch
    {
        0 or 3 => true,
        2 => !_namingBank && _bank.Index >= _banks.Count, // "+ NEW"
        _ => false,
    };

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _position) SyncChar();
        else if (control == _char) _name[_position.Index] = Charset[_char.Index];
    }

    private void SyncChar()
    {
        int idx = Charset.IndexOf(_name[_position.Index]);
        _char.SetIndex(idx < 0 ? 0 : idx);
        RefreshEncoder(1);
    }

    protected override void OnEncoderClick(int encoder)
    {
        switch (encoder)
        {
            case 0: // clear
                Array.Fill(_name, ' ');
                _position.SetIndex(0);
                SyncChar();
                RefreshEncoder(0);
                break;
            case 2 when !_namingBank && _bank.Index >= _banks.Count: // + NEW: name a bank, then come back
                _stashedPatchName = CurrentName;
                _namingBank = true;
                SetName("NEW BANK");
                SetControl(2, null);
                RefreshEncoder(0);
                SyncChar();
                break;
            case 3:
                Save();
                break;
        }
    }

    private void Save()
    {
        if (Session is not { } session) return;
        string name = CurrentName.Length == 0 ? "PATCH" : CurrentName;
        if (_namingBank)
        {
            string bank = session.Library.CreateBank(name);
            EndBankNaming(bank);
            return;
        }
        string target = _bank.Index < _banks.Count ? _banks[_bank.Index] : session.DefaultSaveBank;
        session.SaveAs(name, target);
        _active = false;
        Navigator?.Back();
    }

    private void Cancel()
    {
        if (_namingBank) EndBankNaming(null);
        else Navigator?.Back();
    }

    private void EndBankNaming(string? newBank)
    {
        _namingBank = false;
        SetName(_stashedPatchName);
        RefreshBanks(newBank);
        SetControl(2, _bank);
        RefreshEncoder(0);
        SyncChar();
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        const int scale = 3, advance = DotFont.Advance * scale;
        int x0 = (fb.Width - _name.Length * advance) / 2, y = BodyTop + 56;
        for (int i = 0; i < _name.Length; i++)
        {
            int x = x0 + i * advance;
            bool cursor = i == _position.Index;
            DotFont.Draw(fb, x, y, _name[i].ToString(), (byte)(cursor ? Framebuffer.Max : 11), scale);
            fb.HLine(x, y + DotFont.GlyphHeight * scale + 3, DotFont.GlyphWidth * scale, (byte)(cursor ? Framebuffer.Max : 3));
        }

        string heading = _namingBank ? "NAME THE NEW BANK"
            : $"SAVE INTO {(_bank.Index < _banks.Count ? _banks[_bank.Index] : "A NEW BANK")}";
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 18, heading, 9);
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 112, "TYPE OR TURN CHAR  -  ENTER SAVES", 6);
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 126, _namingBank ? "ESC: BACK TO PATCH NAME" : "ESC OR PAGE CLICK CANCELS", 5);
    }
}

/// <summary>
/// Rendering the current patch to a WAV (PATCH page, second bank), which is then added to the
/// sample sources: NOTE to play, HOLD time, max TAIL after release, GO (click) to render in the
/// background. Drawn on the second screen.
/// </summary>
internal sealed class PatchRender
{
    private readonly ContentLibrary _content;
    private readonly IOfflineRenderer? _renderer;
    private RenderJob? _job;
    private string _status = "READY";

    public PatchRender(ContentLibrary content, IOfflineRenderer? renderer)
    {
        _content = content;
        _renderer = renderer;
        Note = ParamControl.Choice("NOTE", null, 73, SampleSource.RootNote - 24, i => (Tuning.NoteName(i + 24), "ROOT = C4"));
        Hold = ParamControl.Exponential("HOLD", null, 0.1f, 20f, 120, 2, 2f, Formats.Time);
        Tail = ParamControl.Exponential("TAIL", null, 0.5f, 30f, 120, 2, 6f, v => (Formats.Time(v).Item1, "MAX " + Formats.Time(v).Item2));
        Go = ParamControl.Button("RENDER", GoDisplay);
    }

    public ParamControl Note { get; }
    public ParamControl Hold { get; }
    public ParamControl Tail { get; }
    public ParamControl Go { get; }

    public bool CanRender => _renderer is not null && _content.Root is not null;
    public bool Busy => _job is { IsDone: false };

    private (string, string) GoDisplay() => Busy ? ($"{_job!.Progress * 100:0}%", "RENDERING") : ("GO", CanRender ? "CLICK" : "UNAVAILABLE");

    private string TargetPath(string patchName)
    {
        string dir = Path.Combine(_content.Root!, "Samples", "Renders");
        string baseName = $"{patchName} {Tuning.NoteName((int)Note.Value + 24)}";
        string path = Path.Combine(dir, baseName + ".wav");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"{baseName} {n}.wav");
        return path;
    }

    public void Start(PatchSession session)
    {
        if (!CanRender || Busy) return;
        var request = new RenderRequest((int)Note.Value + 24, Hold.Value, Tail.Value, TargetPath(session.Name));
        _job = _renderer!.Start(session.Registry.Commands(), request);
        _status = "RENDERING " + Path.GetFileName(request.Path).ToUpperInvariant();
    }

    /// <returns>true when a render just finished (its knob's display changed).</returns>
    public bool Update()
    {
        if (_job is not { IsDone: true } done) return false;
        _job = null;
        if (done.Error is { } error)
        {
            _status = "ERROR: " + error.ToUpperInvariant();
            return true;
        }
        int index = _content.Samples.Add(done.Path);
        _status = $"SAVED AS SAMPLE SOURCE {index + 1:00}";
        return true;
    }

    public void Draw(Framebuffer fb, int top, int height)
    {
        fb.FillRect(0, top, fb.Width, height, 0);
        DotFont.Draw(fb, 4, top + 3, "RENDER", 9);
        if (!CanRender)
        {
            DotFont.Draw(fb, 6, top + 20, "NO CONTENT FOLDER - CANNOT WRITE FILES", 9);
            return;
        }
        DotFont.Draw(fb, 6, top + 16, $"PLAY {Tuning.NoteName((int)Note.Value + 24)} FOR {Formats.Time(Hold.Value).Item1} {Formats.Time(Hold.Value).Item2}, THEN", 8);
        DotFont.Draw(fb, 6, top + 27, $"KEEP THE TAIL UNTIL SILENT (MAX {Formats.Time(Tail.Value).Item1} {Formats.Time(Tail.Value).Item2})", 8);
        DotFont.Draw(fb, 6, top + 38, "INTO SAMPLES/RENDERS, READY FOR GRAIN AND SAMPLER", 6);

        int barY = top + 52, barW = fb.Width - 24;
        fb.Rect(12, barY, barW, 12, 8);
        float progress = Busy ? _job!.Progress : _status.StartsWith("SAVED") ? 1f : 0f;
        fb.FillRect(14, barY + 2, (int)((barW - 4) * progress), 8, 13);
        DotFont.Draw(fb, 12, barY + 17, _status.Length > 50 ? _status[..50] : _status, 11);
    }
}
