using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Groove;

public static class GrooveKeys
{
    public const string Groove = "GROOVE", Trig = "TRIG", Machine = "MACHINE", Source = "SRC", Filter = "FLTR", Amp = "AMP ENV", Lfo = "LFO";
    public const string Pattern = "PATTERN", Chain = "CHAIN", Mix = "MIX BUS", File = "GROOVE FILE", Name = "GROOVE NAME";
}

/// <summary>
/// Base for GROOVE pages. A knob is bound to a track setting (which a held step locks; clicking
/// it then takes the lock off again) or to anything else. Also draws what the pages share: the
/// track line, the row of 16 steps, and the second screen (the mixer and patterns, or the held
/// step's locks).
/// </summary>
public abstract class GroovePage : ParamPage
{
    protected const int StepRowHeight = 22;
    protected const int PictureTop = BodyTop + 26, PictureHeight = BodyHeight - 26 - StepRowHeight - 8;

    private readonly Dictionary<ParamControl, (Func<float> Get, Action<float> Set)> _bindings = [];
    private readonly Dictionary<ParamControl, GrooveParam> _params = [];
    private int _version = -1;
    private ulong _held;

    protected GroovePage(IEngineLink engine, GrooveSession groove, params ParamControl?[] controls) : base(engine, controls) => G = groove;

    protected GrooveSession G { get; }

    protected void Bind(ParamControl control, Func<float> get, Action<float> set) => _bindings[control] = (get, set);

    /// <summary>Binds a knob to a track setting that steps can lock.</summary>
    protected void Bind(ParamControl control, GrooveParam param)
    {
        _params[control] = param;
        Bind(control, () => G.Get(param), v => G.Set(param, v));
    }

    protected float Value(GrooveParam param) => G.Get(param);

    protected GrooveParam? ParamAt(int encoder) => ControlAt(encoder) is { } c && _params.TryGetValue(c, out GrooveParam p) ? p : null;

    public override void Enter(IPanelFeedback panel)
    {
        Sync();
        base.Enter(panel);
    }

    protected void Sync()
    {
        _version = G.Version;
        _held = G.Held;
        BeforeSync();
        for (int i = 0; i < Panel.ParamEncoderCount; i++)
        {
            if (ControlAt(i) is { } c && _bindings.TryGetValue(c, out var b)) c.SetValue(b.Get());
            RefreshEncoder(i);
        }
    }

    protected virtual void BeforeSync() { }

    public override void Update(double dt)
    {
        if (_version != G.Version || _held != G.Held) Sync();
    }

    protected override bool OnTurn(int encoder, int delta, bool fine)
    {
        // A pad pressed since the last frame: show (and turn from) the held step's value first.
        if (_version != G.Version || _held != G.Held) Sync();
        return false;
    }

    protected override void OnParamChanged(ParamControl control)
    {
        if (_bindings.TryGetValue(control, out var b)) b.Set(control.Value);
        Sync(); // one knob may change what others show
    }

    protected override bool IsMarked(int encoder) => ParamAt(encoder) is { } p && G.IsLocked(p);

    protected override bool HasClickAction(int encoder) =>
        ParamAt(encoder) is { } p && G.HeldStep >= 0 ? G.IsLocked(p) : HasAction(encoder);

    protected sealed override void OnEncoderClick(int encoder)
    {
        if (ParamAt(encoder) is { } p && G.ClearLock(p)) return;
        Clicked(encoder);
        Sync();
    }

    /// <summary>Whether a click does something when it isn't taking a lock off.</summary>
    protected virtual bool HasAction(int encoder) => false;

    protected virtual void Clicked(int encoder) { }

    protected static string Trim(string s, int n) => s.Length > n ? s[..n] : s;

    // ---- drawing -------------------------------------------------------------------------------

    protected sealed override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        Draw(fb);
    }

    protected abstract void Draw(Framebuffer fb);

    /// <summary>"T3 HAT" with the machine, and on the right what's going on.</summary>
    protected void DrawTrackLine(Framebuffer fb)
    {
        int y = BodyTop + 4;
        DotFont.Draw(fb, 6, y, $"T{G.TrackIndex + 1}", Framebuffer.Max, 2);
        string machine = GrooveMachines.Info(G.Track.Machine).Name;
        DotFont.Draw(fb, 36, y + (G.Track.Title == machine ? 4 : 0), machine, (byte)(G.Track.Title == machine ? 11 : 7));
        if (G.Track.Title != machine) DotFont.Draw(fb, 36, y + 8, Trim(G.Track.Title, 26), 11);
        DrawState(fb, y);
        if (G.Track.Mute) DotFont.DrawRight(fb, fb.Width - 4, y + 10, "MUTED", 9);
    }

    protected void DrawState(Framebuffer fb, int y)
    {
        (string text, byte level) = G.HeldStep >= 0 ? (HeldText(), Framebuffer.Max)
            : G.Notice is { } n ? (Trim(n, 30), Framebuffer.Max)
            : G.IsLoading ? ("LOADING...", (byte)9)
            : G.Record == GrooveRecord.Live ? (G.IsPlaying ? "RECORDING LIVE" : "LIVE: PRESS PLAY", (byte)12)
            : G.IsPlaying ? ($"PATTERN {G.PatternIndex + 1}", (byte)7) : ("STOPPED", (byte)5);
        DotFont.DrawRight(fb, fb.Width - 4, y, text, level);
    }

    private string HeldText()
    {
        int count = System.Numerics.BitOperations.PopCount(G.Held);
        return count == 1 ? $"LOCK STEP {G.HeldStep + 1}" : $"LOCK {count} STEPS";
    }

    /// <summary>The selected track's 16 steps of the current bar, along the bottom of the body.</summary>
    protected void DrawStepRow(Framebuffer fb)
    {
        int y = BodyTop + BodyHeight - StepRowHeight;
        DrawSteps(fb, G.TrackIndex, 8, y, 19, 14, selected: true);
        int bars = (G.LaneLength - 1) / GrooveSnapshot.StepsPerBar + 1;
        if (bars < 2) return;
        for (int b = 0; b < bars; b++) fb.FillRect(fb.Width / 2 - bars * 6 + b * 12, y + 18, 9, 2, (byte)(b == G.Bar ? Framebuffer.Max : 4));
    }

    /// <summary>16 steps of a track: filled = trig (as tall as its velocity), a dot on top = locks, a notch = a condition, a half-lit frame = locks only.</summary>
    protected void DrawSteps(Framebuffer fb, int track, int x0, int y, int pitch, int height, bool selected)
    {
        GrooveLaneFile lane = G.Pattern.Lanes[track];
        float[] values = G.Groove.Tracks[track].Values;
        int length = G.Pattern.LengthOf(track), playing = G.Monitor?.Step(track) ?? -1, w = pitch - 3;
        bool mute = G.Groove.Tracks[track].Mute;
        for (int k = 0; k < GrooveSnapshot.StepsPerBar; k++)
        {
            int i = G.Bar * GrooveSnapshot.StepsPerBar + k, x = x0 + k * pitch;
            if (i >= length)
            {
                fb.Set(x + w / 2, y + height / 2, 3);
                continue;
            }
            GrooveStep s = lane.Steps[i];
            bool held = selected && (G.Held >> i & 1) != 0;
            fb.Rect(x, y, w, height, (byte)(held ? Framebuffer.Max : s.Locks.Count > 0 && !s.On ? 8 : k % 4 == 0 ? 5 : 3));
            if (s.On)
            {
                float Of(GrooveParam p) => s.Locks.TryGetValue(p, out float v) ? v : values[(int)p];
                int h = Math.Clamp((int)MathF.Round((height - 2) * (0.25f + 0.75f * Of(GrooveParam.Velocity))), 2, height - 2);
                fb.FillRect(x + 1, y + height - 1 - h, w - 2, h, (byte)(mute ? 4 : selected ? 12 : 8));
                if (Of(GrooveParam.Condition) > 0) fb.FillRect(x + w - 4, y + height - 4, 3, 3, 0);
                if (Of(GrooveParam.RetrigRate) > 0) for (int r = 2; r < w - 4; r += 3) fb.VLine(x + r, y + height - 4, 3, 0);
            }
            if (s.Locks.Count > 0) fb.FillRect(x + 2, y + 2, 2, 2, s.On && height > 8 ? (byte)0 : Framebuffer.Max);
            if (i == playing) fb.FillRect(x, y + height, w, 2, Framebuffer.Max);
            if (selected && i == G.Cursor && !held) fb.HLine(x + w / 2 - 2, y - 2, 5, 10);
        }
    }

    protected override void RenderSideBody(Framebuffer fb)
    {
        fb.FillRect(0, SideBodyTop, fb.Width, SideBodyHeight, 0);
        if (G.HeldStep >= 0) DrawLocks(fb);
        else
        {
            DrawMixer(fb, 6, SideBodyTop + 4);
            DrawPatterns(fb, 172, SideBodyTop + 4);
        }
    }

    private void DrawLocks(Framebuffer fb)
    {
        GrooveStep s = G.Lane.Steps[G.HeldStep];
        int top = SideBodyTop + 3;
        DotFont.Draw(fb, 6, top, $"STEP {G.HeldStep + 1}  {(s.On ? "TRIG" : s.Locks.Count > 0 ? "LOCKS ONLY" : "EMPTY")}", Framebuffer.Max);
        DotFont.DrawRight(fb, fb.Width - 6, top, s.Locks.Count == 0 ? "TURN KNOBS TO LOCK" : "CLICK A KNOB: UNLOCK", 6);
        int row = 0;
        foreach (var (param, value) in s.Locks)
        {
            if (row == 14) break;
            int x = 6 + row / 7 * 158, y = top + 14 + row % 7 * 10;
            DotFont.Draw(fb, x, y, GrooveText.Name(param, G.Track.Machine), 8);
            DotFont.Draw(fb, x + 66, y, GrooveText.Value(param, value, G.Track.Machine), 12);
            row++;
        }
    }

    private void DrawMixer(Framebuffer fb, int x0, int y)
    {
        const int h = 62;
        for (int i = 0; i < GrooveSnapshot.Tracks; i++)
        {
            GrooveTrackFile t = G.Groove.Tracks[i];
            int x = x0 + i * 19;
            bool sel = i == G.TrackIndex;
            fb.Rect(x, y, 14, h, (byte)(sel ? 7 : 3));
            int lh = (int)(MathF.Min(1f, (G.Monitor?.Level(i) ?? 0) * 1.3f) * (h - 2));
            fb.FillRect(x + 1, y + h - 1 - lh, 12, lh, (byte)(t.Mute ? 3 : 9));
            fb.HLine(x - 1, y + h - 1 - (int)(t.Values[(int)GrooveParam.Level] * (h - 2)), 16, (byte)(sel ? Framebuffer.Max : 8));
            DotFont.DrawCentered(fb, x + 7, y + h + 5, t.Mute ? "M" : $"{i + 1}", (byte)(sel ? Framebuffer.Max : 6));
        }
    }

    /// <summary>The 16 patterns: filled = has steps, framed = the one you see, blinking = next. The chain underneath.</summary>
    private void DrawPatterns(Framebuffer fb, int x0, int y)
    {
        bool blink = Environment.TickCount64 % 500 < 250;
        int chosen = G.ChosenPattern;
        for (int i = 0; i < GrooveSnapshot.Patterns; i++)
        {
            int x = x0 + i % 8 * 18, yy = y + i / 8 * 18;
            bool current = i == G.PatternIndex;
            fb.FillRect(x, yy, 15, 14, (byte)(current ? 12 : G.Groove.Patterns[i].IsEmpty ? 1 : 5));
            DotFont.DrawCentered(fb, x + 7, yy + 4, $"{i + 1}", current ? (byte)0 : (byte)8);
            if (i == chosen && !current && blink) fb.Rect(x - 1, yy - 1, 17, 16, Framebuffer.Max);
        }
        string chain = G.Groove.Chain.Count == 0 ? "NO CHAIN" : (G.Groove.ChainOn ? "CHAIN " : "CHAIN OFF ") + string.Join(" ", G.Groove.Chain.Take(8).Select(p => p + 1));
        DotFont.Draw(fb, x0, y + 40, Trim(chain, 23), (byte)(G.Groove.ChainOn ? 11 : 5));
        int fill = G.Monitor?.Fill ?? 0;
        DotFont.Draw(fb, x0, y + 52, fill == 2 ? "FILL" : fill == 1 ? "FILL NEXT" : $"{G.Groove.Tempo:0.#} BPM", fill > 0 ? Framebuffer.Max : (byte)7);
        if (G.IsPlaying && G.Monitor is { } m) DotFont.Draw(fb, x0, y + 64, $"BAR {(int)(m.Beat / 4) + 1}.{(int)(m.Beat % 4) + 1}", 9);
    }
}

/// <summary>Names and values of track settings as text, the same on knobs and in lists.</summary>
public static class GrooveText
{
    public static readonly string[] FilterTypes = ["LP12", "LP24", "BP", "HP"];
    public static readonly string[] LfoShapes = ["SINE", "TRI", "UP", "DOWN", "SQUARE", "S+H", "DRIFT"];

    public static string Name(GrooveParam p, GrooveMachine machine) => p switch
    {
        GrooveParam.Velocity => "VEL",
        GrooveParam.Gate => "LENGTH",
        GrooveParam.Condition => "COND",
        GrooveParam.RetrigRate => "RETRIG",
        GrooveParam.RetrigCount => "REPEATS",
        GrooveParam.RetrigFade => "RTG FADE",
        >= GrooveParam.Src1 and <= GrooveParam.Src6 => SourceName(p - GrooveParam.Src1, machine) ?? p.ToString(),
        GrooveParam.FilterType => "TYPE",
        GrooveParam.Cutoff => "FREQ",
        GrooveParam.Resonance => "RESO",
        GrooveParam.FilterEnv => "ENV",
        GrooveParam.FilterAttack => "ENV ATK",
        GrooveParam.FilterDecay => "ENV DEC",
        GrooveParam.RateCrush => "SRR",
        GrooveParam.AmpAttack => "ATTACK",
        GrooveParam.AmpHold => "HOLD",
        GrooveParam.AmpDecay => "DECAY",
        GrooveParam.LfoRate => "LFO RATE",
        GrooveParam.LfoDepth => "LFO DEPTH",
        GrooveParam.LfoDest => "LFO DEST",
        GrooveParam.LfoShape => "LFO SHAPE",
        GrooveParam.LfoMode => "LFO MODE",
        GrooveParam.LfoPhase => "LFO PHASE",
        _ => p.ToString().ToUpperInvariant(),
    };

    public static string? SourceName(int slot, GrooveMachine machine) => GrooveMachines.Info(machine).Source.ElementAtOrDefault(slot);

    public static string Value(GrooveParam p, float v, GrooveMachine machine)
    {
        var (value, unit) = Format(p, v, machine);
        return unit is "%" or "MS" or "S" or "KHZ" or "HZ" ? value + unit : value;
    }

    public static (string, string) Format(GrooveParam p, float v, GrooveMachine machine) => p switch
    {
        GrooveParam.Note => (Create.SeqPage.NoteName((int)v), "NOTE"),
        GrooveParam.Gate => ($"{v:0.##}", v == 1 ? "STEP" : "STEPS"),
        GrooveParam.Condition => (TrigCondition.All[Math.Clamp((int)v, 0, TrigCondition.All.Length - 1)].Name is "ALWAYS" ? ("ON", "ALWAYS")
            : (TrigCondition.All[Math.Clamp((int)v, 0, TrigCondition.All.Length - 1)].Name, "PLAYS IF")),
        GrooveParam.Micro => v == 0 ? ("0", "ON GRID") : ($"{v * 100:+0;-0}", v < 0 ? "% EARLY" : "% LATE"),
        GrooveParam.RetrigRate => (Retrigs.Names[(int)v], v == 0 ? "" : "REPEAT"),
        GrooveParam.RetrigCount => ($"{v:0}", "HITS"),
        GrooveParam.Tune => ($"{v:+0.#;-0.#;0}", "SEMI"),
        GrooveParam.Src1 when machine == GrooveMachine.Patch => (Harmony.ChordCodes[(int)v], "CHORD"),
        GrooveParam.Src3 when machine == GrooveMachine.Sample => (v >= 0.5f ? "ON" : "OFF", ""),
        GrooveParam.FilterType => (FilterTypes[(int)v], ""),
        GrooveParam.Cutoff => Formats.Hertz(v),
        GrooveParam.FilterAttack or GrooveParam.AmpAttack => v == 0 ? ("0", "MS") : Formats.Time(v),
        GrooveParam.FilterDecay => Formats.Time(v),
        GrooveParam.AmpHold => v == 0 ? ("TRIG", "LENGTH") : Formats.Time(v),
        GrooveParam.AmpDecay => v >= GrooveMachines.InfiniteDecay ? ("INF", "") : Formats.Time(v),
        GrooveParam.Bits => v >= 16 ? ("OFF", "BITS") : Formats.Bits(v),
        GrooveParam.Pan => Formats.Pan(v),
        GrooveParam.FilterEnv or GrooveParam.LfoDepth or GrooveParam.RetrigFade => Formats.SignedPercent(v),
        GrooveParam.LfoRate => Formats.Division(v),
        GrooveParam.LfoDest => (Trimmed(Name(GrooveMachines.LfoDests[(int)v], machine)), "TARGET"),
        GrooveParam.LfoShape => (LfoShapes[(int)v], ""),
        GrooveParam.LfoMode => v >= 0.5f ? ("TRIG", "RESTARTS") : ("FREE", "ON BEAT"),
        GrooveParam.LfoPhase => Formats.Degrees(v),
        _ => Formats.Percent(v),
    };

    private static string Trimmed(string s) => s.Length > 6 ? s[..6] : s; // big letters in a knob cell
}

/// <summary>One knob per track setting, with its range and text.</summary>
public static class GrooveKnobs
{
    /// <summary>LENGTH in steps: quarters up to 4, then whole steps.</summary>
    private static float GateOf(int i) => i < 16 ? (i + 1) * 0.25f : i - 11;

    public static ParamControl Create(GrooveParam p, Func<GrooveMachine> machine, GrooveMachine? only = null)
    {
        string label = GrooveText.Name(p, only ?? machine());
        (string, string) Show(float v) => GrooveText.Format(p, v, only ?? machine());
        ParamControl Pick(int count) => ParamControl.Choice(label, null, count, 0, i => Show(i));
        ParamControl Range(float min, float max, int steps, int coarse) => ParamControl.Linear(label, null, min, max, steps, coarse, min, Show);
        return p switch
        {
            GrooveParam.Note => Pick(128),
            GrooveParam.Gate => new ParamControl(label, null, 75, 1, 1, GateOf, Show),
            GrooveParam.Condition => Pick(TrigCondition.All.Length),
            GrooveParam.Micro => Range(-0.48f, 0.48f, 96, 4),
            GrooveParam.RetrigRate => Pick(Retrigs.Names.Length),
            GrooveParam.RetrigCount => new ParamControl(label, null, 15, 1, 4, i => i + 1, Show),
            GrooveParam.Tune => Range(-24, 24, 480, 10),
            GrooveParam.Src1 when only == GrooveMachine.Patch => Pick(Harmony.ChordCodes.Length),
            GrooveParam.Src3 when only == GrooveMachine.Sample => Pick(2),
            GrooveParam.FilterType => Pick(GrooveText.FilterTypes.Length),
            GrooveParam.Cutoff => ParamControl.Exponential(label, null, 20, 20000, 120, 3, 20000, Show),
            GrooveParam.FilterAttack or GrooveParam.AmpAttack => ParamControl.Exponential(label, null, 0.001f, 4, 80, 3, 0, Show, zeroAtStart: true),
            GrooveParam.FilterDecay => ParamControl.Exponential(label, null, 0.005f, 8, 80, 3, 0.2f, Show),
            GrooveParam.AmpHold => ParamControl.Exponential(label, null, 0.005f, 8, 80, 3, 0, Show, zeroAtStart: true),
            GrooveParam.AmpDecay => ParamControl.Exponential(label, null, 0.005f, GrooveMachines.InfiniteDecay, 80, 3, 10, Show),
            GrooveParam.Bits => Range(1, 16, 30, 2),
            GrooveParam.RetrigFade or GrooveParam.FilterEnv or GrooveParam.Pan or GrooveParam.LfoDepth => Range(-1, 1, 200, 10),
            GrooveParam.LfoRate => Pick(NoteDivisions.Names.Length),
            GrooveParam.LfoDest => Pick(GrooveMachines.LfoDests.Length),
            GrooveParam.LfoShape => Pick(GrooveText.LfoShapes.Length),
            GrooveParam.LfoMode => Pick(2),
            _ => Range(0, 1, 100, 4),
        };
    }
}
