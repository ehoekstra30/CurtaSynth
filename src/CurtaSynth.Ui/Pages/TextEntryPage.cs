using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Entering a short piece of text (a tag, a search). With encoders: POSITION moves the cursor
/// (click clears), CHAR picks the letter, DONE finishes. With a keyboard: type; Backspace /
/// Delete edit, arrows move, Enter finishes, Esc goes back.
/// </summary>
public sealed class TextEntryPage : ParamPage
{
    private const string Charset = " ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-#.";

    private readonly char[] _text;
    private readonly ParamControl _position, _char;
    private readonly string? _parent;
    private readonly bool _alwaysVisible;
    private readonly string _prompt;
    private readonly Action<string>? _changed;
    private readonly Action<string> _done;
    private bool _active;

    private readonly ParamControl? _extra;
    private readonly Action<ParamControl>? _extraChanged;

    private TextEntryPage(IEngineLink engine, string title, string? parent, bool alwaysVisible, int length, string prompt,
        Action<string>? changed, Action<string> done, ParamControl position, ParamControl character, ParamControl finish,
        ParamControl? extra, Action<ParamControl>? extraChanged)
        : base(engine, position, character, extra, finish)
    {
        _extra = extra;
        _extraChanged = extraChanged;
        Title = title;
        _parent = parent;
        _alwaysVisible = alwaysVisible;
        _prompt = prompt;
        _changed = changed;
        _done = done;
        _text = new string(' ', length).ToCharArray();
        _position = position;
        _char = character;
    }

    /// <param name="alwaysVisible">A main page (FIND) rather than one opened for a single entry (NEW TAG).</param>
    /// <param name="extra">An optional third knob (e.g. FIND's tag filter) and what to do when it turns.</param>
    public static TextEntryPage Create(IEngineLink engine, string title, string? parent, bool alwaysVisible, int length,
        string prompt, Action<string> done, Action<string>? changed = null, string doneLabel = "DONE",
        ParamControl? extra = null, Action<ParamControl>? extraChanged = null)
    {
        var position = ParamControl.Choice("POSITION", null, length, 0, i => ($"{i + 1}", "CLICK: CLEAR"));
        var character = ParamControl.Choice("CHAR", null, Charset.Length, 1, i => (Charset[i] == ' ' ? "SPC" : Charset[i].ToString(), "LETTER"));
        var finish = ParamControl.Button(doneLabel, () => (doneLabel, "CLICK"));
        return new TextEntryPage(engine, title, parent, alwaysVisible, length, prompt, changed, done, position, character, finish, extra, extraChanged);
    }

    public override string Title { get; }
    public override string? Parent => _parent;
    public override bool IsVisible => _alwaysVisible || _active;
    public override bool AcceptsText => true;

    public string Text => new string(_text).Trim();

    public void Begin(string initial)
    {
        _active = true;
        Array.Fill(_text, ' ');
        string clean = initial.ToUpperInvariant();
        clean.AsSpan(0, Math.Min(clean.Length, _text.Length)).CopyTo(_text);
        _position.SetIndex(Math.Min(clean.Length, _text.Length - 1));
    }

    public override void Enter(IPanelFeedback panel)
    {
        SyncChar();
        base.Enter(panel);
    }

    public override void Leave()
    {
        if (!_alwaysVisible) _active = false;
    }

    public override void HandleEvent(in ControlEvent e, IPanelFeedback panel)
    {
        if (e.Kind != ControlKind.Text)
        {
            base.HandleEvent(e, panel);
            return;
        }
        int cursor = _position.Index, last = _text.Length - 1;
        char c = (char)e.Index;
        switch (c)
        {
            case TextKeys.Enter: Finish(); return;
            case TextKeys.Cancel: Navigator?.Back(); return;
            case TextKeys.Left: cursor--; break;
            case TextKeys.Right: cursor++; break;
            case TextKeys.Backspace:
                if (cursor == 0) return;
                cursor--;
                RemoveAt(cursor);
                break;
            case TextKeys.Delete: RemoveAt(cursor); break;
            default:
                char upper = char.ToUpperInvariant(c);
                if (Charset.IndexOf(upper) < 0) return;
                _text[cursor] = upper;
                if (cursor < last) cursor++;
                break;
        }
        _position.SetIndex(Math.Clamp(cursor, 0, last));
        RefreshEncoder(0);
        SyncChar();
        _changed?.Invoke(Text);
    }

    private void RemoveAt(int index)
    {
        Array.Copy(_text, index + 1, _text, index, _text.Length - index - 1);
        _text[^1] = ' ';
    }

    protected override bool HasClickAction(int encoder) => encoder is 0 or 3;

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _position) SyncChar();
        else if (control == _extra) _extraChanged?.Invoke(control);
        else if (control == _char)
        {
            _text[_position.Index] = Charset[_char.Index];
            _changed?.Invoke(Text);
        }
    }

    private void SyncChar()
    {
        int idx = Charset.IndexOf(_text[_position.Index]);
        _char.SetIndex(idx < 0 ? 0 : idx);
        RefreshEncoder(1);
    }

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder == 0)
        {
            Array.Fill(_text, ' ');
            _position.SetIndex(0);
            SyncChar();
            RefreshEncoder(0);
            _changed?.Invoke(Text);
        }
        else if (encoder == 3) Finish();
    }

    private void Finish()
    {
        if (!_alwaysVisible) _active = false;
        _done(Text);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        const int scale = 3, advance = DotFont.Advance * scale;
        int x0 = (fb.Width - _text.Length * advance) / 2, y = BodyTop + 56;
        for (int i = 0; i < _text.Length; i++)
        {
            int x = x0 + i * advance;
            bool cursor = i == _position.Index;
            DotFont.Draw(fb, x, y, _text[i].ToString(), (byte)(cursor ? Framebuffer.Max : 11), scale);
            fb.HLine(x, y + DotFont.GlyphHeight * scale + 3, DotFont.GlyphWidth * scale, (byte)(cursor ? Framebuffer.Max : 3));
        }
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 18, _prompt, 9);
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 116, "TYPE OR TURN CHAR  -  ENTER FINISHES", 6);
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 130, "ESC OR PAGE CLICK GOES BACK", 5);
    }
}
