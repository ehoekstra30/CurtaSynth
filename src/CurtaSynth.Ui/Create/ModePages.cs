using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Create;

/// <summary>
/// WANDER layers: a random walk over the notes of the layer's ON steps (set them on SEQ), or over
/// the project's key when none are on. CHANCE of a note at each free step (else a rest), how far
/// a move may jump (MOVE: near neighbours .. anywhere), how many steps each note HOLDs, and the
/// chance of an OCTAVE jump. The second bank has RATE (the step length, shared with SEQ).
/// The body draws the notes as a ladder by pitch, lighting the one playing.
/// </summary>
public sealed class WanderPage : ProjectPage
{
    private WanderPage(IEngineLink engine, ProjectSession p, ParamControl chance, ParamControl move, ParamControl hold, ParamControl octave,
        ParamControl rate)
        : base(engine, p, chance, move, hold, octave, rate, null, null, null)
    {
        Bind(chance, () => p.Layer.WanderChance, v => p.Layer.WanderChance = v);
        Bind(move, () => p.Layer.WanderMove, v => p.Layer.WanderMove = v);
        Bind(hold, () => p.Layer.WanderHold, v => p.Layer.WanderHold = (int)v);
        Bind(octave, () => p.Layer.WanderOctave, v => p.Layer.WanderOctave = v);
        Bind(rate, () => p.Layer.Division, v => p.Layer.Division = (int)v);
    }

    public static WanderPage Create(IEngineLink engine, ProjectSession p) => new(engine, p,
        ParamControl.Linear("CHANCE", null, 0, 1, 100, 5, 0.7f, v => (Formats.Percent(v).Item1, "NOTE / STEP")),
        ParamControl.Linear("MOVE", null, 0, 1, 100, 5, 0.3f, v => (v < 0.05f ? "NEAR" : v > 0.95f ? "ANY" : Formats.Percent(v).Item1, "JUMPS")),
        new ParamControl("HOLD", null, 15, 1, 2, i => i + 1, v => ($"{v:0}", v < 1.5f ? "STEP" : "STEPS")),
        ParamControl.Linear("OCTAVE", null, 0, 1, 100, 5, 0.15f, v => (Formats.Percent(v).Item1, "JUMP +/-")),
        ParamControl.Choice("RATE", null, NoteDivisions.Names.Length, 12, i => (NoteDivisions.Names[i], "PER STEP")));

    public override string Title => CreateKeys.Wander;

    public override bool IsVisible => Project.Layer is { Type: LayerType.Synth, SynthMode: SynthMode.Wander };

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DrawLayerLine(fb, BodyTop + 4);

        // The notes it walks: the ON steps in order, or the key's scale.
        Span<int> notes = stackalloc int[LayerSnapshot.MaxSteps];
        Span<int> steps = stackalloc int[LayerSnapshot.MaxSteps];
        int count = 0;
        for (int i = 0; i < Layer.Length; i++)
            if (Layer.Steps[i] is { On: true } st)
            {
                steps[count] = i;
                notes[count++] = st.RandomNote ? -1 : st.Note;
            }
        bool key = count == 0;
        ProjectFile proj = Project.Project;
        if (key)
            for (count = 0; count < 8; count++)
            {
                steps[count] = count;
                notes[count] = Harmony.Degree(proj.Root, proj.Scale, count - 1) - 12;
            }

        int lo = 127, hi = 0;
        for (int i = 0; i < count; i++)
            if (notes[i] >= 0) { lo = Math.Min(lo, notes[i]); hi = Math.Max(hi, notes[i]); }
        if (lo > hi) { lo = 48; hi = 72; }
        int top = BodyTop + 32, height = 80, span = Math.Max(1, hi - lo);
        int playing = Project.IsPlaying && Project.Monitor is { } m ? m.Step(Project.Selected) : -1;
        int cell = Math.Clamp((fb.Width - 16) / count, 2, 36);
        int shown = Math.Min(count, (fb.Width - 16) / cell); // a long pattern: as many as fit
        for (int i = 0; i < shown; i++)
        {
            int x = 8 + i * cell, w = cell > 8 ? cell - 4 : cell - 1;
            bool lit = playing == steps[i];
            if (notes[i] < 0)
            {
                // RND step: any note of the scale.
                for (int y = top; y < top + height; y += 3) fb.HLine(x, y, w, (byte)(lit ? Framebuffer.Max : 4));
                DotFont.DrawCentered(fb, x + w / 2, top + height + 4, "?", 8);
                continue;
            }
            int y0 = top + height - 6 - (notes[i] - lo) * (height - 6) / span;
            fb.FillRect(x, y0, w, 6, (byte)(lit ? Framebuffer.Max : 8));
            for (int y = y0 + 8; y < top + height; y += 3) fb.HLine(x + w / 2, y, 1, 3); // a stem down to the floor
            if (cell >= 14) DotFont.DrawCentered(fb, x + w / 2, top + height + 4, Harmony.NoteNames[notes[i] % 12], (byte)(lit ? Framebuffer.Max : 7));
        }

        string what = key ? $"NO STEPS ON: WANDERS {Harmony.KeyName(proj.Root, proj.Scale)}" : $"WANDERS {count} NOTES (SET THEM ON SEQ)";
        DotFont.Draw(fb, 8, BodyTop + 140, what, 6);
    }

    /// <summary>What the settings mean in time.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        int top = SideBodyTop;
        fb.FillRect(0, top, fb.Width, SideBodyHeight, 0);
        double stepSeconds = NoteDivisions.BeatsOf(Layer.Division) * 60.0 / Project.Project.Tempo;
        DotFont.Draw(fb, 4, top + 3, "WANDER", 9);
        DotFont.Draw(fb, 60, top + 3, $"NOTES LAST {stepSeconds * Layer.WanderHold:0.0#} S", 11);
        double perMinute = 60.0 / (stepSeconds * (Layer.WanderHold + (1 - Layer.WanderChance) / Math.Max(0.05, Layer.WanderChance)));
        DotFont.Draw(fb, 60, top + 13, $"ABOUT {perMinute:0} NOTES A MINUTE", 7);
        DrawLayerWave(fb, Project.Selected, 6, top + 28, fb.Width - 12, SideBodyHeight - 32, bright: true);
    }
}

/// <summary>
/// LIVE layers: a loop of BARS bars holding what you played. REC (click) starts recording the
/// keyboard into the selected layer, over what's there (the scene starts if it was stopped); click
/// again or stop the scene to finish. QUANT snaps note starts to a grid as they're recorded.
/// CLEAR (click twice) erases the loop. The body is a piano roll of the loop with its playhead.
/// </summary>
public sealed class LivePage : ProjectPage
{
    private readonly ParamControl _rec, _clear;
    private bool _clearArmed;
    private double _blink;

    private LivePage(IEngineLink engine, ProjectSession p, ParamControl rec, ParamControl bars, ParamControl quantize, ParamControl clear)
        : base(engine, p, rec, bars, quantize, clear)
    {
        _rec = rec;
        _clear = clear;
        Bind(bars, () => p.Layer.LiveBars, v => p.Layer.LiveBars = (int)v);
        Bind(quantize, () => p.Layer.LiveQuantize, v => p.Layer.LiveQuantize = (int)v);
    }

    public static LivePage Create(IEngineLink engine, ProjectSession p)
    {
        LivePage? page = null;
        var rec = ParamControl.Button("REC", () => p.Recording && p.RecordLayer == p.Selected ? ("REC", "CLICK: STOP") : ("OFF", "CLICK: RECORD"));
        var clear = ParamControl.Button("CLEAR", () => page is { _clearArmed: true } ? ("SURE?", "CLICK AGAIN") : ("CLEAR", $"{p.Layer.LiveNotes.Count} NOTES"));
        page = new LivePage(engine, p, rec,
            new ParamControl("BARS", null, 15, 1, 4, i => i + 1, v => ($"{v:0}", v < 1.5f ? "BAR" : "BARS")),
            ParamControl.Choice("QUANT", null, LayerFile.LiveQuantizeNames.Length, 1, i => (LayerFile.LiveQuantizeNames[i], i == 0 ? "AS PLAYED" : "GRID")),
            clear);
        return page;
    }

    public override string Title => CreateKeys.Live;

    public override bool IsVisible => Project.Layer is { Type: LayerType.Synth, SynthMode: SynthMode.Live };

    protected override bool HasClickAction(int encoder) => encoder is 0 or 3;

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder == 0) Project.ToggleRecord();
        else if (encoder == 3)
        {
            if (_clearArmed) Project.ClearLive();
            _clearArmed = !_clearArmed;
        }
        if (encoder != 3) _clearArmed = false;
        Sync();
    }

    protected override void AfterChange(ParamControl control) => _clearArmed = false;

    public override void Update(double dt)
    {
        base.Update(dt);
        _blink = (_blink + dt) % 1.0;
    }

    public override void Leave()
    {
        _clearArmed = false;
        base.Leave();
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DrawLayerLine(fb, BodyTop + 4);
        bool recording = Project.Recording && Project.RecordLayer == Project.Selected;
        if (recording && _blink < 0.6) // a blinking REC light
        {
            fb.FillRect(fb.Width - 44, BodyTop + 6, 7, 7, Framebuffer.Max);
            DotFont.Draw(fb, fb.Width - 34, BodyTop + 6, "REC", Framebuffer.Max);
        }

        // Piano roll: time across (bar lines), pitch up.
        float loop = Layer.LiveBars * 4f;
        int left = 8, right = fb.Width - 8, top = BodyTop + 28, height = 100;
        int width = right - left;
        fb.Rect(left - 1, top - 1, width + 2, height + 2, 4);
        for (int beat = 1; beat < loop; beat++)
        {
            int x = left + (int)(beat / loop * width);
            byte level = (byte)(beat % 4 == 0 ? 5 : 2);
            for (int y = top; y < top + height; y += beat % 4 == 0 ? 2 : 4) fb.Set(x, y, level);
        }
        List<LiveNoteFile> notes = Layer.LiveNotes;
        int lo = 127, hi = 0;
        foreach (LiveNoteFile n in notes) { lo = Math.Min(lo, n.Note); hi = Math.Max(hi, n.Note); }
        if (notes.Count == 0) { lo = 48; hi = 72; }
        lo -= 2;
        hi += 2;
        int rowH = Math.Max(1, Math.Min(6, height / (hi - lo + 1)));
        foreach (LiveNoteFile n in notes)
        {
            int x = left + (int)(n.Start / loop * width);
            int w = Math.Max(2, (int)(n.Length / loop * width));
            int y = top + height - (n.Note - lo + 1) * height / (hi - lo + 1);
            fb.FillRect(x, y, Math.Min(w, right - x), rowH, (byte)(6 + (int)(n.Velocity * 9)));
            if (x + w > right) fb.FillRect(left, y, x + w - right, rowH, (byte)(6 + (int)(n.Velocity * 9))); // wraps past the loop end
        }
        if (Project.IsPlaying && Project.Monitor is { } m)
            fb.VLine(left + (int)(Math.Clamp(m.Position(Project.Selected), 0f, 1f) * (width - 1)), top, height, Framebuffer.Max);
        if (notes.Count == 0)
            DotFont.DrawCentered(fb, fb.Width / 2, top + height / 2 - 3, "EMPTY - CLICK REC AND PLAY THE KEYS", 7);

        DotFont.Draw(fb, 8, BodyTop + 140, recording ? "RECORDING: PLAY THE KEYS, CLICK REC TO STOP" : "REC RECORDS THE KEYS INTO THE LOOP (OVERDUB)", 6);
    }

    /// <summary>The loop's length in time, and the layer's sound.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        int top = SideBodyTop;
        fb.FillRect(0, top, fb.Width, SideBodyHeight, 0);
        DotFont.Draw(fb, 4, top + 3, "LOOP", 9);
        DotFont.Draw(fb, 60, top + 3, $"{Layer.LiveBars} BARS = {Project.Project.Seconds(Layer.LiveBars):0.0} S AT {Project.Project.Tempo:0} BPM", 11);
        DotFont.Draw(fb, 60, top + 13, $"{Layer.LiveNotes.Count} NOTES, QUANTIZE {LayerFile.LiveQuantizeNames[Layer.LiveQuantize]}", 7);
        DrawLayerWave(fb, Project.Selected, 6, top + 28, fb.Width - 12, SideBodyHeight - 32, bright: true);
    }
}
