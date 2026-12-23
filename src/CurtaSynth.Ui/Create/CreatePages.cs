using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Pages;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Create;

public static class CreateKeys
{
    public const string Track = "TRACK", Layer = "LAYER", Motion = "MOTION", Scatter = "SCATTER";
    public const string Seq = "SEQ", Wander = "WANDER", Live = "LIVE", Project = "PROJECT", ProjectName = "PROJECT NAME";
}

/// <summary>
/// The scene at a glance: all 8 layers in order, each with its rough waveform (a bed's sample
/// with its playhead, or a rolling picture of the layer's output), focus and mute.
/// LAYER selects (click: edit it), FOCUS and LEVEL (click: mute) adjust it, PLAY starts/stops.
/// The second bank is the shared buses: SPACE (reverb length), ECHO (time), FEEDBACK and the
/// MASTER level, with a meter per layer on the second screen.
/// </summary>
public sealed class TrackPage : ProjectPage
{
    private const int StatusHeight = 14, LaneHeight = 18;
    private readonly ParamControl _layer;

    private TrackPage(IEngineLink engine, ProjectSession p, ParamControl layer, ParamControl focus, ParamControl level, ParamControl play,
        ParamControl space, ParamControl echo, ParamControl feedback, ParamControl master)
        : base(engine, p, layer, focus, level, play, space, echo, feedback, master)
    {
        _layer = layer;
        Bind(layer, () => p.Selected, v => p.Select((int)v));
        Bind(focus, () => p.Layer.Focus, v => p.Layer.Focus = v);
        Bind(level, () => p.Layer.Level, v => p.Layer.Level = v);
        Bind(space, () => p.Project.SpaceDecay, v => p.Project.SpaceDecay = v);
        Bind(echo, () => p.Project.EchoDivision, v => p.Project.EchoDivision = (int)v);
        Bind(feedback, () => p.Project.EchoFeedback, v => p.Project.EchoFeedback = v);
        Bind(master, () => p.Project.Master, v => p.Project.Master = v);
    }

    public static TrackPage Create(IEngineLink engine, ProjectSession p)
    {
        var layer = ParamControl.Choice("LAYER", null, ProjectSnapshot.Layers, 0, i => ($"L{i + 1}", Trim(p.Project.Layers[i].Title)));
        var focus = ParamControl.Linear("FOCUS", null, 0, 1, 100, 5, 1, v => (Formats.Percent(v).Item1, v > 0.66f ? "NEAR" : v > 0.33f ? "MID" : "FAR"));
        var level = ParamControl.Linear("LEVEL", null, 0, 1, 100, 5, 0.8f, v => (Formats.Percent(v).Item1, p.Layer.Mute ? "MUTED" : "CLICK: MUTE"));
        var play = ParamControl.Button("PLAY", () => p.IsPlaying ? ("STOP", "PLAYING") : ("PLAY", "STOPPED"));
        return new TrackPage(engine, p, layer, focus, level, play,
            ParamControl.Exponential("SPACE", null, 0.5f, 30, 80, 4, 6, Formats.Time),
            ParamControl.Choice("ECHO", null, NoteDivisions.Names.Length, 8, i => (NoteDivisions.Names[i], "SYNC")),
            ParamControl.Linear("FEEDBACK", null, 0, 0.9f, 90, 5, 0.45f, Formats.Percent),
            ParamControl.Linear("MASTER", null, 0, 1, 100, 5, 0.8f, Formats.Percent));
    }

    public override string Title => CreateKeys.Track;

    protected override bool HasClickAction(int encoder) => encoder < Panel.EncodersPerScreen;

    protected override void OnEncoderClick(int encoder)
    {
        switch (encoder)
        {
            case 0 or 1: Navigator?.GoTo(CreateKeys.Layer); break;
            case 2:
                Project.Layer.Mute = !Project.Layer.Mute;
                Project.Changed();
                Sync();
                break;
            case 3:
                Project.TogglePlay();
                RefreshEncoder(3);
                break;
        }
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        ProjectFile p = Project.Project;
        DotFont.Draw(fb, 6, BodyTop + 2, $"{p.Name}  {Harmony.KeyName(p.Root, p.Scale)}  {p.Tempo:0} BPM", 9);
        if (Project.Notice is { } n) DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 2, n, Framebuffer.Max);
        else if (Project.IsPlaying && Project.Monitor is { } m)
        {
            double beat = m.Beat;
            int bar = (int)(beat / 4) + 1, b = (int)(beat % 4) + 1;
            DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 2, $"> {bar}.{b}", Framebuffer.Max);
        }
        else DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 2, "STOPPED", 5);

        for (int i = 0; i < ProjectSnapshot.Layers; i++)
        {
            LayerFile l = p.Layers[i];
            int y = BodyTop + StatusHeight + i * LaneHeight;
            bool selected = i == Project.Selected, off = l.Type == LayerType.Off;
            byte text = (byte)(selected ? Framebuffer.Max : off ? 4 : l.Mute ? 5 : 9);
            if (selected) fb.Rect(1, y, fb.Width - 2, LaneHeight - 1, 8);
            DotFont.Draw(fb, 5, y + 5, $"{i + 1}", text);
            DotFont.Draw(fb, 15, y + 5, Trim(l.Title, 11), text);
            if (l.Mute) DotFont.Draw(fb, 86, y + 5, "M", Framebuffer.Max);
            string kind = l.Type switch { LayerType.Sample => l.SampleMode == SampleMode.Bed ? "BED" : "SCT", LayerType.Synth => ModeCode(l.SynthMode), _ => "" };
            DotFont.Draw(fb, 94, y + 5, kind, 5);
            DrawLayerWave(fb, i, 116, y + 2, 176, LaneHeight - 5, selected && !l.Mute);

            // Focus: a short vertical bar, full = near.
            float focus = Project.IsPlaying && Project.Monitor is { } mon && !off ? mon.Focus(i) : l.Focus;
            int fh = (int)(focus * (LaneHeight - 6));
            fb.VLine(300, y + 3, LaneHeight - 6, 2);
            if (!off) fb.FillRect(298, y + 3 + (LaneHeight - 6 - fh), 5, fh, (byte)(selected ? 12 : 7));
        }
    }

    /// <summary>A meter per layer, with its fader position (LEVEL) and mute.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        fb.FillRect(0, SideBodyTop, fb.Width, SideBodyHeight, 0);
        DotFont.Draw(fb, 4, SideBodyTop + 3, "MIX", 9);
        Span<float> history = stackalloc float[LayerMonitor.History];
        int w = 30, h = SideBodyHeight - 32, y0 = SideBodyTop + 14;
        for (int i = 0; i < ProjectSnapshot.Layers; i++)
        {
            LayerFile l = Project.Project.Layers[i];
            int x = 12 + i * 38;
            fb.Rect(x, y0, w, h, 3);
            if (l.Type != LayerType.Off && Project.Monitor is { } m)
            {
                m.ReadHistory(i, history);
                float level = MathF.Min(1f, history[^1] * 1.5f);
                int lh = (int)(level * (h - 2));
                fb.FillRect(x + 1, y0 + h - 1 - lh, w - 2, lh, (byte)(l.Mute ? 3 : 9));
                int fy = y0 + h - 1 - (int)(l.Level * (h - 2));
                fb.HLine(x - 2, fy, w + 4, Framebuffer.Max); // fader position
            }
            DotFont.DrawCentered(fb, x + w / 2, y0 + h + 4, l.Mute ? $"{i + 1}M" : $"{i + 1}", (byte)(i == Project.Selected ? Framebuffer.Max : 6));
        }
    }

    public override void Update(double dt)
    {
        base.Update(dt);
        RefreshEncoder(3);
    }
}

/// <summary>
/// What the selected layer is: TYPE, SOURCE, MODE and PITCH. SOURCE browses one folder (samples)
/// or bank (patches) at a time: turn to move, click a folder to open it or ".." to go back up.
/// Landing on a sample or patch selects it straight away, so you hear it while browsing.
/// The second bank is where the layer sits: PAN, TONE (filter), and sends to the shared SPACE
/// (reverb) and ECHO buses. The second screen shows the scene from above: each layer at its
/// pan (left/right) and focus (near at the bottom).
/// </summary>
public sealed class LayerPage : ProjectPage
{
    private const int ListRows = 7;
    private readonly ParamControl _type, _source, _mode;
    private readonly SourcePicker _picker;
    private (int Version, LayerType Type) _openedFor = (-1, LayerType.Off);

    private LayerPage(IEngineLink engine, ProjectSession p, SourcePicker picker, ParamControl type, ParamControl source, ParamControl mode, ParamControl pitch,
        ParamControl pan, ParamControl tone, ParamControl space, ParamControl echo)
        : base(engine, p, type, source, mode, pitch, pan, tone, space, echo)
    {
        Bind(pan, () => p.Layer.Pan, v => p.Layer.Pan = v);
        Bind(tone, () => p.Layer.Cutoff, v => p.Layer.Cutoff = v);
        Bind(space, () => p.Layer.Space, v => p.Layer.Space = v);
        Bind(echo, () => p.Layer.Echo, v => p.Layer.Echo = v);
        _type = type;
        _source = source;
        _mode = mode;
        _picker = picker;
        Bind(type, () => (int)p.Layer.Type, v => p.Layer.Type = (LayerType)(int)v);
        Bind(mode, () => p.Layer.Type == LayerType.Synth ? (int)p.Layer.SynthMode : (int)p.Layer.SampleMode, v =>
        {
            if (p.Layer.Type == LayerType.Synth) p.Layer.SynthMode = (SynthMode)(int)v;
            else p.Layer.SampleMode = (SampleMode)(int)v;
        });
        Bind(pitch, () => p.Layer.Pitch, v => p.Layer.Pitch = v);
    }

    public static LayerPage Create(IEngineLink engine, ProjectSession p)
    {
        LayerPage? page = null;
        var picker = new SourcePicker(p.Library, p.Patches);
        var type = ParamControl.Choice("TYPE", null, ["OFF", "SAMPLE", "SYNTH"], 0);
        var source = ParamControl.Choice("SOURCE", null, 1, 0, i => page?.SourceName(i) ?? ("--", ""));
        var mode = ParamControl.Choice("MODE", null, 2, 0, i => p.Layer.Type switch
        {
            LayerType.Synth => i switch { 0 => ("SEQ", "STEPS"), 1 => ("DRONE", "HOLD ROOT"), 2 => ("WANDER", "RANDOM WALK"), _ => ("LIVE", "RECORDED") },
            LayerType.Sample => i == 0 ? ("BED", "LOOP") : ("SCATTR", "RANDOM HITS"),
            _ => ("--", ""),
        });
        var pitch = ParamControl.Linear("PITCH", null, -24, 24, 48, 1, 0, v => (v > 0 ? $"+{v:0}" : $"{v:0}", "SEMI"));
        page = new LayerPage(engine, p, picker, type, source, mode, pitch,
            ParamControl.Linear("PAN", null, -1, 1, 100, 5, 0, Formats.Pan),
            ParamControl.Exponential("TONE", null, 100, 20000, 100, 5, 20000, v => v >= 19000 ? ("OPEN", "") : Formats.Hertz(v)),
            ParamControl.Linear("SPACE", null, 0, 1, 100, 5, 0.25f, Formats.Percent),
            ParamControl.Linear("ECHO", null, 0, 1, 100, 5, 0, Formats.Percent));
        return page;
    }

    public override string Title => CreateKeys.Layer;

    /// <summary>What the SOURCE list shows (folders end in "/", sets show their note count). For tests.</summary>
    public IEnumerable<string> PickerLabels => _picker.Entries.Select(e =>
        e.Kind == SourcePicker.Kind.Folder ? e.Label + "/" : e.Files is { Count: > 1 } f ? $"{e.Label}  ({f.Count})" : e.Label);

    public int SourceIndex => _source.Index;

    private SourcePicker.Entry? Selected => _source.Index < _picker.Entries.Count ? _picker.Entries[_source.Index] : null;

    private (string, string) SourceName(int i)
    {
        if (Layer.Type == LayerType.Off) return ("--", "");
        if (i >= _picker.Entries.Count) return ("EMPTY", Trim(_picker.Location));
        SourcePicker.Entry e = _picker.Entries[i];
        return e.Kind switch
        {
            SourcePicker.Kind.Up => ("..", "CLICK: BACK"),
            SourcePicker.Kind.Folder => (Trim(e.Label, 6), "CLICK: OPEN"), // 6 big letters fit a knob cell
            _ => (Trim(e.Label, 6), e.Files is { Count: > 1 } f ? $"{f.Count} NOTES" : Trim(Path.GetFileName(_picker.Folder).ToUpperInvariant() is { Length: > 0 } d ? d : _picker.ForPatches ? "" : "SAMPLES")),
        };
    }

    protected override void BeforeSync()
    {
        _mode.SetChoiceCount(Layer.Type == LayerType.Synth ? 4 : 2); // SEQ, DRONE, WANDER, LIVE / BED, SCATTER
        // Re-open at the current source's folder only when the layer (or its type) changes,
        // so browsing into a folder isn't undone by the next knob turn.
        if (_openedFor != (Project.Version, Layer.Type))
        {
            _openedFor = (Project.Version, Layer.Type);
            int current = Layer.Type == LayerType.Off ? 0 : _picker.Open(Layer);
            _source.SetChoiceCount(Math.Max(1, _picker.Entries.Count));
            _source.SetIndex(Math.Max(0, current));
        }
        else _source.SetChoiceCount(Math.Max(1, _picker.Entries.Count));
    }

    protected override bool HasClickAction(int encoder) => encoder == 1 && Selected is { Kind: not SourcePicker.Kind.Item };

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder != 1 || Selected is not { Kind: not SourcePicker.Kind.Item } entry) return;
        int index = _picker.Enter(entry, Layer);
        _source.SetChoiceCount(Math.Max(1, _picker.Entries.Count));
        _source.SetIndex(Math.Max(0, index));
        // Opening a folder lands on its first item: select it too, so the old source stops playing.
        if (entry.Kind == SourcePicker.Kind.Folder && _source.Index != _picker.IndexOfCurrent(Layer)) AfterChange(_source);
        Sync();
    }

    protected override void AfterChange(ParamControl control)
    {
        if (control != _source || Selected is not { Kind: SourcePicker.Kind.Item } item) return;
        if (_picker.ForPatches) Project.SetPatch(item.Patch);
        else Project.SetSample(item.Key);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DrawLayerLine(fb, BodyTop + 4);
        if (Layer.Type == LayerType.Off)
        {
            DotFont.Draw(fb, 6, BodyTop + 40, "TURN TYPE TO SAMPLE OR SYNTH", 8);
            return;
        }

        // The folder being browsed, a window of entries around the selection.
        int top = BodyTop + 26;
        DotFont.Draw(fb, 6, top, Trim(_picker.Location, 50), 6);
        var entries = _picker.Entries;
        int first = Math.Clamp(_source.Index - ListRows / 2, 0, Math.Max(0, entries.Count - ListRows));
        int current = _picker.IndexOfCurrent(Layer);
        for (int row = 0; row < ListRows && first + row < entries.Count; row++)
        {
            int i = first + row, y = top + 11 + row * 11;
            SourcePicker.Entry e = entries[i];
            bool sel = i == _source.Index;
            if (sel) fb.Rect(2, y - 2, 196, 11, 8);
            string label = e.Kind switch { SourcePicker.Kind.Folder => e.Label + "/", _ => e.Label };
            if (e.Files is { Count: > 1 } f) label += $"  ({f.Count})";
            DotFont.Draw(fb, 8, y, Trim(label, 30), (byte)(sel ? Framebuffer.Max : e.Kind == SourcePicker.Kind.Item ? 8 : 6));
            if (i == current) DotFont.Draw(fb, 186, y, "<", Framebuffer.Max); // what the layer plays now
        }
        if (entries.Count == 0) DotFont.Draw(fb, 8, top + 11, "EMPTY", 5);

        // The layer's sound, to the right.
        DrawLayerWave(fb, Project.Selected, 206, top + 10, fb.Width - 212, 60, bright: true);
        string mode = Layer.Type switch
        {
            LayerType.Sample when Layer.SampleMode == SampleMode.Bed => "BED: LOOPS",
            LayerType.Sample => "SCATTER: HITS",
            LayerType.Synth when Layer.SynthMode == SynthMode.Drone => "DRONE",
            LayerType.Synth when Layer.SynthMode == SynthMode.Wander => "WANDER: WALKS",
            LayerType.Synth when Layer.SynthMode == SynthMode.Live => "LIVE: RECORDED",
            _ => "SEQ: STEPS",
        };
        DotFont.Draw(fb, 206, top + 76, mode, 6);
        if (Layer.Type == LayerType.Sample && Project.SampleOf(Layer) is { } s)
            DotFont.Draw(fb, 206, top + 88, $"{s.Seconds:0.0}S {(s.IsStereo ? "ST" : "MONO")}", 5);
    }

    /// <summary>The scene from above: the listener at the bottom centre, each layer at its pan and focus.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        fb.FillRect(0, SideBodyTop, fb.Width, SideBodyHeight, 0);
        int top = SideBodyTop + 6, bottom = SideBodyTop + SideBodyHeight - 6, left = 20, right = fb.Width - 20;
        // Listener at the bottom centre; distance rings.
        int cx = (left + right) / 2;
        for (int r = 1; r <= 3; r++)
        {
            int ry = (bottom - top) * r / 3;
            for (int a = 0; a <= 64; a++)
            {
                double t = Math.PI * a / 64;
                fb.Set(cx + (int)(Math.Cos(t) * ry * 1.8), bottom - (int)(Math.Sin(t) * ry), 4);
            }
        }
        fb.FillRect(cx - 2, bottom - 1, 5, 3, 8);
        DotFont.Draw(fb, left - 14, bottom - 4, "NEAR", 4);
        DotFont.Draw(fb, left - 14, top, "FAR", 4);

        for (int i = 0; i < ProjectSnapshot.Layers; i++)
        {
            LayerFile l = Project.Project.Layers[i];
            if (l.Type == LayerType.Off) continue;
            float focus = Project.IsPlaying && Project.Monitor is { } m ? m.Focus(i) : l.Focus;
            int x = cx + (int)(l.Pan * (right - left) / 2);
            int y = top + (int)((1 - focus) * 0 + focus * (bottom - top - 12));
            bool sel = i == Project.Selected;
            int size = 4 + (int)(focus * 6);
            if (sel) fb.Rect(x - size / 2 - 2, y - size / 2 - 2, size + 4, size + 4, Framebuffer.Max);
            fb.FillRect(x - size / 2, y - size / 2, size, size, (byte)(l.Mute ? 3 : sel ? 13 : 7));
            DotFont.Draw(fb, x + size / 2 + 3, y - 3, $"{i + 1}", (byte)(sel ? Framebuffer.Max : 6));
        }
    }
}

/// <summary>
/// Up to 4 movers per layer, each pushing one TARGET (focus, level, pan, tone, pitch, density,
/// space, echo) by DEPTH over a PERIOD. Click PERIOD to change the movement's SHAPE.
/// </summary>
public sealed class MotionPage : ProjectPage
{
    private static readonly string[] Targets = ["FOCUS", "LEVEL", "PAN", "TONE", "PITCH", "DENSTY", "SPACE", "ECHO"];
    private static readonly string[] Shapes = ["SINE", "TRI", "DRIFT", "RANDOM"];
    private readonly ParamControl _mover;
    private int _selected;

    private MotionPage(IEngineLink engine, ProjectSession p, ParamControl mover, ParamControl target, ParamControl period, ParamControl depth)
        : base(engine, p, mover, target, period, depth)
    {
        _mover = mover;
        Bind(mover, () => _selected, v => _selected = (int)v);
        Bind(target, () => (int)Mover.Target, v => Mover.Target = (MotionTarget)(int)v);
        Bind(period, () => Mover.Period, v => Mover.Period = v);
        Bind(depth, () => Mover.Depth, v => Mover.Depth = v);
    }

    private MoverFile Mover => Layer.Movers[_selected];

    public static MotionPage Create(IEngineLink engine, ProjectSession p)
    {
        MotionPage? page = null;
        var mover = ParamControl.Choice("MOVER", null, LayerSnapshot.Movers, 0, i => ($"{i + 1}", p.Layer.Movers[i].Depth == 0 ? "OFF" : Targets[(int)p.Layer.Movers[i].Target]));
        var target = ParamControl.Choice("TARGET", null, Targets, 0);
        var period = ParamControl.Exponential("PERIOD", null, 0.5f, 600, 120, 5, 30, v => (v < 10 ? $"{v:0.0}" : $"{v:0}", $"S {Shapes[(int)(page?.Mover.Shape ?? 0)]}"));
        var depth = ParamControl.Linear("DEPTH", null, -1, 1, 100, 5, 0, v => v == 0 ? ("OFF", "") : Formats.SignedPercent(v));
        page = new MotionPage(engine, p, mover, target, period, depth);
        return page;
    }

    public override string Title => CreateKeys.Motion;

    protected override bool HasClickAction(int encoder) => encoder == 2;

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder != 2) return;
        Mover.Shape = (MotionShape)(((int)Mover.Shape + 1) % Shapes.Length);
        Project.Changed();
        Sync();
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DrawLayerLine(fb, BodyTop + 4);
        double now = Environment.TickCount64 / 1000.0;
        for (int m = 0; m < LayerSnapshot.Movers; m++)
        {
            MoverFile mv = Layer.Movers[m];
            int y = BodyTop + 28 + m * 32;
            bool sel = m == _selected;
            if (sel) fb.Rect(2, y - 2, fb.Width - 4, 30, 8);
            byte text = (byte)(sel ? Framebuffer.Max : mv.Depth == 0 ? 4 : 9);
            DotFont.Draw(fb, 8, y + 4, $"{m + 1}", text);
            DotFont.Draw(fb, 20, y + 4, mv.Depth == 0 ? "OFF" : Targets[(int)mv.Target], text);
            DotFont.Draw(fb, 20, y + 14, $"{Shapes[(int)mv.Shape]} {mv.Period:0.#}S", 5);
            if (mv.Depth == 0) continue;
            // Two periods of the shape, scrolling with time; height = depth.
            int x0 = 90, w = fb.Width - 100, mid = y + 13;
            int prevY = mid;
            for (int x = 0; x < w; x++)
            {
                double phase = now / mv.Period + x * 2.0 / w;
                float v = ShapeAt(mv.Shape, phase, m) * mv.Depth;
                int py = mid - (int)(v * 12);
                if (x > 0) fb.Line(x0 + x - 1, prevY, x0 + x, py, (byte)(sel ? 12 : 7));
                prevY = py;
            }
        }
    }

    /// <summary>Approximation of the engine's shapes, for drawing.</summary>
    private static float ShapeAt(MotionShape shape, double phase, int seed)
    {
        double p = phase - Math.Floor(phase);
        long cycle = (long)Math.Floor(phase);
        float Rand(long c) => (float)(((c * 2654435761L + seed * 97) & 0xFFFF) / 32767.5 - 1);
        return shape switch
        {
            MotionShape.Sine => (float)Math.Sin(2 * Math.PI * p),
            MotionShape.Triangle => (float)(p < 0.25 ? 4 * p : p < 0.75 ? 2 - 4 * p : 4 * p - 4),
            MotionShape.Random => Rand(cycle),
            _ => Rand(cycle) + (Rand(cycle + 1) - Rand(cycle)) * (float)(0.5 - 0.5 * Math.Cos(Math.PI * p)),
        };
    }
}

/// <summary>
/// SCATTER layers: hits per minute and how much each hit varies in pitch, pan and level. PICK
/// (knob 5) chooses what each hit plays: the layer's file (ONE) or any file in its folder (FOLDER),
/// so a folder of calls (Hits/Animals/COW) never repeats the same moo.
/// </summary>
public sealed class ScatterPage : ProjectPage
{
    private ScatterPage(IEngineLink engine, ProjectSession p, ParamControl density, ParamControl pitch, ParamControl pan, ParamControl level,
        ParamControl pick)
        : base(engine, p, density, pitch, pan, level, pick, null, null, null)
    {
        Bind(pick, () => (int)p.Layer.Pick, v =>
        {
            p.Layer.Pick = (ScatterPick)(int)v;
            p.RequestVariants(p.Layer);
        });
        Bind(density, () => p.Layer.Density, v => p.Layer.Density = v);
        Bind(pitch, () => p.Layer.PitchRandom, v => p.Layer.PitchRandom = v);
        Bind(pan, () => p.Layer.PanRandom, v => p.Layer.PanRandom = v);
        Bind(level, () => p.Layer.LevelRandom, v => p.Layer.LevelRandom = v);
    }

    public static ScatterPage Create(IEngineLink engine, ProjectSession p) => new(engine, p,
        ParamControl.Exponential("DENSITY", null, 1, 600, 100, 5, 12, v => (v < 10 ? $"{v:0.0}" : $"{v:0}", "/ MIN")),
        ParamControl.Linear("PITCH RND", null, 0, 1, 100, 5, 0, v => ($"{v * 12:0.#}", "SEMI +/-")),
        ParamControl.Linear("PAN RND", null, 0, 1, 100, 5, 0.6f, Formats.Percent),
        ParamControl.Linear("LEVEL RND", null, 0, 1, 100, 5, 0.4f, Formats.Percent),
        ParamControl.Choice("PICK", null, 2, 0, i => i == 0 ? ("ONE", "THIS FILE") : ("FOLDER", "ANY FILE")));

    public override string Title => CreateKeys.Scatter;

    public override bool IsVisible => Project.Layer is { Type: LayerType.Sample, SampleMode: SampleMode.Scatter };

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DrawLayerLine(fb, BodyTop + 4);
        DrawLayerWave(fb, Project.Selected, 6, BodyTop + 30, fb.Width - 12, 100, bright: true);
        DotFont.Draw(fb, 6, BodyTop + 140, $"ABOUT {Layer.Density:0.#} HITS A MINUTE, AT RANDOM", 6);
        if (Layer.Pick == ScatterPick.Folder)
        {
            int files = Project.VariantFiles(Layer).Count;
            DotFont.Draw(fb, 6, BodyTop + 152, $"EACH HIT PICKS ONE OF {files} FILE{(files == 1 ? "" : "S")} IN THE FOLDER", 6);
        }
    }
}

/// <summary>
/// The step sequencer: up to 256 steps (16 bars of 1/16). STEP picks a step (click: on/off),
/// NOTE (or RND: a random note from the project's scale), CHORD and PROB(ability). Playing the
/// keyboard here writes the note into the selected step and moves on, so progressions can be
/// typed in. The second bank: LENGTH (click: DOUBLE, copying the pattern into the new steps),
/// RATE (step length), and the selected step's GATE (up to 100%, then ties of 2–16 steps) and
/// VEL; clicking GATE or VEL gives every step the selected one's value.
/// The grid shows four bars of 16 steps at a time (the ones around the selected step); the
/// second screen maps the whole pattern.
/// </summary>
public sealed class SeqPage : ProjectPage, INoteEntry
{
    private const int RandomNote = 128;
    private const int StepKnob = 0, LengthKnob = 4, GateKnob = 6, VelKnob = 7;
    private const int Cols = 16, Rows = 4, Window = Cols * Rows; // steps on screen at once

    /// <summary>GATE knob positions: 5%..100% of a step in 1% steps, then ties of 2..16 steps.</summary>
    private const int GatePercentTop = 95, GateSteps = GatePercentTop + (int)LayerSnapshot.MaxGate - 1;

    private readonly ParamControl _step, _gate;
    private int _selected;

    private SeqPage(IEngineLink engine, ProjectSession p, ParamControl step, ParamControl note, ParamControl chord, ParamControl prob,
        ParamControl length, ParamControl rate, ParamControl gate, ParamControl vel)
        : base(engine, p, step, note, chord, prob, length, rate, gate, vel)
    {
        _step = step;
        _gate = gate;
        Bind(length, () => p.Layer.Length, v => p.Layer.Length = (int)v);
        Bind(rate, () => p.Layer.Division, v => p.Layer.Division = (int)v);
        Bind(gate, () => Step.Gate, v => Step.Gate = v);
        Bind(vel, () => Step.Velocity, v => Step.Velocity = v);
        Bind(step, () => _selected, v => _selected = (int)v);
        Bind(note, () => Step.RandomNote ? RandomNote : Step.Note, v =>
        {
            Step.RandomNote = (int)v == RandomNote;
            if (!Step.RandomNote) Step.Note = (int)v;
            Step.On = true;
        });
        Bind(chord, () => (int)Step.Chord, v => { Step.Chord = (ChordType)(int)v; Step.On = true; });
        Bind(prob, () => Step.Probability, v => Step.Probability = v);
    }

    private StepFile Step => Layer.Steps[_selected];

    /// <summary>The selected step (for tests).</summary>
    public int Selected => _selected;

    public static SeqPage Create(IEngineLink engine, ProjectSession p)
    {
        SeqPage? page = null;
        var step = ParamControl.Choice("STEP", null, 16, 0, i => ($"{i + 1:00}", page is null ? "" : page.Layer.Steps[i].On ? "ON" : "OFF"));
        var note = ParamControl.Choice("NOTE", null, RandomNote + 1, 57, i => i == RandomNote ? ("RND", "FROM SCALE") : (NoteName(i), "NOTE"));
        var chord = ParamControl.Choice("CHORD", null, Harmony.ChordCodes, 0);
        var prob = ParamControl.Linear("PROB", null, 0, 1, 100, 5, 1, Formats.Percent);
        page = new SeqPage(engine, p, step, note, chord, prob,
            new ParamControl("LENGTH", null, LayerSnapshot.MaxSteps - 1, 4, 16, i => i + 1, v => ($"{v:0}", BarsText(v * NoteDivisions.BeatsOf(p.Layer.Division) / 4))),
            ParamControl.Choice("RATE", null, NoteDivisions.Names.Length, 12, i => (NoteDivisions.Names[i], "PER STEP")),
            new ParamControl("GATE", null, GateSteps, 5, 0.5f, GateOf, GateText),
            ParamControl.Linear("VEL", null, 0.05f, 1, 95, 5, 0.8f, Formats.Percent));
        return page;
    }

    private static float GateOf(int i) => i <= GatePercentTop ? 0.05f + i * 0.01f : i - GatePercentTop + 1;

    private static (string, string) GateText(float steps) =>
        steps <= 1.001f ? Formats.Percent(steps) : ($"{steps:0}", "STEP TIE");

    private static string BarsText(float bars) => bars switch
    {
        < 0.999f => $"{bars * 4:0.##} BEATS",
        < 1.001f => "1 BAR",
        _ => $"{bars:0.##} BARS",
    };

    private static readonly string[] ChordShort = ["", "MA", "MI", "S2", "S4", "MA7", "MI7", "7", "5", "8"]; // the dot font is uppercase only

    public static string NoteName(int note) => $"{Harmony.NoteNames[note % 12]}{note / 12 - 1}";

    public override string Title => CreateKeys.Seq;

    /// <summary>For SEQ and DRONE, and for WANDER (its steps are the notes it wanders over); LIVE has its own page.</summary>
    public override bool IsVisible => Project.Layer is { Type: LayerType.Synth, SynthMode: not SynthMode.Live };

    protected override void BeforeSync()
    {
        _step.SetChoiceCount(Layer.Length);
        _selected = Math.Min(_selected, Layer.Length - 1);
    }

    protected override bool HasClickAction(int encoder) => encoder is StepKnob or LengthKnob or GateKnob or VelKnob;

    /// <summary>GATE: fine 1% steps up to 100%, but one tie length per detent above it (a coarse turn there would skip lengths).</summary>
    protected override bool OnTurn(int encoder, int delta, bool fine)
    {
        if (encoder != GateKnob || fine) return false;
        if (Session?.BeforeChange(_gate) == false) return true;
        int at = _gate.Index, next = at + delta * _gate.CoarseStep;
        if (at > GatePercentTop || (at == GatePercentTop && delta > 0)) next = at + delta;
        else if (next > GatePercentTop) next = GatePercentTop;
        if (_gate.SetIndex(Math.Clamp(next, 0, GateSteps))) Apply(encoder, _gate);
        return true;
    }

    protected override void OnEncoderClick(int encoder)
    {
        switch (encoder)
        {
            case StepKnob: Step.On = !Step.On; break;
            case LengthKnob: Double(); break;
            case GateKnob: foreach (StepFile s in Layer.Steps) s.Gate = Step.Gate; break;
            case VelKnob: foreach (StepFile s in Layer.Steps) s.Velocity = Step.Velocity; break;
            default: return;
        }
        Project.Changed();
        Sync();
    }

    /// <summary>LENGTH click: twice as long, the new half a copy of the pattern (up to the 256-step limit).</summary>
    public void Double()
    {
        int length = Layer.Length, added = Math.Min(length, LayerSnapshot.MaxSteps - length);
        if (added <= 0) return;
        Layer.CopySteps(0, length, added);
        Layer.Length = length + added;
    }

    public void NoteEntered(int note)
    {
        Step.Note = Math.Clamp(note, 0, 127);
        Step.RandomNote = false;
        Step.On = true;
        _selected = (_selected + 1) % Layer.Length;
        Project.Changed();
        Sync();
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DrawLayerLine(fb, BodyTop + 4);
        int playing = Project.IsPlaying && Project.Monitor is { } m ? m.Step(Project.Selected) : -1;
        const int cell = 19;
        int first = _selected / Window * Window, last = Math.Min(Layer.Length, first + Window);
        if (Layer.Length > Window)
        {
            // Which four bars these are, and where the playhead is when it's elsewhere.
            string bars = $"STEPS {first + 1}-{last} OF {Layer.Length}";
            DotFont.Draw(fb, fb.Width - 8 - DotFont.Measure(bars), BodyTop + 4, bars, 9);
            if (playing >= 0 && (playing < first || playing >= last))
            {
                string at = $"PLAYING {playing + 1}";
                DotFont.Draw(fb, fb.Width - 8 - DotFont.Measure(at), BodyTop + 13, at, 6);
            }
        }
        bool labels = Layer.Length <= Cols; // one row: room to write each step's note and chord under it
        float tieEnd = TieEndBefore(first);
        for (int i = first; i < last; i++)
        {
            int x = 8 + (i % Cols) * cell, y = BodyTop + 28 + (i - first) / Cols * 22;
            StepFile s = Layer.Steps[i];
            if (labels && s.On)
            {
                string name = s.RandomNote ? "?" : Harmony.NoteNames[s.Note % 12];
                DotFont.Draw(fb, x, y + 22, name, (byte)(i == _selected ? Framebuffer.Max : 8));
                if (s.Chord != ChordType.None) DotFont.Draw(fb, x, y + 32, ChordShort[(int)s.Chord], 6);
            }
            if (s.On)
            {
                // The fill's height is the step's velocity.
                int h = 4 + (int)MathF.Round(10 * s.Velocity);
                fb.FillRect(x, y + 14 - h, cell - 4, h, (byte)(s.Chord == ChordType.None ? 7 : 10));
                if (s.Probability < 1) fb.FillRect(x + 2, y + 2, (int)((cell - 8) * s.Probability), 2, 0);
                tieEnd = i + s.Gate;
            }
            else
            {
                fb.Rect(x, y, cell - 4, 14, 4);
                if (i < tieEnd) fb.FillRect(x - 4, y + 6, cell - 2, 3, 6); // the note before still holds here
            }
            if (s.On && s.Gate > 1 && i + 1 < last && (i + 1) % Cols != 0 && !Layer.Steps[i + 1].On) fb.FillRect(x + cell - 4, y + 6, 4, 3, 6);
            if (i == _selected) fb.Rect(x - 2, y - 2, cell, 18, Framebuffer.Max);
            if (i == playing) fb.HLine(x, y + 16, cell - 4, Framebuffer.Max);
        }
        StepFile st = Step;
        string what = !st.On ? "OFF" : $"{(st.RandomNote ? "RANDOM" : NoteName(st.Note))} {(st.Chord == ChordType.None ? "" : Harmony.ChordCodes[(int)st.Chord] + " ")} {st.Probability * 100:0}%  VEL {st.Velocity * 100:0}  {(st.Gate > 1 ? $"TIE {st.Gate:0}" : $"GATE {st.Gate * 100:0}%")}";
        DotFont.Draw(fb, 8, BodyTop + 120, $"STEP {_selected + 1}: {what}", 11);
        DotFont.Draw(fb, 8, BodyTop + 136, Layer.SynthMode switch
        {
            SynthMode.Drone => "DRONE: PLAYS KEY ROOT + STEP 1 CHORD",
            SynthMode.Wander => "WANDER: THE ON STEPS ARE THE NOTES IT WALKS",
            _ => "PLAY KEYS TO ENTER NOTES STEP BY STEP",
        }, 5);
    }

    /// <summary>Where the last ON step before <paramref name="first"/> stops holding (a tie reaching into this window), as a step position.</summary>
    private float TieEndBefore(int first)
    {
        for (int i = first - 1; i >= Math.Max(0, first - (int)LayerSnapshot.MaxGate); i--)
            if (Layer.Steps[i].On) return i + Layer.Steps[i].Gate;
        return -1;
    }

    /// <summary>The pattern's length in bars and seconds; a map of every step (the grid's four bars framed); the layer's sound.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        int top = SideBodyTop;
        fb.FillRect(0, top, fb.Width, SideBodyHeight, 0);
        float beats = Layer.Length * NoteDivisions.BeatsOf(Layer.Division);
        DotFont.Draw(fb, 4, top + 3, "PATTERN", 9);
        DotFont.Draw(fb, 60, top + 3, $"{Layer.Length} STEPS = {BarsText(beats / 4)}", 11);
        DotFont.Draw(fb, 60, top + 13, $"{Project.Project.Seconds(1) * beats / 4:0.0} S AT {Project.Project.Tempo:0} BPM", 7);

        // The map: a row per 16 steps.
        int rows = (Layer.Length + Cols - 1) / Cols, mapTop = top + 26, mapHeight = SideBodyHeight - 28;
        int pitch = Math.Clamp(mapHeight / rows, 3, 10), w = 8;
        int first = _selected / Window * Window, last = Math.Min(Layer.Length, first + Window);
        int playing = Project.IsPlaying && Project.Monitor is { } m ? m.Step(Project.Selected) : -1;
        float tieEnd = -1;
        for (int i = 0; i < Layer.Length; i++)
        {
            int x = 6 + (i % Cols) * (w + 1), y = mapTop + i / Cols * pitch, h = pitch - 1;
            StepFile s = Layer.Steps[i];
            byte level = s.On ? (byte)(s.Chord == ChordType.None ? 9 : 12) : i < tieEnd ? (byte)5 : (byte)2;
            if (s.On) tieEnd = i + s.Gate;
            if (i >= first && i < last && !s.On && i >= tieEnd) level = 4; // the grid's window shows a little brighter
            if (i == playing || i == _selected) level = Framebuffer.Max;
            fb.FillRect(x, y, w, h, level);
        }
        int mapRight = 6 + Cols * (w + 1) + 6;
        DrawLayerWave(fb, Project.Selected, mapRight, top + 28, fb.Width - mapRight - 6, SideBodyHeight - 32, bright: true);
    }
}

/// <summary>
/// The project itself: FILE (NEW or a saved scene; click loads), SAVE (click: name it), TEMPO and
/// KEY. The second bank exports the scene to a WAV in Samples/Exports: BARS long, optionally
/// SEAMLESS (loops in a game) and with STEMS; EXPORT (click) renders it.
/// </summary>
public sealed class ProjectSettingsPage : ProjectPage
{
    private readonly ParamControl _file;
    private readonly TextEntryPage _name;
    private IReadOnlyList<string> _saved = [];
    private bool _armed;

    private const int ExportKnob = 7;

    private ProjectSettingsPage(IEngineLink engine, ProjectSession p, TextEntryPage name, ParamControl file, ParamControl save, ParamControl tempo, ParamControl key,
        ParamControl bars, ParamControl loop, ParamControl stems, ParamControl export)
        : base(engine, p, file, save, tempo, key, bars, loop, stems, export)
    {
        Bind(bars, () => p.Project.ExportBars, v => p.Project.ExportBars = (int)v);
        Bind(loop, () => p.Project.Seamless ? 1 : 0, v => p.Project.Seamless = v > 0);
        Bind(stems, () => p.Project.Stems ? 1 : 0, v => p.Project.Stems = v > 0);
        _file = file;
        _name = name;
        Bind(tempo, () => p.Project.Tempo, v => p.Project.Tempo = v);
        Bind(key, () => (int)p.Project.Scale * 12 + p.Project.Root, v =>
        {
            p.Project.Root = (int)v % 12;
            p.Project.Scale = (ScaleType)((int)v / 12);
        });
    }

    public static ProjectSettingsPage Create(IEngineLink engine, ProjectSession p, TextEntryPage name)
    {
        ProjectSettingsPage? page = null;
        var file = ParamControl.Choice("FILE", null, 1, 0, i => page is null ? ("", "") : i == 0 ? ("NEW", "CLICK: START")
            : (Trim(page._saved[i - 1], 6), page._armed ? "SURE? CLICK" : "CLICK: LOAD"));
        var save = ParamControl.Button("SAVE", () => (p.IsModified ? "SAVE*" : "SAVE", "CLICK: NAME"));
        var tempo = ParamControl.Linear("TEMPO", null, 40, 200, 160, 5, 90, v => ($"{v:0}", "BPM"));
        var key = ParamControl.Choice("KEY", null, 12 * Harmony.ScaleCodes.Length, 9, i => (Harmony.NoteNames[i % 12], Harmony.ScaleCodes[i / 12]));
        page = new ProjectSettingsPage(engine, p, name, file, save, tempo, key,
            new ParamControl("BARS", null, 127, 4, 16, i => i + 1, v => ($"{v:0}", $"{p.Project.Seconds((int)v):0} S")),
            ParamControl.Choice("LOOP", null, ["PLAIN", "SEAMLS"], 1),
            ParamControl.Choice("STEMS", null, ["OFF", "ON"], 0),
            ParamControl.Button("EXPORT", () => p.Export is { } job ? ($"{job.Progress * 100:0}%", "RENDERING") : ("GO", "CLICK: RENDER")));
        return page;
    }

    public override string Title => CreateKeys.Project;

    protected override void BeforeSync()
    {
        _saved = Project.SavedProjects();
        _file.SetChoiceCount(_saved.Count + 1);
    }

    protected override bool HasClickAction(int encoder) => encoder is 0 or 1 or ExportKnob;

    public override void Update(double dt)
    {
        base.Update(dt);
        RefreshEncoder(ExportKnob); // render progress
    }

    protected override void AfterChange(ParamControl control)
    {
        if (control == _file) _armed = false;
    }

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder == ExportKnob)
        {
            Project.StartExport();
            return;
        }
        if (encoder == 1)
        {
            _name.Begin(Project.Project.Name);
            Navigator?.GoTo(CreateKeys.ProjectName);
            return;
        }
        if (encoder != 0) return;
        if (Project.IsModified && !_armed)
        {
            _armed = true; // unsaved changes: a second click confirms
            RefreshEncoder(0);
            return;
        }
        _armed = false;
        if (_file.Index == 0) Project.New();
        else Project.Load(_saved[_file.Index - 1]);
        Sync();
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        ProjectFile p = Project.Project;
        DotFont.Draw(fb, 6, BodyTop + 6, p.Name + (Project.IsModified ? " *" : ""), Framebuffer.Max, 2);
        DotFont.Draw(fb, 6, BodyTop + 28, $"{Harmony.KeyName(p.Root, p.Scale)}   {p.Tempo:0} BPM", 9);
        int used = p.Layers.Count(l => l.Type != LayerType.Off);
        DotFont.Draw(fb, 6, BodyTop + 42, $"{used} OF {ProjectSnapshot.Layers} LAYERS", 7);
        for (int i = 0; i < ProjectSnapshot.Layers; i++)
            DotFont.Draw(fb, 6 + (i % 2) * 156, BodyTop + 60 + (i / 2) * 12, $"{i + 1} {Trim(p.Layers[i].Title, 20)}", (byte)(p.Layers[i].Type == LayerType.Off ? 3 : 8));
        if (_armed) DotFont.Draw(fb, 6, BodyTop + 120, "UNSAVED CHANGES: CLICK FILE AGAIN TO DISCARD", Framebuffer.Max);
        else if (Project.Notice is { } n) DotFont.Draw(fb, 6, BodyTop + 120, n, Framebuffer.Max);
        DotFont.Draw(fb, 6, BodyTop + 140, Project.Directory is null ? "NO CONTENT FOLDER: CAN'T SAVE" : "SAVED IN PROJECTS/", 4);
    }

    /// <summary>What EXPORT will write, and its progress.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        int top = SideBodyTop;
        fb.FillRect(0, top, fb.Width, SideBodyHeight, 0);
        ProjectFile p = Project.Project;
        DotFont.Draw(fb, 4, top + 3, "EXPORT", 9);
        DotFont.Draw(fb, 52, top + 3, p.Name + ".WAV", Framebuffer.Max);
        DotFont.Draw(fb, 6, top + 16, $"{p.ExportBars} BARS = {p.Seconds(p.ExportBars):0.0} S   STEREO 48K FLOAT", 9);
        DotFont.Draw(fb, 6, top + 28, p.Seamless ? "SEAMLESS: THE END FLOWS INTO THE START" : "PLAIN: STARTS FROM SILENCE", 7);
        DotFont.Draw(fb, 6, top + 39, p.Stems ? "STEMS: ONE FILE PER LAYER TOO" : "MIX ONLY", 7);
        DotFont.Draw(fb, 6, top + 51, Project.ExportDirectory is null ? "NO CONTENT FOLDER" : "INTO SAMPLES/EXPORTS (SHOWS IN LIBRARY)", 5);
        if (Project.Export is { } job)
        {
            fb.Rect(6, top + 64, fb.Width - 12, 14, 6);
            fb.FillRect(8, top + 66, (int)((fb.Width - 16) * job.Progress), 10, 12);
        }
    }
}
