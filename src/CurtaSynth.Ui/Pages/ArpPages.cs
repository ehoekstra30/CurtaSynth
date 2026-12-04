using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Arpeggiator: MODE (click toggles LATCH), RATE, OCTAVES, GATE; and on the second bank the
/// master clock, TEMPO and SWING (shared with anything tempo-synced). The body shows the running
/// pattern as pitch bars with the playing step lit; the second screen shows the clock.
/// </summary>
public sealed class ArpPage(IEngineLink engine, ClockControls clock)
    : ParamPage(engine, clock.Mode, clock.Division, clock.Octaves, clock.Gate, clock.Tempo, clock.Swing, null, null)
{
    private readonly int[] _pattern = new int[ArpMonitor.MaxSteps];

    public override string Title => PageKeys.Arp;

    protected override bool HasClickAction(int encoder) => encoder == 0 || base.HasClickAction(encoder);

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder == 0)
        {
            Toggle(clock.Latch);
            RefreshEncoder(0);
        }
        else base.OnEncoderClick(encoder);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        string state = !clock.IsOn ? "OFF" : clock.IsLatched ? "LATCHED" : "HOLD KEYS";
        DotFont.Draw(fb, 6, BodyTop + 4, $"{clock.Tempo.Display.Value} BPM", Framebuffer.Max, 2);
        DotFont.DrawRight(fb, fb.Width - 6, BodyTop + 4, state, (byte)(clock.IsLatched ? Framebuffer.Max : 8));

        int n = Engine.Arp.Read(_pattern, out int step, out _);
        int top = BodyTop + 34, bottom = BodyTop + BodyHeight - 8;
        if (!clock.IsOn || n == 0)
        {
            DotFont.DrawCentered(fb, fb.Width / 2, (top + bottom) / 2 - 3, clock.IsOn ? "PLAY A CHORD" : "TURN MODE TO START", 6);
            return;
        }

        int lowest = _pattern.AsSpan(0, n).ToArray().Min(), highest = _pattern.AsSpan(0, n).ToArray().Max();
        int range = Math.Max(12, highest - lowest);
        int width = (fb.Width - 12) / Math.Max(1, n), x0 = 6;
        for (int i = 0; i < n; i++)
        {
            int h = 6 + (int)((_pattern[i] - lowest) / (float)range * (bottom - top - 16));
            int x = x0 + i * width;
            bool playing = i == step;
            fb.FillRect(x + 1, bottom - h, Math.Max(2, width - 2), h, (byte)(playing ? Framebuffer.Max : 5));
            if (playing) DotFont.DrawCentered(fb, x + width / 2, bottom - h - 10, Tuning.NoteName(_pattern[i]), Framebuffer.Max);
        }
    }

    /// <summary>The master clock: tempo, and eight steps with swing (odd steps start late).</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        int top = SideBodyTop;
        fb.FillRect(0, top, fb.Width, SideBodyHeight, 0);
        DotFont.Draw(fb, 4, top + 3, "CLOCK", 9);
        DotFont.DrawCentered(fb, fb.Width / 2, top + 14, $"{clock.Tempo.Display.Value} BPM", Framebuffer.Max, 3);

        float swing = clock.Swing.Value;
        int left = 30, width = fb.Width - 60, y = top + 62;
        for (int i = 0; i < 8; i++)
        {
            float pos = i / 8f + (i % 2 == 1 ? swing / 8f : 0f);
            int x = left + (int)(pos * width);
            fb.FillRect(x, y - (i % 2 == 0 ? 10 : 6), 3, i % 2 == 0 ? 10 : 6, (byte)(i % 2 == 0 ? Framebuffer.Max : 9));
        }
        fb.HLine(left, y + 2, width, 4);
        DotFont.DrawCentered(fb, fb.Width / 2, top + 70, "LFOS AND DELAY SYNC HERE TOO", 5);
    }
}

/// <summary>
/// The four macros (AMP / MACRO page, second screen): each one's level and what it moves.
/// Click a macro's knob to assign its targets.
/// </summary>
internal static class MacroView
{
    public static void Draw(Framebuffer fb, MacroControls macros, int top, int height)
    {
        fb.FillRect(0, top, fb.Width, height, 0);
        const int cellW = Panel.ScreenWidth / MacroControls.Count;
        for (int m = 0; m < MacroControls.Count; m++)
        {
            int x = m * cellW;
            if (m > 0) for (int dy = top + 2; dy < top + height - 2; dy += 3) fb.Plot(x, dy, 3);
            DotFont.Draw(fb, x + 4, top + 3, $"M{m + 1}", Framebuffer.Max);

            // A level bar beside the name, then the targets with their depths.
            float v = macros.Values[m].Value;
            int barX = x + 22, barW = cellW - 28;
            fb.Rect(barX, top + 3, barW, 7, 6);
            fb.FillRect(barX + 1, top + 4, (int)(v * (barW - 2)), 5, 13);

            int y = top + 16, used = 0;
            for (int k = 0; k < MacroControls.Slots; k++)
            {
                if (macros.TargetOf(m, k) is not { } target) continue;
                string label = target.Label.Length > 7 ? target.Label[..7] : target.Label;
                DotFont.Draw(fb, x + 4, y, label, 10);
                DotFont.DrawRight(fb, x + cellW - 4, y + 8, macros.Depths[m, k].Display.Value, 7);
                y += 17;
                used++;
            }
            if (used == 0) DotFont.Draw(fb, x + 4, y, "EMPTY", 4);
        }
    }
}

/// <summary>
/// One macro's assignments: SLOT 1–4, its TARGET (any parameter) and DEPTH (±100% of that knob's
/// travel), and LEARN: click, then turn any knob on any page to make it this slot's target.
/// </summary>
public sealed class MacroEditPage : ParamPage
{
    private readonly MacroControls _macros;
    private readonly int _macro;
    private readonly ParamControl _slot;

    private MacroEditPage(IEngineLink engine, MacroControls macros, int macro, ParamControl slot, ParamControl learn)
        : base(engine, slot, macros.Targets[macro, 0], macros.Depths[macro, 0], learn)
    {
        _macros = macros;
        _macro = macro;
        _slot = slot;
        // The base constructor sent slot 1; send the rest so the engine starts in sync.
        for (int k = 1; k < MacroControls.Slots; k++)
            foreach (ParamControl c in new[] { macros.Targets[macro, k], macros.Depths[macro, k] })
                if (c.Command is { } cmd) engine.Send(cmd);
    }

    public static MacroEditPage Create(IEngineLink engine, MacroControls macros, int macro)
    {
        var slot = ParamControl.Choice("SLOT", null, MacroControls.Slots, 0, i => ($"{i + 1}", "SLOT"));
        var learn = ParamControl.Button("LEARN", () =>
            macros.Learning is ({ } m, _) && m == macro ? ("WAIT", "TURN A KNOB") : ("LEARN", "CLICK"));
        return new MacroEditPage(engine, macros, macro, slot, learn);
    }

    public override string Title => PageKeys.MacroEdit(_macro);
    public override string? Parent => PageKeys.Macro;

    public override void Enter(IPanelFeedback panel)
    {
        base.Enter(panel);
        ShowSlot();
    }

    private void ShowSlot()
    {
        int k = (int)_slot.Value;
        SetControl(1, _macros.Targets[_macro, k]);
        SetControl(2, _macros.Depths[_macro, k]);
    }

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _slot) ShowSlot();
        else _macros.Apply(Engine);
    }

    protected override bool HasClickAction(int encoder) => encoder == 3;

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder != 3) return;
        if (_macros.Learning is ({ } m, _) && m == _macro) _macros.CancelLearn();
        else _macros.BeginLearn(_macro, (int)_slot.Value);
        RefreshEncoder(3);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DotFont.Draw(fb, 6, BodyTop + 4, $"M{_macro + 1} AT {_macros.Values[_macro].Display.Value}%", Framebuffer.Max, 2);
        if (_macros.Learning is ({ } learning, var learnSlot) && learning == _macro)
            DotFont.DrawRight(fb, fb.Width - 6, BodyTop + 8, $"SLOT {learnSlot + 1}: TURN ANY KNOB", Framebuffer.Max);

        int rowH = 30, top = BodyTop + 30;
        for (int k = 0; k < MacroControls.Slots; k++)
        {
            int y = top + k * rowH;
            bool selected = k == (int)_slot.Value;
            if (selected) fb.Rect(2, y - 2, fb.Width - 4, rowH - 2, 9);
            byte ink = (byte)(selected ? Framebuffer.Max : 8);
            DotFont.Draw(fb, 8, y + 4, $"{k + 1}", ink);
            ParamControl? target = _macros.TargetOf(_macro, k);
            DotFont.Draw(fb, 24, y + 4, target is null ? "-" : $"{target.Label}  {target.Param}".ToUpperInvariant(), ink);

            // Depth as a bipolar bar.
            float depth = _macros.Depths[_macro, k].Value;
            int mid = fb.Width / 2 + 60, half = 80, w = (int)(depth * half);
            fb.VLine(mid, y + 14, 8, 5);
            if (target is not null && w != 0) fb.FillRect(w > 0 ? mid + 1 : mid + w, y + 16, Math.Abs(w), 4, (byte)(selected ? 13 : 7));
        }
    }
}
