using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>Shared drawing for the output and effect pages.</summary>
internal static class OutputViews
{
    /// <summary>Vertical L/R peak meters at the right edge of the body.</summary>
    public static void Meters(Framebuffer fb, IEngineLink engine, int top, int height)
    {
        var (l, r) = engine.Output.Read();
        int x = fb.Width - 22;
        for (int c = 0; c < 2; c++)
        {
            float level = c == 0 ? l : r;
            int mx = x + c * 10, bottom = top + height - 12;
            int h = (int)(Math.Clamp(level, 0f, 1f) * (height - 20));
            for (int y = bottom; y > bottom - (height - 20); y -= 3) fb.HLine(mx, y, 6, 2);
            for (int y = bottom; y > bottom - h; y -= 3) fb.HLine(mx, y, 6, (byte)(y < top + 18 ? Framebuffer.Max : 11));
            DotFont.Draw(fb, mx, bottom + 3, c == 0 ? "L" : "R", 6);
        }
    }
}

/// <summary>
/// How notes become voices: POLY (notes at once), UNISON (voices per note), DETUNE (spread of
/// the stack), DRIFT (analog pitch wander). The body draws one note's unison stack in pitch
/// and stereo. The second bank is how notes are played (GLIDE, LEGATO, VELO, BEND; see
/// <see cref="PlayViews"/>), drawn on the second screen.
/// </summary>
public sealed class VoicePage(IEngineLink engine, VoiceControls voice, OutputControls output)
    : ParamPage(engine, voice.Polyphony, voice.Unison, voice.Detune, voice.Drift,
        voice.Glide, voice.Legato, voice.VelocitySens, voice.BendRange)
{
    public override string Title => PageKeys.Voice;

    protected override void RenderSideBody(Framebuffer fb) => PlayViews.Draw(fb, voice, SideBodyTop, SideBodyHeight);

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        int unison = (int)voice.Unison.Value, poly = (int)voice.Polyphony.Value;
        float detune = voice.Detune.Value, spread = output.Spread.Value, drift = voice.Drift.Value;
        int total = Math.Min(16, poly * unison);

        DotFont.Draw(fb, 6, BodyTop + 4, $"{poly} NOTE{(poly == 1 ? "" : "S")} X {unison} VOICE{(unison == 1 ? "" : "S")} = {total} OF 16", 9);

        // Pitch (vertical) against stereo position (horizontal) for each voice in a stack.
        int left = 30, width = fb.Width - 60, mid = BodyTop + 86, pitchScale = 44;
        for (int x = left; x <= left + width; x += 3) fb.Plot(x, mid, 3);
        DotFont.Draw(fb, left - 18, mid - 3, "L", 6);
        DotFont.Draw(fb, left + width + 8, mid - 3, "R", 6);
        DotFont.Draw(fb, 6, mid - pitchScale - 6, "+50C", 4);
        DotFont.Draw(fb, 6, mid + pitchScale - 2, "-50C", 4);
        for (int u = 0; u < unison; u++)
        {
            float position = unison > 1 ? 2f * u / (unison - 1) - 1f : 0f;
            float cents = position * detune * 0.5f;
            int x = left + (int)((Math.Clamp(output.Pan.Value + position * spread, -1f, 1f) + 1) / 2 * width);
            int y = mid - (int)(cents / 50f * pitchScale);
            fb.FillRect(x - 2, y - 2, 5, 5, Framebuffer.Max);
            if (drift > 0) for (int d = 1; d <= 3; d++) { fb.Plot(x, y - d * 4 * (int)MathF.Ceiling(drift * 2), 6); fb.Plot(x, y + d * 4 * (int)MathF.Ceiling(drift * 2), 6); }
        }
        DotFont.Draw(fb, 6, BodyTop + BodyHeight - 12, drift > 0 ? "DRIFT: EACH OSCILLATOR WANDERS" : "VOLUME / PAN / SPREAD: ON FX", 6);
    }
}

/// <summary>The output stage (volume, pan, stereo spread) as a stereo field with meters.</summary>
internal static class OutputStage
{
    public static void Draw(Framebuffer fb, IEngineLink engine, OutputControls output, int top, int height)
    {
        fb.FillRect(0, top, fb.Width, height, 0);
        int left = 20, width = fb.Width - 70, y = top + height / 2 + 4;
        int X(float pan) => left + (int)((Math.Clamp(pan, -1f, 1f) + 1) / 2 * width);

        DotFont.Draw(fb, 4, top + 3, "OUTPUT", 9);
        DotFont.Draw(fb, left - 10, y - 3, "L", 7);
        DotFont.Draw(fb, left + width + 4, y - 3, "R", 7);
        for (int x = left; x <= left + width; x += 3) fb.Plot(x, y, 4);

        float pan = output.Pan.Value, spread = output.Spread.Value;
        int x0 = X(pan - spread), x1 = X(pan + spread), h = Math.Min(14, height / 2 - 16);
        for (int yy = y - h; yy <= y + h; yy += 2)
            for (int x = x0; x <= x1; x += 2) fb.Plot(x, yy, 5);
        fb.FillRect(X(pan) - 1, y - h - 6, 3, 2 * h + 13, Framebuffer.Max);
        DotFont.Draw(fb, 60, top + 3, spread > 0 ? "VOICES SCATTER IN THE BAND" : "ALL VOICES AT PAN", 6);

        OutputViews.Meters(fb, engine, top, height);
    }
}

/// <summary>
/// Effects chain: all nine effects in processing order, drawn as a 3×3 snake (IN top left, OUT
/// bottom right). CHAIN highlights an effect (turn) and grabs/drops it to reorder (click, turn,
/// click). MIX edits the highlighted effect's mix; PRESET steps through its presets (from CUSTOM,
/// right starts at the first, left at the last); EDIT opens its own page. The second bank is
/// the output stage after the chain: VOLUME, PAN, SPREAD.
/// </summary>
public sealed class FxPage : ParamPage
{
    private const int Columns = 3;
    private readonly OutputControls _output;
    private readonly ParamControl _cursor, _preset;
    private readonly int[] _chain;
    private bool _grabbed;

    private FxPage(IEngineLink engine, OutputControls output, ParamControl cursor, ParamControl preset, ParamControl edit, int[] chain)
        : base(engine, cursor, output.MixOf(chain[0]), preset, edit, output.Volume, output.Pan, output.Spread, null)
    {
        _output = output;
        _cursor = cursor;
        _preset = preset;
        _chain = chain;
        if (output.Chain.Command is { } cmd) engine.Send(cmd); // the order isn't on an encoder, so send it here
        foreach (int fx in chain) // only the first effect's mix was sent by the base constructor
            if (output.MixOf(fx).Command is { } command) engine.Send(command);
    }

    public static FxPage Create(IEngineLink engine, OutputControls output)
    {
        int[] chain = FxChain.Decode((int)output.Chain.Value);
        FxPage? page = null;
        var cursor = ParamControl.Choice("CHAIN", null, chain.Length, 0,
            i => (FxChain.Names[chain[i]], page is { _grabbed: true } ? "TURN: MOVE" : "PUSH: GRAB"));
        var preset = ParamControl.Choice("PRESET", null, 1, 0, _ => page?.PresetDisplay() ?? ("--", ""));
        var edit = ParamControl.Button("EDIT", () => ("EDIT", page is null ? "" : FxChain.Names[page.Selected]));
        page = new FxPage(engine, output, cursor, preset, edit, chain);
        return page;
    }

    public override string Title => PageKeys.Fx;

    protected override void RenderSideBody(Framebuffer fb) => OutputStage.Draw(fb, Engine, _output, SideBodyTop, SideBodyHeight);

    /// <summary>The effects in processing order (FxChain ids).</summary>
    public IReadOnlyList<int> Chain => _chain;

    public bool IsGrabbing => _grabbed;

    /// <summary>The highlighted effect.</summary>
    public int Selected => _chain[(int)_cursor.Value];

    /// <summary>The highlighted effect's current preset, or -1 (CUSTOM).</summary>
    public int Preset => FxPresetMatching.Match(_output, Selected);

    public override void Enter(IPanelFeedback panel)
    {
        // The order may have changed under us (patch load, undo): rebuild the chain from it.
        FxChain.Decode((int)_output.Chain.Value, _chain);
        _grabbed = false;
        base.Enter(panel);
        ShowSelected();
    }

    private (string, string) PresetDisplay()
    {
        int match = Preset;
        int count = FxPresets.For(Selected).Count;
        return match < 0 ? ("CUSTOM", $"{count} PRESETS") : (Trim(FxPresets.For(Selected)[match].Name, 9), $"{match + 1} OF {count}");
    }

    private static string Trim(string s, int n) => s.Length > n ? s[..n] : s;

    private void ShowSelected()
    {
        SetControl(1, _output.MixOf(Selected));
        OverrideLabel(1, OutputControls.MixLabel(Selected));
        RefreshEncoder(1);
        _preset.SetChoiceCount(FxPresets.For(Selected).Count);
        _preset.SetIndex(Math.Max(0, Preset));
        RefreshEncoder(2);
    }

    protected override bool HasClickAction(int encoder) => encoder is 0 or 3 || base.HasClickAction(encoder);

    protected override void OnEncoderClick(int encoder)
    {
        switch (encoder)
        {
            case 0: _grabbed = !_grabbed; break;
            case 3: Navigator?.GoTo(FxChain.Names[Selected]); break;
            default: base.OnEncoderClick(encoder); break;
        }
    }

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _cursor) ShowSelected();
    }

    protected override bool OnTurn(int encoder, int delta, bool fine)
    {
        if (encoder == 2)
        {
            StepPreset(delta);
            return true;
        }
        if (encoder != 0 || !_grabbed) return false;

        int from = (int)_cursor.Value, to = Math.Clamp(from + Math.Sign(delta), 0, _chain.Length - 1);
        if (to == from) return true;
        if (Session?.BeforeChange(_output.Chain) == false) return true;
        (_chain[from], _chain[to]) = (_chain[to], _chain[from]);
        _cursor.SetIndex(to);
        RefreshEncoder(0);
        if (_output.Chain.SetIndex(FxChain.Encode(_chain))) Apply(-1, _output.Chain);
        ShowSelected();
        return true;
    }

    private void StepPreset(int delta)
    {
        int fx = Selected, count = FxPresets.For(fx).Count, match = Preset;
        int next = match < 0 ? (delta > 0 ? 0 : count - 1) : Math.Clamp(match + delta, 0, count - 1);
        if (next == match) return;
        ApplyPreset(fx, FxPresets.For(fx)[next]);
        _preset.SetIndex(next);
        RefreshEncoder(2);
    }

    /// <summary>Sets every setting of the preset (one undo step). An effect that was off is turned up to the preset's mix.</summary>
    public void ApplyPreset(int fx, FxPreset preset)
    {
        ParamControl[] settings = _output.SettingsOf(fx);
        if (Session?.BeforeChange(settings[0]) == false) return;
        foreach (var (param, value) in preset.Settings)
            if (Array.Find(settings, s => s.Param == param) is { } c && c.SetValue(value)) Apply(-1, c);
        ParamControl mix = _output.MixOf(fx);
        if (mix.Value <= 0 && mix.SetValue(preset.Mix)) Apply(1, mix);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        const int inW = 22, outW = 26, gap = 14, boxH = 24, rowGap = 14;
        int boxW = (fb.Width - inW - outW - (Columns - 1) * gap) / Columns;
        int top = BodyTop + 20, selected = (int)_cursor.Value;

        (int X, int Y) Cell(int position)
        {
            int row = position / Columns, col = position % Columns;
            if (row % 2 == 1) col = Columns - 1 - col; // snake: odd rows run right to left
            return (inW + col * (boxW + gap), top + row * (boxH + rowGap));
        }

        // Signal path: IN → row 0 → down → row 1 (backwards) → down → row 2 → OUT.
        var (fx0, fy0) = Cell(0);
        DotFont.Draw(fb, 4, fy0 + boxH / 2 - 3, "IN", 8);
        fb.HLine(16, fy0 + boxH / 2, fx0 - 16, 6);
        for (int p = 0; p + 1 < _chain.Length; p++)
        {
            var (ax, ay) = Cell(p);
            var (bx, by) = Cell(p + 1);
            if (ay == by) fb.HLine(Math.Min(ax, bx) + boxW, ay + boxH / 2, gap, 6);
            else fb.VLine(ax + boxW / 2, ay + boxH, rowGap, 6);
        }
        var (lx, ly) = Cell(_chain.Length - 1);
        fb.HLine(lx + boxW, ly + boxH / 2, fb.Width - outW - lx - boxW + 4, 6);
        DotFont.DrawRight(fb, fb.Width - 2, ly + boxH / 2 - 3, "OUT", 8);

        for (int i = 0; i < _chain.Length; i++)
        {
            int fx = _chain[i];
            var (x, y) = Cell(i);
            float mix = _output.MixOf(fx).Value;
            bool isSelected = i == selected;
            byte ink = (byte)(mix > 0 || isSelected ? 14 : 5);

            fb.FillRect(x - 2, y - 3, boxW + 4, boxH + 6, 0);
            if (_grabbed && isSelected)
            {
                // Grabbed: lifted (drawn raised and solid) with drag arrows on both sides.
                fb.FillRect(x, y - 2, boxW, boxH, 12);
                DotFont.DrawCentered(fb, x + boxW / 2, y + 5, FxChain.Names[fx], 0);
                DotFont.Draw(fb, x - 7, y + 7, "<", Framebuffer.Max);
                DotFont.Draw(fb, x + boxW + 2, y + 7, ">", Framebuffer.Max);
            }
            else
            {
                fb.Rect(x, y, boxW, boxH, ink);
                if (isSelected) fb.Rect(x - 2, y - 2, boxW + 4, boxH + 4, 10);
                DotFont.DrawCentered(fb, x + boxW / 2, y + 6, FxChain.Names[fx], ink);
                fb.FillRect(x + 3, y + boxH - 6, (int)((boxW - 6) * mix), 3, (byte)(mix > 0 ? 12 : 0));
            }
        }

        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 4,
            _grabbed ? "TURN CHAIN TO MOVE - PUSH TO DROP" : "CHAIN: TURN = PICK, PUSH = GRAB.  EDIT: OPEN", 6);
        var (value, unit) = _output.MainOf(Selected).Display;
        DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + BodyHeight - 12,
            $"{FxChain.Names[Selected]}  {OutputControls.MixLabel(Selected)} {_output.MixOf(Selected).Display.Value}%  {_output.MainOf(Selected).Label} {value} {unit}", 9);
    }
}

/// <summary>
/// One effect's own page (a detail page of FX, titled with the effect's name): its four knobs
/// and a picture of what it does. Clicking a synced effect's time knob (DELAY TIME, TREMOLO
/// RATE) toggles tempo sync.
/// </summary>
public sealed class FxEffectPage : ParamPage
{
    private readonly OutputControls _output;
    private readonly ClockControls _clock;
    private readonly int _fx;

    public FxEffectPage(IEngineLink engine, OutputControls output, ClockControls clock, int fx)
        : base(engine, output.PageControls(fx))
    {
        _output = output;
        _clock = clock;
        _fx = fx;
    }

    public override string Title => FxChain.Names[_fx];
    public override string? Parent => PageKeys.Fx;

    private ParamControl? SyncControl => _fx switch
    {
        FxChain.Delay => _output.DelaySync,
        FxChain.Tremolo => _output.TremoloSync,
        _ => null,
    };

    public override void Enter(IPanelFeedback panel)
    {
        base.Enter(panel);
        ParamControl?[] controls = _output.PageControls(_fx); // synced knobs swap between seconds and note lengths
        for (int i = 0; i < controls.Length; i++) SetControl(i, controls[i]);
        if (_fx == FxChain.Tremolo) OverrideLabel(3, "DEPTH");
        RefreshEncoder(3);
    }

    protected override bool HasClickAction(int encoder) => encoder == 0 && SyncControl is not null;

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder != 0 || SyncControl is not { } sync) return;
        Toggle(sync);
        SetControl(0, _output.PageControls(_fx)[0]);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        int match = FxPresetMatching.Match(_output, _fx);
        string preset = match < 0 ? "CUSTOM" : FxPresets.For(_fx)[match].Name;
        DotFont.DrawRight(fb, fb.Width - 30, BodyTop + 3, preset, 9);
        switch (_fx)
        {
            case FxChain.Chorus: Views.Chorus(fb, _output); break;
            case FxChain.Delay: Views.Delay(fb, _output, _clock); break;
            case FxChain.Reverb: Views.Reverb(fb, _output); break;
            case FxChain.Tremolo: Views.Tremolo(fb, _output); break;
            case FxChain.Drive: Views.Drive(fb, _output); break;
            case FxChain.Phaser: Views.Phaser(fb, _output); break;
            case FxChain.Flanger: Views.Flanger(fb, _output); break;
            case FxChain.Crush: Views.Crush(fb, _output); break;
            case FxChain.Eq: Views.Eq(fb, _output); break;
        }
        OutputViews.Meters(fb, Engine, BodyTop, BodyHeight);
    }

    /// <summary>The body pictures: drawn from the settings, not live audio.</summary>
    private static class Views
    {
        private const int Left = 12;
        private static int Width(Framebuffer fb) => fb.Width - 50;

        /// <summary>Two modulated delays in quadrature, drawn as their L/R sweeps.</summary>
        public static void Chorus(Framebuffer fb, OutputControls o)
        {
            int width = Width(fb), mid = BodyTop + BodyHeight / 2;
            float depth = o.ChorusDepth.Value * 50;
            for (int c = 0; c < 2; c++)
            {
                int prev = 0;
                for (int i = 0; i < width; i++)
                {
                    int y = mid - (int)(MathF.Sin(2 * MathF.PI * (2f * i / width + c * 0.25f)) * depth);
                    if (i > 0) fb.Line(Left + i - 1, prev, Left + i, y, (byte)(c == 0 ? 13 : 7));
                    prev = y;
                }
            }
            DotFont.Draw(fb, 4, BodyTop + 3, "L BRIGHT  R DIM", 6);
        }

        /// <summary>The train of echoes (ping-pong alternates up/down = left/right).</summary>
        public static void Delay(Framebuffer fb, OutputControls o, ClockControls clock)
        {
            int width = Width(fb), mid = BodyTop + BodyHeight / 2 + 6, maxH = 60, left = 14;
            bool ping = (DelayMode)(int)o.DelayMode.Value == DelayMode.PingPong;
            float time = o.DelaySeconds(clock.Tempo.Value), feedback = o.DelayFeedback.Value;
            float dark = 1f - MathF.Log(o.DelayTone.Value / 300f) / MathF.Log(20000f / 300f); // 0 bright .. 1 dark
            float span = MathF.Max(time * 8, 1f);

            for (int x = left; x < left + width; x += 3) fb.Plot(x, mid, 3);
            fb.VLine(left, mid - maxH, 2 * maxH, Framebuffer.Max);
            float level = 1f;
            for (int n = 1; n < 40 && level > 0.02f; n++)
            {
                level = n == 1 ? 1f : level * feedback;
                int x = left + (int)(n * time / span * width);
                if (x >= left + width) break;
                int h = (int)(level * maxH * (1 - 0.5f * dark * Math.Min(1, n / 4f)));
                bool up = !ping || n % 2 == 1;
                fb.VLine(x, up ? mid - h : mid, h + 1, (byte)Math.Max(4, 14 - n));
            }
            DotFont.Draw(fb, 4, BodyTop + 3, ping ? "PING-PONG  UP = L  DOWN = R" : "STEREO", 6);
            DotFont.Draw(fb, 4, BodyTop + BodyHeight - 10, "CLICK TIME: TEMPO SYNC", 5);
        }

        /// <summary>The tail's decay with its pre-delay gap and a dense dotted body.</summary>
        public static void Reverb(Framebuffer fb, OutputControls o)
        {
            int width = Width(fb), bottom = BodyTop + BodyHeight - 10, top = BodyTop + 18;
            float decay = o.ReverbDecay.Value, pre = o.ReverbPredelay.Value;
            float span = MathF.Max(1f, decay * 1.2f + pre);
            float density = 0.3f + 0.7f * o.ReverbSize.Value;
            var rng = new Random(7); // fixed pattern: a picture of a tail, not live data

            fb.VLine(Left, top, bottom - top, Framebuffer.Max);
            int preX = Left + (int)(pre / span * width);
            for (int y = top; y <= bottom; y += 4) fb.Plot(preX, y, 6);
            int prev = top;
            for (int x = preX; x < Left + width; x++)
            {
                float t = (x - preX) / (float)width * span;
                float env = MathF.Pow(10f, -3f * t / decay); // RT60 curve
                int y = bottom - (int)(env * (bottom - top));
                fb.Line(x - 1, prev, x, y, 12);
                prev = y;
                for (int yy = y + 2; yy < bottom; yy += 2)
                    if (rng.NextDouble() < density * 0.5) fb.Plot(x, yy, (byte)(3 + 4 * o.ReverbDamp.Value * (1 - env)));
            }
            DotFont.Draw(fb, 4, BodyTop + 3, $"RT60 {Formats.Time(decay).Item1} {Formats.Time(decay).Item2}", 7);
        }

        /// <summary>Gain over two cycles: L bright, R dim (offset by WIDTH).</summary>
        public static void Tremolo(Framebuffer fb, OutputControls o)
        {
            int width = Width(fb), top = BodyTop + 26, bottom = BodyTop + BodyHeight - 20;
            float depth = o.TremoloMix.Value, offset = 0.5f * o.TremoloWidth.Value;
            var shape = (TremoloShape)(int)o.TremoloShape.Value;
            static float Wave(TremoloShape s, float p)
            {
                p -= MathF.Floor(p);
                return s switch
                {
                    TremoloShape.Triangle => p < 0.5f ? 2 * p : 2 - 2 * p,
                    TremoloShape.Square => p < 0.5f ? 1f : 0f,
                    _ => 0.5f + 0.5f * MathF.Sin(2 * MathF.PI * p),
                };
            }
            for (int x = Left; x < Left + width; x += 3) fb.Plot(x, bottom, 3);
            for (int c = 1; c >= 0; c--)
            {
                int prev = 0;
                for (int i = 0; i < width; i++)
                {
                    float g = 1f - depth * (1f - Wave(shape, 2f * i / width + c * offset));
                    int y = bottom - (int)(g * (bottom - top));
                    if (i > 0) fb.Line(Left + i - 1, prev, Left + i, y, (byte)(c == 0 ? 13 : 6));
                    prev = y;
                }
            }
            DotFont.Draw(fb, 4, BodyTop + 3, "GAIN  L BRIGHT  R DIM", 6);
            DotFont.Draw(fb, 4, BodyTop + BodyHeight - 10, "CLICK RATE: TEMPO SYNC", 5);
        }

        /// <summary>The transfer curve (input across, output up), level-compensated as the engine does it.</summary>
        public static void Drive(Framebuffer fb, OutputControls o)
        {
            int size = BodyHeight - 30, cx = Left + Width(fb) / 2, cy = BodyTop + 16 + size / 2, half = size / 2;
            float g = MathF.Pow(10f, o.DriveGain.Value / 20f), comp = 0.25f / MathF.Tanh(0.25f * g);
            var shape = (DriveShape)(int)o.DriveShape.Value;
            for (int i = -half; i <= half; i += 3) { fb.Plot(cx + i, cy, 3); fb.Plot(cx, cy + i, 3); fb.Plot(cx + i, cy - i, 4); }
            int prev = 0;
            for (int i = -half; i <= half; i++)
            {
                float x = i / (float)half * g;
                float y = shape switch
                {
                    DriveShape.Hard => Math.Clamp(x, -1f, 1f),
                    DriveShape.Tube => x >= 0 ? MathF.Tanh(x) : MathF.Tanh(1.8f * x) / 1.8f,
                    DriveShape.Fold => MathF.Sin(x),
                    _ => MathF.Tanh(x),
                } * comp;
                int py = cy - (int)(Math.Clamp(y, -1f, 1f) * half);
                if (i > -half) fb.Line(cx + i - 1, prev, cx + i, py, 13);
                prev = py;
            }
            DotFont.Draw(fb, 4, BodyTop + 3, "IN ACROSS, OUT UP", 6);
        }

        /// <summary>The swept band on a log frequency axis, with the notches at the middle of the sweep.</summary>
        public static void Phaser(Framebuffer fb, OutputControls o)
        {
            int width = Width(fb), mid = BodyTop + BodyHeight / 2 + 10;
            float octaves = 0.5f + 5f * o.PhaserDepth.Value, lo = 200f, hi = MathF.Min(lo * MathF.Pow(2f, octaves), 21600f);
            int X(float hz) => Left + (int)(MathF.Log(hz / 20f) / MathF.Log(1000f) * width);
            FrequencyAxis(fb, width, mid + 34);
            for (int x = X(lo); x <= X(hi); x += 2)
                for (int y = mid - 30; y <= mid + 30; y += 4) fb.Plot(x, y, 4);
            int notches = (int)o.PhaserStages.Value / 2;
            float center = lo * MathF.Pow(2f, octaves / 2);
            for (int n = 0; n < notches; n++)
            {
                float hz = center * MathF.Pow(2f, (n - (notches - 1) / 2f) * 0.9f);
                if (hz > 20 && hz < 20000) fb.VLine(X(hz), mid - 30 + (int)(o.PhaserFeedback.Value * 20), 60 - (int)(o.PhaserFeedback.Value * 20), 13);
            }
            DotFont.Draw(fb, 4, BodyTop + 3, $"SWEEP {Formats.Hertz(lo).Item1}{Formats.Hertz(lo).Item2}-{Formats.Hertz(hi).Item1}{Formats.Hertz(hi).Item2}  {notches} NOTCHES", 6);
        }

        /// <summary>The comb's response at the middle of the sweep (linear frequency, 0–4 kHz).</summary>
        public static void Flanger(Framebuffer fb, OutputControls o)
        {
            int width = Width(fb), top = BodyTop + 20, bottom = BodyTop + BodyHeight - 18;
            float delay = o.FlangerDelay.Value / 1000f * (1f - 0.95f * o.FlangerDepth.Value * 0.5f);
            float fbk = o.FlangerFeedback.Value;
            int prev = 0;
            for (int i = 0; i < width; i++)
            {
                float w = 2 * MathF.PI * (4000f * i / width) * delay;
                // y = x + d, d = z^-D (x + fb d): H = 1 + z^-D / (1 - fb z^-D)
                float re = MathF.Cos(w), im = -MathF.Sin(w);
                float dr = 1 - fbk * re, di = -fbk * im, den = dr * dr + di * di;
                float hr = 1 + (re * dr + im * di) / den, hi = (im * dr - re * di) / den;
                float mag = MathF.Sqrt(hr * hr + hi * hi) / (1 + 1 / (1 - MathF.Abs(fbk)));
                int y = bottom - (int)(Math.Clamp(mag, 0f, 1f) * (bottom - top));
                if (i > 0) fb.Line(Left + i - 1, prev, Left + i, y, 13);
                prev = y;
            }
            DotFont.Draw(fb, 4, BodyTop + 3, "COMB 0-4 KHZ, SWEEP MIDDLE", 6);
        }

        /// <summary>A sine through the crusher: held steps and quantised levels, with hiss dots.</summary>
        public static void Crush(Framebuffer fb, OutputControls o)
        {
            int width = Width(fb), mid = BodyTop + BodyHeight / 2 + 6, amp = 56;
            float levels = MathF.Pow(2f, o.CrushBits.Value - 1f);
            // The picture shows a 200 Hz sine over 10 ms: one hold step per (rate) sample.
            float stepX = width * 48000f / o.CrushRate.Value / 480f;
            var rng = new Random(3);
            for (int x = Left; x < Left + width; x += 3) fb.Plot(x, mid, 3);
            int prevY = mid;
            float held = 0, next = 0;
            for (int i = 0; i < width; i++)
            {
                if (i >= next)
                {
                    held = MathF.Round(MathF.Sin(2 * MathF.PI * 2f * i / width) * levels) / levels;
                    next += MathF.Max(1f, stepX);
                }
                int y = mid - (int)(held * amp);
                fb.Line(Left + i - 1, prevY, Left + i, y, 13);
                prevY = y;
                if (rng.NextDouble() < o.CrushNoise.Value * 0.3) fb.Plot(Left + i, y + rng.Next(-6, 7), 6);
            }
            DotFont.Draw(fb, 4, BodyTop + 3, $"{Formats.Bits(o.CrushBits.Value).Item1} BITS AT {Formats.Hertz(o.CrushRate.Value).Item1} {Formats.Hertz(o.CrushRate.Value).Item2}", 6);
        }

        /// <summary>The response curve on a log frequency axis (±15 dB), scaled by AMOUNT.</summary>
        public static void Eq(Framebuffer fb, OutputControls o)
        {
            int width = Width(fb), mid = BodyTop + BodyHeight / 2, range = 54;
            float amount = o.EqMix.Value;
            FrequencyAxis(fb, width, mid + range + 6);
            for (int x = Left; x < Left + width; x += 3) fb.Plot(x, mid, 4);
            DotFont.Draw(fb, Left + width - 30, mid - range, "+15", 4);
            DotFont.Draw(fb, Left + width - 30, mid + range - 6, "-15", 4);
            int prev = 0;
            for (int i = 0; i < width; i++)
            {
                float hz = 20f * MathF.Pow(1000f, i / (float)width);
                float lowShelf = 1f / (1f + MathF.Pow(hz / 150f, 2f)), highShelf = 1f / (1f + MathF.Pow(5000f / hz, 2f));
                float bell = MathF.Exp(-MathF.Pow(MathF.Log2(hz / o.EqMidFreq.Value) / 0.8f, 2f));
                float db = amount * (o.EqLow.Value * lowShelf + o.EqMid.Value * bell + o.EqHigh.Value * highShelf);
                int y = mid - (int)(Math.Clamp(db, -15f, 15f) / 15f * range);
                if (i > 0) fb.Line(Left + i - 1, prev, Left + i, y, (byte)(amount > 0 ? 13 : 6));
                prev = y;
            }
            DotFont.Draw(fb, 4, BodyTop + 3, amount > 0 ? "LOW 150HZ  MID AT FREQ  HIGH 5KHZ" : "AMOUNT 0: FLAT (SET IT ON FX)", 6);
        }

        private static void FrequencyAxis(Framebuffer fb, int width, int y)
        {
            foreach (var (hz, label) in new[] { (100f, "100"), (1000f, "1K"), (10000f, "10K") })
            {
                int x = Left + (int)(MathF.Log(hz / 20f) / MathF.Log(1000f) * width);
                fb.VLine(x, y - 3, 3, 6);
                DotFont.DrawCentered(fb, x, y + 1, label, 5);
            }
        }
    }
}
