using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Filter: type, cutoff, resonance, drive; the body plots the frequency response, 20 Hz–20 kHz.
/// The second bank is the mod envelope (A D S R; it reaches the filter, or anything else, through
/// the mod matrix), drawn on the second screen with a live playhead. Clicking it opens MOD.
/// </summary>
public sealed class FilterPage(IEngineLink engine, FilterControls filter, EnvelopeControls modEnv)
    : ParamPage(engine, filter.Type, filter.Cutoff, filter.Resonance, filter.Drive, modEnv.Attack, modEnv.Decay, modEnv.Sustain, modEnv.Release)
{
    private const float MinDb = -42f, MaxDb = 24f;
    private const double FadeLevelsPerSecond = 90;
    private double _fadeDebt;

    public override string Title => PageKeys.Filter;

    public override void Update(double dt) => _fadeDebt += dt * FadeLevelsPerSecond;

    protected override void RenderSideBody(Framebuffer fb)
    {
        // Fade rather than clear, so the moving playhead leaves a short phosphor trail.
        int fade = (int)_fadeDebt;
        _fadeDebt -= fade;
        fb.Fade(0, SideBodyTop, fb.Width, SideBodyHeight, fade);
        EnvelopeGraph.Draw(fb, SideBodyTop, SideBodyHeight, modEnv, Engine.ModEnvelope);
        fb.FillRect(2, SideBodyTop + 2, 60, 10, 0);
        DotFont.Draw(fb, 4, SideBodyTop + 3, "MOD ENV", 9);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        int left = 10, width = fb.Width - 20, top = BodyTop + 14, bottom = BodyTop + BodyHeight - 12;
        int Y(float db) => bottom - (int)MathF.Round((Math.Clamp(db, MinDb, MaxDb) - MinDb) / (MaxDb - MinDb) * (bottom - top));

        // Grid: decades and the 0 dB line.
        foreach (float f in new[] { 100f, 1000f, 10000f })
        {
            int x = left + (int)(MathF.Log(f / 20f) / MathF.Log(1000f) * width);
            for (int y = top; y <= bottom; y += 3) fb.Plot(x, y, 2);
            DotFont.DrawCentered(fb, x, bottom + 3, f >= 1000 ? $"{f / 1000:0}K" : $"{f:0}", 4);
        }
        for (int x = left; x < left + width; x += 3) fb.Plot(x, Y(0), 3);

        float fc = filter.Cutoff.Value;
        float k = 1.414f - 1.39f * filter.Resonance.Value; // same damping as the engine
        FilterType type = filter.CurrentType;
        int prevY = 0;
        for (int i = 0; i < width; i++)
        {
            float f = 20f * MathF.Pow(1000f, i / (float)(width - 1));
            float x = f / fc;
            float re = 1 - x * x, im = k * x, den = MathF.Sqrt(re * re + im * im);
            float mag = type switch
            {
                FilterType.BandPass => x / den,
                FilterType.HighPass => x * x / den,
                FilterType.LowPass24 => 1 / (den * den),
                _ => 1 / den,
            };
            int y = Y(20 * MathF.Log10(MathF.Max(mag, 1e-6f)));
            if (i > 0) fb.Line(left + i - 1, prevY, left + i, y, Framebuffer.Max);
            if (i % 2 == 0) for (int fy = y + 2; fy <= bottom; fy += 2) fb.Plot(left + i, fy, 2);
            prevY = y;
        }

        int cx = left + (int)(MathF.Log(fc / 20f) / MathF.Log(1000f) * width);
        for (int y = top; y <= bottom; y += 2) fb.Plot(cx, y, 8);
        DotFont.Draw(fb, 4, BodyTop + 3, $"{filter.Type.Display.Value}  {Formats.Hertz(fc).Item1} {Formats.Hertz(fc).Item2}", 9);
    }
}

/// <summary>An LFO: shape, rate, mode, phase. The body draws two cycles of the shape with a live dot and lists where it's routed.</summary>
public sealed class LfoPage(IEngineLink engine, LfoControls lfo, MatrixControls matrix)
    : ParamPage(engine, lfo.Shape, lfo.Rate, lfo.Mode, lfo.Phase)
{
    private const double FadeLevelsPerSecond = 120;

    // A fixed pseudo-random pattern to preview the random shapes.
    private static readonly float[] Preview = [0.6f, -0.3f, 0.9f, -0.8f, 0.1f, -0.5f, 0.7f, -0.1f];
    private double _fadeDebt;

    public override string Title => PageKeys.Lfo(lfo.Index);
    public override string? Parent => PageKeys.Lfos;

    // RATE: click toggles tempo sync, and the knob switches between Hz and note lengths.
    public override void Enter(IPanelFeedback panel)
    {
        base.Enter(panel);
        SetControl(1, lfo.RateControl);
    }

    protected override bool HasClickAction(int encoder) => encoder == 1 || base.HasClickAction(encoder);

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder != 1)
        {
            base.OnEncoderClick(encoder);
            return;
        }
        Toggle(lfo.Sync);
        SetControl(1, lfo.RateControl);
    }

    public override void Update(double dt) => _fadeDebt += dt * FadeLevelsPerSecond;

    protected override void RenderBody(Framebuffer fb)
    {
        int fade = (int)_fadeDebt;
        _fadeDebt -= fade;
        fb.Fade(0, BodyTop, fb.Width, BodyHeight, fade);

        int left = 10, width = fb.Width - 20, mid = BodyTop + BodyHeight / 2 + 4, amp = 56;
        for (int x = left; x < left + width; x += 4) fb.Plot(x, mid, 3);
        fb.VLine(left + width / 2, mid - amp, 2 * amp, 2);

        LfoShape shape = lfo.CurrentShape;
        float offset = lfo.Phase.Value;
        int prevY = 0;
        for (int i = 0; i < width; i++)
        {
            float p = 2f * i / width; // two cycles
            int y = mid - (int)MathF.Round(Shape(shape, p + offset) * amp);
            if (i > 0) fb.Line(left + i - 1, prevY, left + i, y, 10);
            prevY = y;
        }

        var (phase, value) = Engine.Lfos.Read(lfo.Index);
        int dx = left + (int)(phase * width / 2), dy = mid - (int)MathF.Round(value * amp);
        fb.FillRect(dx - 2, dy - 2, 5, 5, Framebuffer.Max);
        for (int y = Math.Min(dy, mid); y <= Math.Max(dy, mid); y += 2) fb.Plot(dx, y, 9);

        fb.FillRect(0, BodyTop, fb.Width, 12, 0);
        var (rate, unit) = lfo.RateControl.Display;
        DotFont.Draw(fb, 4, BodyTop + 3, $"{LfoControls.ShapeCodes[(int)shape]}  {rate} {unit}  {lfo.Mode.Display.Value}", 9);
        var source = ModSource.Lfo1 + lfo.Index;
        DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 3, matrix.DescribeRoutes(source), (byte)(matrix.RoutesFrom(source).Any() ? 13 : 5));
    }

    internal static float Shape(LfoShape shape, float p)
    {
        int cycle = (int)MathF.Floor(p);
        p -= cycle;
        return shape switch
        {
            LfoShape.Sine => MathF.Sin(2 * MathF.PI * p),
            LfoShape.Triangle => p < 0.25f ? 4 * p : p < 0.75f ? 2 - 4 * p : 4 * p - 4,
            LfoShape.RampUp => 2 * p - 1,
            LfoShape.RampDown => 1 - 2 * p,
            LfoShape.Square => p < 0.5f ? 1 : -1,
            LfoShape.SampleHold => Preview[(cycle * 2 + (p < 0.5f ? 0 : 1)) & 7],
            LfoShape.Drift => Preview[cycle & 7] + (Preview[(cycle + 1) & 7] - Preview[cycle & 7]) * (0.5f - 0.5f * MathF.Cos(MathF.PI * p)),
            _ => 0,
        };
    }
}

/// <summary>
/// MOD: the modulation sources and where they go.
/// - Main bank and screen: all three LFOs at a glance, each in its own live lane. SELECT
///   highlights one; SHAPE and RATE edit it; EDIT opens its full page (mode and phase). LFO 1–3
///   are detail pages of this one. An LFO routed in the matrix (non-zero amount) is drawn live
///   and bright with where it goes; an unused one is dimmed.
/// - Second bank and screen: the mod matrix. SLOT picks one of the eight slots; SOURCE, DEST
///   and AMOUNT edit it (clicking SOURCE / DEST opens the page that owns it). The second screen
///   lists every slot with its amount.
/// </summary>
public sealed class LfoOverviewPage : ParamPage
{
    private const double FadeLevelsPerSecond = 120;

    private readonly LfoControls[] _lfos;
    private readonly MatrixControls _matrix;
    private readonly ParamControl _select;
    private double _fadeDebt;

    private const int SlotKnob = 4;

    private LfoOverviewPage(IEngineLink engine, LfoControls[] lfos, MatrixControls matrix, ParamControl select, ParamControl edit)
        : base(engine, select, lfos[0].Shape, lfos[0].Rate, edit, matrix.Slot, matrix.Sources[0], matrix.Dests[0], matrix.Amounts[0])
    {
        _lfos = lfos;
        _matrix = matrix;
        _select = select;
        // The constructor only sent slot 1; make sure every slot reaches the engine.
        for (int s = 1; s < ModMatrix.Slots; s++)
            foreach (ParamControl c in new[] { matrix.Sources[s], matrix.Dests[s], matrix.Amounts[s] })
                if (c.Command is { } cmd) engine.Send(cmd);
    }

    public static LfoOverviewPage Create(IEngineLink engine, LfoControls[] lfos, MatrixControls matrix)
    {
        var select = ParamControl.Choice("SELECT", null, lfos.Length, 0,
            i => ($"LFO{i + 1}", IsRouted(matrix, i) ? "ACTIVE" : "UNUSED"));
        var edit = ParamControl.Button("EDIT", () => ("EDIT", "MODE PHASE"));
        return new LfoOverviewPage(engine, lfos, matrix, select, edit);
    }

    /// <summary>Whether an LFO actually affects the sound: routed in the matrix with a non-zero amount.</summary>
    public static bool IsRouted(MatrixControls matrix, int lfo) => matrix.RoutesFrom(ModSource.Lfo1 + lfo).Any();

    public override string Title => PageKeys.Matrix;

    private LfoControls Selected => _lfos[(int)_select.Value];

    public override void Enter(IPanelFeedback panel)
    {
        base.Enter(panel);
        ShowSelected();
    }

    private void ShowSelected()
    {
        SetControl(1, Selected.Shape);
        SetControl(2, Selected.RateControl);
        int slot = _matrix.SelectedSlot;
        SetControl(SlotKnob + 1, _matrix.Sources[slot]);
        SetControl(SlotKnob + 2, _matrix.Dests[slot]);
        SetControl(SlotKnob + 3, _matrix.Amounts[slot]);
    }

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _select || control == _matrix.Slot) ShowSelected();
        RefreshEncoder(0); // SELECT shows whether the LFO is routed, which matrix edits change
    }

    protected override bool HasClickAction(int encoder) => encoder is 0 or 2 or 3 || base.HasClickAction(encoder);

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder is 0 or 3) Navigator?.GoTo(PageKeys.Lfo(Selected.Index));
        else if (encoder == 2)
        {
            Toggle(Selected.Sync); // RATE click: tempo sync on/off
            ShowSelected();
        }
        else base.OnEncoderClick(encoder); // matrix SOURCE / DEST: the page that owns it
    }

    public override void Update(double dt) => _fadeDebt += dt * FadeLevelsPerSecond;

    protected override void RenderBody(Framebuffer fb)
    {
        int fade = (int)_fadeDebt;
        _fadeDebt -= fade;
        fb.Fade(0, BodyTop, fb.Width, BodyHeight, fade);

        int laneH = BodyHeight / _lfos.Length;
        for (int l = 0; l < _lfos.Length; l++)
        {
            LfoControls lfo = _lfos[l];
            int top = BodyTop + l * laneH, mid = top + laneH / 2 + 4, amp = laneH / 2 - 9;
            int left = 70, width = fb.Width - left - 8;
            bool selected = l == (int)_select.Value;
            bool active = IsRouted(_matrix, l);

            fb.FillRect(0, top, left - 2, laneH, 0);
            fb.FillRect(left, top, width, 1, 0);
            if (selected) fb.Rect(1, top + 1, fb.Width - 2, laneH - 2, 9);
            byte ink = (byte)(selected ? Framebuffer.Max : active ? 11 : 5);
            var (rate, unit) = lfo.RateControl.Display;
            DotFont.Draw(fb, 6, top + 6, $"LFO {l + 1}", ink);
            DotFont.Draw(fb, 6, top + 18, LfoControls.ShapeCodes[(int)lfo.Shape.Value], (byte)(ink * 2 / 3));
            DotFont.Draw(fb, 6, top + 30, lfo.IsSynced ? rate : $"{rate}{(unit == "HZ" ? "HZ" : "S")}", (byte)(ink * 2 / 3));

            int prev = 0;
            for (int i = 0; i < width; i++)
            {
                float p = 2f * i / width + lfo.Phase.Value;
                int y = mid - (int)MathF.Round(LfoPage.Shape(lfo.CurrentShape, p) * amp);
                byte wave = (byte)(active ? (selected ? 12 : 9) : (selected ? 5 : 3));
                if (i > 0) fb.Line(left + i - 1, prev, left + i, y, wave);
                prev = y;
            }

            // Only a routed LFO is "live": show where it is now, and where it goes.
            if (active)
            {
                var (phase, value) = Engine.Lfos.Read(l);
                int dx = left + (int)(phase * width / 2), dy = mid - (int)MathF.Round(value * amp);
                fb.FillRect(dx - 1, dy - 1, 3, 3, Framebuffer.Max);
            }
            string routes = _matrix.DescribeRoutes(ModSource.Lfo1 + l);
            int tw = DotFont.Measure(routes);
            fb.FillRect(fb.Width - tw - 12, top + 4, tw + 8, 10, 0);
            DotFont.DrawRight(fb, fb.Width - 8, top + 5, routes, (byte)(active ? 13 : 5));
        }
    }

    /// <summary>Every matrix slot: source, destination and a bipolar amount bar.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        fb.FillRect(0, SideBodyTop, fb.Width, SideBodyHeight, 0);
        int rowH = SideBodyHeight / ModMatrix.Slots;
        for (int s = 0; s < ModMatrix.Slots; s++)
        {
            int y = SideBodyTop + s * rowH;
            bool selected = s == _matrix.SelectedSlot;
            bool active = _matrix.IsActive(s);
            if (selected) fb.Rect(1, y, fb.Width - 2, rowH, 8);

            byte ink = (byte)(selected ? Framebuffer.Max : active ? 11 : 5);
            string source = ModMatrix.SourceCodes[(int)_matrix.Sources[s].Value];
            string dest = ModMatrix.DestCodes[(int)_matrix.Dests[s].Value];
            DotFont.Draw(fb, 6, y + 2, $"{s + 1}", ink);
            DotFont.Draw(fb, 22, y + 2, source, ink);
            DotFont.Draw(fb, 64, y + 2, ">", (byte)(ink / 2 + 1));
            DotFont.Draw(fb, 76, y + 2, dest, ink);

            // Bipolar amount bar around a centre tick.
            float amount = _matrix.Amounts[s].Value;
            int barCenter = 210, barHalf = 50;
            fb.VLine(barCenter, y + 1, rowH - 2, 4);
            int w = (int)MathF.Round(amount * barHalf);
            if (w != 0) fb.FillRect(w > 0 ? barCenter + 1 : barCenter + w, y + 3, Math.Abs(w), 4, (byte)(active ? 12 : 5));
            DotFont.DrawRight(fb, fb.Width - 6, y + 2, _matrix.Amounts[s].Display.Value, ink);
        }
    }
}
