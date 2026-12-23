using CurtaSynth.Core;
using CurtaSynth.Hal;

namespace CurtaSynth.Ui.Params;

/// <summary>
/// A page whose encoders each edit one <see cref="ParamControl"/>. Draws the parameter strip
/// along the bottom of each screen (encoders 0–3 under the main screen, 4–7 under the second);
/// subclasses draw the body above it (envelope graph, ...) and optionally a second-screen body.
///
/// Encoder push:
/// - Turning while held is a fine adjustment (as on hardware).
/// - Press-and-release without turning is a click: <see cref="OnEncoderClick"/>, which by
///   default follows the control's <see cref="ParamControl.ClickTarget"/>.
/// </summary>
public abstract class ParamPage : Page
{
    public const int BodyTop = UiRoot.HeaderHeight + 2;
    public const int BodyHeight = 160;
    protected const int StripTop = BodyTop + BodyHeight + 2;
    /// <summary>Second screen: the page's area between the scope band and the strip.</summary>
    protected const int SideBodyTop = UiRoot.SideBodyTop;
    protected const int SideBodyHeight = StripTop - 2 - SideBodyTop;
    private const int CellWidth = Panel.ScreenWidth / Panel.EncodersPerScreen;

    private readonly IEngineLink _engine;
    private readonly ParamControl?[] _controls;
    private readonly string?[] _labels = new string?[Panel.ParamEncoderCount];
    private readonly bool[] _held = new bool[Panel.ParamEncoderCount];
    private readonly bool[] _turnedWhileHeld = new bool[Panel.ParamEncoderCount];
    private IPanelFeedback? _panel;

    /// <param name="controls">
    /// One per encoder: 4 for the main bank only, or 8 to use the second screen's bank too.
    /// Null leaves that encoder unassigned.
    /// </param>
    protected ParamPage(IEngineLink engine, params ParamControl?[] controls)
    {
        if (controls.Length != Panel.EncodersPerScreen && controls.Length != Panel.ParamEncoderCount)
            throw new ArgumentException($"Expected {Panel.EncodersPerScreen} or {Panel.ParamEncoderCount} controls.", nameof(controls));
        _engine = engine;
        _controls = new ParamControl?[Panel.ParamEncoderCount];
        controls.CopyTo(_controls, 0);
        foreach (ParamControl? c in _controls)
            if (c?.Command is { } cmd) engine.Send(cmd); // engine starts in sync with the UI
    }

    protected IEngineLink Engine => _engine;

    protected ParamControl? ControlAt(int encoder) => _controls[encoder];

    public override void Enter(IPanelFeedback panel)
    {
        _panel = panel;
        Array.Clear(_held);
        for (int i = 0; i < _controls.Length; i++) RefreshEncoder(i);
    }

    /// <summary>Shows a different label for a shared control on this page (e.g. the OSC 1 mix level reads LEVEL on OSC 1).</summary>
    protected void OverrideLabel(int encoder, string label) => _labels[encoder] = label;

    private string LabelOf(int encoder) => _labels[encoder] ?? _controls[encoder]?.Label ?? "";

    /// <summary>Puts a different control on an encoder (e.g. the mod matrix switching slots).</summary>
    protected void SetControl(int encoder, ParamControl? control)
    {
        _controls[encoder] = control;
        RefreshEncoder(encoder);
    }

    protected void RefreshEncoder(int i)
    {
        if (_panel is null) return;
        _panel.SetEncoderLabel(i, _controls[i] is null ? "" : LabelOf(i));
        ParamControl? c = _controls[i];
        _panel.SetEncoderRing(i, c is null || c.IsButton ? IPanelFeedbackExtensions.Unassigned : c.Position);
    }

    public override void HandleEvent(in ControlEvent e, IPanelFeedback panel)
    {
        if ((uint)e.Index >= (uint)_controls.Length) return;
        int i = e.Index;

        if (e.Kind == ControlKind.EncoderPush)
        {
            if (e.Pressed)
            {
                _held[i] = true;
                _turnedWhileHeld[i] = false;
            }
            else if (_held[i])
            {
                _held[i] = false;
                if (!_turnedWhileHeld[i]) OnEncoderClick(i);
            }
            return;
        }

        if (e.Kind != ControlKind.EncoderTurn) return;
        if (_held[i]) _turnedWhileHeld[i] = true;
        bool fine = _held[i] || (e.Modifiers & ControlModifiers.Fine) != 0;
        if (OnTurn(i, e.Delta, fine)) return;

        ParamControl? c = _controls[i];
        if (c is null) return;
        if (Session?.BeforeChange(c) == false) return; // captured (e.g. by macro LEARN)
        if (c.Turn(e.Delta, fine)) Apply(i, c);
    }

    /// <summary>Sends a control's value to the engine and updates its ring. For pages that change values themselves.</summary>
    /// <param name="encoder">Encoder whose ring to update, or -1 for a control that isn't on an encoder.</param>
    protected void Apply(int encoder, ParamControl c)
    {
        if (c.Command is { } cmd) _engine.Send(cmd);
        if (encoder >= 0) _panel?.SetEncoderRing(encoder, c.Position);
        OnParamChanged(c);
    }

    /// <summary>Called after the user changes one of this page's controls.</summary>
    protected virtual void OnParamChanged(ParamControl control) { }

    /// <summary>Flips a 0/1 control (e.g. tempo SYNC) as an undoable edit and sends it.</summary>
    protected void Toggle(ParamControl control)
    {
        if (Session?.BeforeChange(control) == false) return;
        control.SetIndex(control.Index == 0 ? 1 : 0);
        Apply(-1, control);
    }

    /// <summary>Lets a page take over turning an encoder (e.g. dragging an effect). Return true if handled.</summary>
    protected virtual bool OnTurn(int encoder, int delta, bool fine) => false;

    /// <summary>An encoder was clicked (pushed and released without turning).</summary>
    protected virtual void OnEncoderClick(int encoder)
    {
        if (_controls[encoder]?.ClickTarget?.Invoke() is { } target) Navigator?.GoTo(target);
    }

    /// <summary>Whether clicking this encoder does something; shown as a marker in its cell.</summary>
    protected virtual bool HasClickAction(int encoder) => _controls[encoder]?.ClickTarget?.Invoke() is not null;

    /// <summary>Whether a cell's label is drawn inverted: its value belongs to something special (a GROOVE step's lock).</summary>
    protected virtual bool IsMarked(int encoder) => false;

    public sealed override void Render(Framebuffer fb)
    {
        RenderBody(fb);
        DrawParamStrip(fb, 0);
    }

    public sealed override void RenderSide(Framebuffer fb)
    {
        RenderSideBody(fb);
        DrawParamStrip(fb, Panel.EncodersPerScreen);
    }

    /// <summary>Draw inside y = <see cref="BodyTop"/> .. <see cref="BodyTop"/> + <see cref="BodyHeight"/>.</summary>
    protected abstract void RenderBody(Framebuffer fb);

    /// <summary>
    /// Draw on the second screen inside y = <see cref="SideBodyTop"/> .. + <see cref="SideBodyHeight"/>
    /// (below the scope band). The area is cleared when the page is entered; by default it stays empty.
    /// </summary>
    protected virtual void RenderSideBody(Framebuffer fb) { }

    /// <summary>The cells of one screen's encoder bank, starting at encoder <paramref name="first"/>.</summary>
    private void DrawParamStrip(Framebuffer fb, int first)
    {
        fb.FillRect(0, StripTop, fb.Width, fb.Height - StripTop, 0);
        fb.HLine(0, StripTop, fb.Width, 5);

        for (int i = first; i < first + Panel.EncodersPerScreen; i++)
        {
            int x0 = (i - first) * CellWidth;
            int cx = x0 + CellWidth / 2;
            if (i > first)
                for (int y = StripTop + 4; y < fb.Height - 4; y += 2) fb.Set(x0, y, 4);

            if (_controls[i] is not { } c)
            {
                DotFont.DrawCentered(fb, cx, StripTop + 22, "-", 3);
                continue;
            }

            var (value, unit) = c.Display;
            if (IsMarked(i))
            {
                int w = DotFont.Measure(LabelOf(i));
                fb.FillRect(cx - w / 2 - 2, StripTop + 4, w + 4, 11, Framebuffer.Max);
                DotFont.DrawCentered(fb, cx, StripTop + 6, LabelOf(i), 0);
            }
            else DotFont.DrawCentered(fb, cx, StripTop + 6, LabelOf(i), 8);
            if (HasClickAction(i))
            {
                // Click marker: a small right-pointing triangle in the cell's top-right corner.
                int mx = x0 + CellWidth - 9, my = StripTop + 6;
                for (int r = 0; r < 7; r++) fb.HLine(mx, my + r, 1 + Math.Min(r, 6 - r), 9);
            }
            DotFont.DrawCentered(fb, cx, StripTop + 18, value, Framebuffer.Max, 2);
            if (unit.Length > 0) DotFont.DrawCentered(fb, cx, StripTop + 36, unit, 7);

            if (c.IsButton) continue; // buttons have no position
            if (c.MacroOffset != 0) DotFont.Draw(fb, x0 + 4, StripTop + 6, "M", 12); // a macro is moving this

            // Position bar: dotted track, solid fill.
            int barX = x0 + 8, barW = CellWidth - 16, barY = fb.Height - 8;
            for (int x = barX; x < barX + barW; x += 2) fb.Set(x, barY, 3);
            fb.FillRect(barX, barY - 1, (int)MathF.Round(barW * c.Position), 3, 12);
        }
    }
}
