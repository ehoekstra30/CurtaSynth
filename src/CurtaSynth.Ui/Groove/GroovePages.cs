using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Create;
using CurtaSynth.Ui.Pages;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Groove;

/// <summary>
/// The groove at a glance: every track's steps in the current bar. TRACK selects (click: hear
/// it), STEP moves the cursor (click: trig on/off), LEVEL (click: mute), PATTERN selects, or
/// queues while playing. Second bank: TEMPO, SWING, FILL (click: for the next time round) and
/// LOCK (click: hold the step, so every knob locks it, until clicked again).
/// </summary>
public sealed class GrooveMainPage : GroovePage
{
    private const int LanesTop = BodyTop + 14, LaneHeight = 17;

    private GrooveMainPage(IEngineLink engine, GrooveSession g, ParamControl track, ParamControl step, ParamControl level, ParamControl pattern,
        ParamControl tempo, ParamControl swing, ParamControl fill, ParamControl latch)
        : base(engine, g, track, step, level, pattern, tempo, swing, fill, latch)
    {
        _step = step;
        Bind(track, () => g.TrackIndex, v => g.SelectTrack((int)v));
        Bind(step, () => g.Cursor, v => g.SelectStep((int)v));
        Bind(level, GrooveParam.Level);
        Bind(pattern, () => g.ChosenPattern, v => g.SelectPattern((int)v));
        Bind(tempo, () => g.Groove.Tempo, v => { g.Groove.Tempo = v; g.Changed(pattern: false); });
        Bind(swing, () => g.Groove.Swing, v => { g.Groove.Swing = v; g.Changed(pattern: false); });
    }

    private readonly ParamControl _step;

    public static GrooveMainPage Create(IEngineLink engine, GrooveSession g) => new(engine, g,
        ParamControl.Choice("TRACK", null, GrooveSnapshot.Tracks, 0, i => ($"T{i + 1}", Trim(g.Groove.Tracks[i].Title, 12))),
        ParamControl.Choice("STEP", null, GrooveSnapshot.StepsPerBar, 0, i => ($"{i + 1:00}", g.Lane.Steps[i] is { IsBlank: false } s ? s.On ? "TRIG" : "LOCKS" : "OFF")),
        ParamControl.Linear("LEVEL", null, 0, 1, 100, 4, 0.75f, v => (Formats.Percent(v).Item1, g.Track.Mute ? "MUTED" : "CLICK: MUTE")),
        ParamControl.Choice("PATTERN", null, GrooveSnapshot.Patterns, 0, i => ($"P{i + 1}", i != g.PatternIndex ? "NEXT" : g.Pattern.IsEmpty ? "EMPTY" : "")),
        ParamControl.Linear("TEMPO", null, 30, 300, 2700, 10, 120, v => ($"{v:0.#}", "BPM")),
        ParamControl.Linear("SWING", null, 0.5f, 0.75f, 25, 1, 0.5f, v => ($"{v * 100:0}", v <= 0.5f ? "STRAIGHT" : "%")),
        ParamControl.Button("FILL", () => (g.Monitor?.Fill ?? 0) switch { 2 => ("FILL", "PLAYING"), 1 => ("NEXT", "CUED"), _ => ("CUE", "CLICK") }),
        ParamControl.Button("LOCK", () => g.Latched != 0 ? ("HELD", "CLICK: LET GO") : ("STEP", "CLICK: HOLD")));

    public override string Title => GrooveKeys.Groove;

    protected override void BeforeSync() => _step.SetChoiceCount(G.LaneLength);

    protected override bool HasAction(int encoder) => encoder is 0 or 1 or 2 or 6 or 7;

    protected override void Clicked(int encoder)
    {
        switch (encoder)
        {
            case 0: G.Audition(); break;
            case 1: G.ToggleStep(G.Cursor); break;
            case 2: G.ToggleMute(G.TrackIndex); break;
            case 6: G.CueFill(); break;
            case 7: G.ToggleLatch(G.Latched != 0 ? G.HeldStep : G.Cursor); break;
        }
    }

    protected override void Draw(Framebuffer fb)
    {
        GrooveFile g = G.Groove;
        DotFont.Draw(fb, 6, BodyTop + 2, $"{g.Name}{(G.IsModified ? " *" : "")}", 9);
        DrawState(fb, BodyTop + 2);
        for (int i = 0; i < GrooveSnapshot.Tracks; i++)
        {
            int y = LanesTop + i * LaneHeight;
            bool sel = i == G.TrackIndex;
            bool mute = g.Tracks[i].Mute;
            if (sel) fb.Rect(1, y - 2, 52, LaneHeight - 1, 8);
            DotFont.Draw(fb, 5, y + 3, $"{i + 1}", (byte)(sel ? Framebuffer.Max : 6));
            DotFont.Draw(fb, 15, y + 3, mute ? "MUTE" : G.ShortName(i), (byte)(sel ? Framebuffer.Max : mute ? 4 : 9));
            DrawSteps(fb, i, 58, y, 16, 12, sel);
        }
        int bars = (G.LaneLength - 1) / GrooveSnapshot.StepsPerBar + 1;
        DotFont.Draw(fb, 5, BodyTop + BodyHeight - 8, $"BAR {G.Bar + 1}/{bars}", 6);
        DotFont.DrawRight(fb, fb.Width - 5, BodyTop + BodyHeight - 8, G.Record == GrooveRecord.Grid ? "HOLD A TRIG AND TURN A KNOB TO LOCK IT" : "PADS 1-8 PLAY, 9-16 MUTE", 5);
    }
}

/// <summary>What a trig plays and when: for the whole track, or for the held step.</summary>
public sealed class GrooveTrigPage : GroovePage
{
    private static readonly GrooveParam[] Params = [GrooveParam.Note, GrooveParam.Velocity, GrooveParam.Gate, GrooveParam.Condition,
        GrooveParam.Micro, GrooveParam.RetrigRate, GrooveParam.RetrigCount, GrooveParam.RetrigFade];

    private GrooveTrigPage(IEngineLink engine, GrooveSession g, ParamControl[] controls) : base(engine, g, controls)
    {
        for (int i = 0; i < controls.Length; i++) Bind(controls[i], Params[i]);
    }

    public static GrooveTrigPage Create(IEngineLink engine, GrooveSession g) => new(engine, g, [.. Params.Select(p => GrooveKnobs.Create(p, () => g.Track.Machine))]);

    public override string Title => GrooveKeys.Trig;

    /// <summary>The bar as notes: each trig at its pitch and time, as long as it holds, as bright as its velocity.</summary>
    protected override void Draw(Framebuffer fb)
    {
        DrawTrackLine(fb);
        DrawStepRow(fb);
        const int x0 = 8, pitch = 19;
        int first = G.Bar * GrooveSnapshot.StepsPerBar, last = Math.Min(G.LaneLength, first + GrooveSnapshot.StepsPerBar);
        for (int k = 0; k <= GrooveSnapshot.StepsPerBar; k++)
            for (int y = PictureTop; y < PictureTop + PictureHeight; y += k % 4 == 0 ? 3 : 8) fb.Set(x0 + k * pitch, y, 3);

        float[] values = G.Track.Values;
        float Of(GrooveStep s, GrooveParam p) => s.Locks.TryGetValue(p, out float v) ? v : values[(int)p];
        int low = 127, high = 0;
        for (int i = first; i < last; i++)
        {
            if (!G.Lane.Steps[i].On) continue;
            int n = (int)Of(G.Lane.Steps[i], GrooveParam.Note);
            low = Math.Min(low, n);
            high = Math.Max(high, n);
        }
        int middle = (low + high) / 2, span = Math.Max(12, high - low + 4);
        for (int i = first; i < last; i++)
        {
            GrooveStep s = G.Lane.Steps[i];
            if (!s.On) continue;
            int n = (int)Of(s, GrooveParam.Note);
            float at = i - first + Of(s, GrooveParam.Micro) + ((i & 1) == 1 ? (G.Groove.Swing - 0.5f) * 2 : 0);
            int x = x0 + (int)(at * pitch), y = PictureTop + PictureHeight / 2 - 4 + (middle - n) * (PictureHeight - 24) / span;
            int w = Math.Min((int)(Of(s, GrooveParam.Gate) * pitch) - 1, fb.Width - 4 - x);
            byte level = (byte)(4 + 11 * Of(s, GrooveParam.Velocity));
            int repeat = (int)Of(s, GrooveParam.RetrigRate);
            if (repeat > 0)
            {
                int hits = (int)Of(s, GrooveParam.RetrigCount);
                float gap = Retrigs.Beats[repeat] * 4 * pitch;
                for (int h = 0; h < hits && x + h * gap < fb.Width - 6; h++) fb.FillRect(x + (int)(h * gap), y, Math.Max(2, (int)gap - 1), 5, level);
            }
            else fb.FillRect(x, y, Math.Max(3, w), 5, level);
            DotFont.Draw(fb, x, y - 9, SeqPage.NoteName(n), 6);
            TrigCondition c = TrigCondition.All[(int)Of(s, GrooveParam.Condition)];
            if (c.Kind != TrigConditionKind.Always) DotFont.Draw(fb, x, y + 8, c.Name, 9);
        }
        if (low > high) DotFont.DrawCentered(fb, fb.Width / 2, PictureTop + PictureHeight / 2 - 4, "NO TRIGS IN THIS BAR", 5);
    }
}

/// <summary>
/// What makes the track's sound: MACHINE, and for SAMPLE and PATCH the SOURCE, browsed as on
/// CREATE's LAYER page. KIT (click twice) replaces all 8 sounds; patterns stay as they are.
/// </summary>
public sealed class GrooveMachinePage : GroovePage
{
    private const int ListRows = 8;
    private static readonly string[] About =
    [
        "SINE WITH A PITCH DROP, CLICK AND DRIVE", "DRUM HEAD TONES AND SNARE NOISE", "NOISE IN THREE QUICK BURSTS", "SIX CLASHING SQUARES AND NOISE",
        "FM: TOMS, BLOCKS, BELLS, METAL", "BASS AND LEAD SYNTH, WITH GLIDE", "ANY FILE IN YOUR LIBRARY", "ANY SYNTH PATCH, WITH CHORDS",
    ];

    private readonly ParamControl _source, _kit;
    private readonly SourcePicker _picker;
    private (int Track, GrooveMachine Machine, GrooveTrackFile? File) _openedFor;
    private bool _armed;

    private GrooveMachinePage(IEngineLink engine, GrooveSession g, ParamControl track, ParamControl machine, ParamControl source, ParamControl kit)
        : base(engine, g, track, machine, source, kit)
    {
        _source = source;
        _kit = kit;
        _picker = new SourcePicker(g.Library, g.Patches);
        Bind(track, () => g.TrackIndex, v => g.SelectTrack((int)v));
        Bind(machine, () => (int)g.Track.Machine, v => g.SetMachine((GrooveMachine)(int)v));
    }

    public static GrooveMachinePage Create(IEngineLink engine, GrooveSession g)
    {
        GrooveMachinePage? page = null;
        return page = new GrooveMachinePage(engine, g,
            ParamControl.Choice("TRACK", null, GrooveSnapshot.Tracks, 0, i => ($"T{i + 1}", "CLICK: HEAR")),
            ParamControl.Choice("MACHINE", null, [.. GrooveMachines.All.Select(m => m.Name)], 0),
            ParamControl.Choice("SOURCE", null, 1, 0, i => page?.SourceName(i) ?? ("--", "")),
            ParamControl.Choice("KIT", null, GrooveKits.Names.Length, 0, i => (GrooveKits.Names[i], page is { _armed: true } ? "SURE? CLICK" : "CLICK: LOAD")));
    }

    public override string Title => GrooveKeys.Machine;

    /// <summary>The source list, for tests.</summary>
    public IEnumerable<string> SourceLabels => _picker.Entries.Select(e => e.Label);

    private bool HasSource => G.Track.Machine is GrooveMachine.Sample or GrooveMachine.Patch;

    /// <summary>The track's source in the form the picker knows from CREATE.</summary>
    private LayerFile Current => new()
    {
        Type = G.Track.Machine == GrooveMachine.Patch ? LayerType.Synth : LayerType.Sample, Sample = G.Track.Sample, PatchName = G.Track.PatchName,
    };

    private SourcePicker.Entry? Selected => HasSource && _source.Index < _picker.Entries.Count ? _picker.Entries[_source.Index] : null;

    private (string, string) SourceName(int i)
    {
        if (!HasSource) return ("--", "SAMPLE/PATCH");
        if (i >= _picker.Entries.Count) return ("EMPTY", "");
        SourcePicker.Entry e = _picker.Entries[i];
        return (e.Kind == SourcePicker.Kind.Up ? ".." : Trim(e.Label, 6),
            e.Kind switch { SourcePicker.Kind.Up => "CLICK: BACK", SourcePicker.Kind.Folder => "CLICK: OPEN", _ => "CLICK: HEAR" });
    }

    protected override void BeforeSync()
    {
        if (HasSource && _openedFor != (G.TrackIndex, G.Track.Machine, G.Track))
        {
            int current = _picker.Open(Current);
            _source.SetChoiceCount(Math.Max(1, _picker.Entries.Count));
            _source.SetIndex(Math.Max(0, current));
        }
        _openedFor = (G.TrackIndex, G.Track.Machine, G.Track);
        if (!HasSource) _source.SetChoiceCount(1);
    }

    protected override void OnParamChanged(ParamControl control)
    {
        if (control != _kit) _armed = false;
        if (control == _source) UseSelected();
        base.OnParamChanged(control);
    }

    private void UseSelected()
    {
        if (Selected is not { Kind: SourcePicker.Kind.Item } item) return;
        if (_picker.ForPatches) G.SetPatch(item.Patch!);
        else G.SetSample(item.Key);
    }

    public override void Leave() => _armed = false;

    protected override bool HasAction(int encoder) => encoder is 0 or 3 || (encoder == 2 && HasSource);

    protected override void Clicked(int encoder)
    {
        switch (encoder)
        {
            case 0: G.Audition(); break;
            case 2 when Selected is { Kind: SourcePicker.Kind.Item }: G.Audition(); break;
            case 2 when Selected is { } folder:
                int index = _picker.Enter(folder, Current);
                _source.SetChoiceCount(Math.Max(1, _picker.Entries.Count));
                _source.SetIndex(Math.Max(0, index));
                if (folder.Kind == SourcePicker.Kind.Folder && _source.Index != _picker.IndexOfCurrent(Current)) UseSelected(); // lands on the first item
                break;
            case 3 when !_armed: _armed = true; return;
            case 3: G.ApplyKit(_kit.Index); break;
        }
        _armed = false;
    }

    protected override void Draw(Framebuffer fb)
    {
        DrawTrackLine(fb);
        int top = BodyTop + 30;
        if (_armed) DotFont.Draw(fb, 6, BodyTop + BodyHeight - 10, $"REPLACE ALL 8 SOUNDS WITH THE {GrooveKits.Names[_kit.Index]} KIT?", Framebuffer.Max);
        if (!HasSource)
        {
            for (int i = 0; i < GrooveMachines.All.Length; i++)
            {
                bool sel = i == (int)G.Track.Machine;
                int y = top + i * 14;
                if (sel) fb.Rect(2, y - 3, fb.Width - 4, 13, 8);
                DotFont.Draw(fb, 8, y, GrooveMachines.All[i].Name, (byte)(sel ? Framebuffer.Max : 8));
                DotFont.Draw(fb, 60, y, About[i], (byte)(sel ? 10 : 4));
            }
            return;
        }
        DotFont.Draw(fb, 6, top, Trim(_picker.Location, 50), 6);
        var entries = _picker.Entries;
        int first = Math.Clamp(_source.Index - ListRows / 2, 0, Math.Max(0, entries.Count - ListRows)), current = _picker.IndexOfCurrent(Current);
        for (int row = 0; row < ListRows && first + row < entries.Count; row++)
        {
            int i = first + row, y = top + 13 + row * 12;
            SourcePicker.Entry e = entries[i];
            bool sel = i == _source.Index;
            if (sel) fb.Rect(2, y - 3, 220, 13, 8);
            DotFont.Draw(fb, 8, y, Trim(e.Kind == SourcePicker.Kind.Folder ? e.Label + "/" : e.Label, 33), (byte)(sel ? Framebuffer.Max : e.Kind == SourcePicker.Kind.Item ? 8 : 6));
            if (i == current) DotFont.Draw(fb, 212, y, "<", Framebuffer.Max);
        }
        if (entries.Count == 0) DotFont.Draw(fb, 8, top + 13, "EMPTY", 5);
        if (G.SampleOf(G.Track) is { } s)
        {
            GroovePictures.Wave(fb, s.Overview, 230, top + 14, fb.Width - 236, 60, 9);
            DotFont.Draw(fb, 230, top + 80, $"{s.Seconds:0.00}S", 6);
        }
    }
}

/// <summary>The machine's own settings, with a drawing of the sound they make. The knobs' meaning follows the machine.</summary>
public sealed class GrooveSourcePage : GroovePage
{
    private readonly ParamControl?[][] _knobs;
    private readonly ParamControl _tune;

    public GrooveSourcePage(IEngineLink engine, GrooveSession g) : base(engine, g, null, null, null, null, null, null, null, null)
    {
        GrooveMachine Machine() => g.Track.Machine;
        Bind(_tune = GrooveKnobs.Create(GrooveParam.Tune, Machine), GrooveParam.Tune);
        ParamControl level = GrooveKnobs.Create(GrooveParam.Level, Machine);
        Bind(level, GrooveParam.Level);
        _knobs = [.. Enum.GetValues<GrooveMachine>().Select(m =>
        {
            var knobs = new ParamControl?[Panel.ParamEncoderCount];
            knobs[0] = _tune;
            knobs[^1] = level;
            for (int i = 0; i < GrooveMachines.Info(m).Source.Length; i++)
            {
                GrooveParam p = GrooveParam.Src1 + i;
                Bind(knobs[i + 1] = GrooveKnobs.Create(p, Machine, m), p);
            }
            return knobs;
        })];
    }

    public override string Title => GrooveKeys.Source;

    protected override void BeforeSync()
    {
        ParamControl?[] knobs = _knobs[(int)G.Track.Machine];
        for (int i = 0; i < knobs.Length; i++) if (ControlAt(i) != knobs[i]) SetControl(i, knobs[i]);
    }

    protected override void Draw(Framebuffer fb)
    {
        DrawTrackLine(fb);
        DrawStepRow(fb);
        const int x = 8;
        int w = fb.Width - 16;
        if (G.Track.Machine == GrooveMachine.Sample)
        {
            if (G.SampleOf(G.Track) is not { } s)
            {
                DotFont.DrawCentered(fb, fb.Width / 2, PictureTop + PictureHeight / 2, G.Track.Sample is null ? "PICK A SAMPLE ON THE MACHINE PAGE" : G.IsLoading ? "LOADING..." : "SAMPLE MISSING", 7);
                return;
            }
            GroovePictures.Wave(fb, s.Overview, x, PictureTop, w, PictureHeight, 5, Value(GrooveParam.Src1), Value(GrooveParam.Src2));
            return;
        }
        if (G.Track.Machine == GrooveMachine.Patch)
        {
            DotFont.DrawCentered(fb, fb.Width / 2, PictureTop + 30, G.Track.Title, 12, 2);
            DotFont.DrawCentered(fb, fb.Width / 2, PictureTop + 54, "EDIT PATCHES IN SYNTH, PICK ONE ON MACHINE", 5);
            return;
        }
        GroovePictures.Machine(fb, G.Track.Machine, p => Value(p), x, PictureTop, w, PictureHeight);
    }
}

/// <summary>The track's filter with its own attack/decay envelope, then BITS and sample-rate reduction.</summary>
public sealed class GrooveFilterPage : GroovePage
{
    private static readonly GrooveParam[] Params = [GrooveParam.FilterType, GrooveParam.Cutoff, GrooveParam.Resonance, GrooveParam.FilterEnv,
        GrooveParam.FilterAttack, GrooveParam.FilterDecay, GrooveParam.Bits, GrooveParam.RateCrush];

    private GrooveFilterPage(IEngineLink engine, GrooveSession g, ParamControl[] controls) : base(engine, g, controls)
    {
        for (int i = 0; i < controls.Length; i++) Bind(controls[i], Params[i]);
    }

    public static GrooveFilterPage Create(IEngineLink engine, GrooveSession g) => new(engine, g, [.. Params.Select(p => GrooveKnobs.Create(p, () => g.Track.Machine))]);

    public override string Title => GrooveKeys.Filter;

    protected override void Draw(Framebuffer fb)
    {
        DrawTrackLine(fb);
        DrawStepRow(fb);
        float cutoff = Value(GrooveParam.Cutoff), env = Value(GrooveParam.FilterEnv);
        for (int x = 8; x < fb.Width - 8; x += 4) fb.Set(x, PictureTop + PictureHeight / 3, 3); // 0 dB
        if (env != 0) Curve(MathF.Min(22000, cutoff * MathF.Pow(2, env * 6)), 5); // where the envelope takes it
        Curve(cutoff, 13);

        void Curve(float hz, byte level)
        {
            float k = 1.414f - 1.39f * 0.95f * Value(GrooveParam.Resonance);
            var type = (GrooveFilter)(int)Value(GrooveParam.FilterType);
            int previous = -1;
            for (int x = 8; x < fb.Width - 8; x++)
            {
                float f = 20f * MathF.Pow(1000f, (x - 8f) / (fb.Width - 17)), w = f / hz, w2 = w * w;
                float den = MathF.Sqrt((1 - w2) * (1 - w2) + k * k * w2), gain = type switch
                {
                    GrooveFilter.BandPass => w / den,
                    GrooveFilter.HighPass => w2 / den,
                    GrooveFilter.LowPass24 => 1 / (den * den),
                    _ => 1 / den,
                };
                float db = 20 * MathF.Log10(MathF.Max(gain, 1e-5f));
                int y = Math.Clamp(PictureTop + PictureHeight / 3 - (int)(db * 1.2f), PictureTop, PictureTop + PictureHeight - 1);
                if (previous >= 0) fb.Line(x - 1, previous, x, y, level);
                previous = y;
            }
        }
    }
}

/// <summary>The track's amp envelope (attack, hold, decay), overdrive, level, pan and sends.</summary>
public sealed class GrooveAmpPage : GroovePage
{
    private static readonly GrooveParam[] Params = [GrooveParam.AmpAttack, GrooveParam.AmpHold, GrooveParam.AmpDecay, GrooveParam.Drive,
        GrooveParam.Level, GrooveParam.Pan, GrooveParam.Echo, GrooveParam.Space];

    private GrooveAmpPage(IEngineLink engine, GrooveSession g, ParamControl[] controls) : base(engine, g, controls)
    {
        for (int i = 0; i < controls.Length; i++) Bind(controls[i], Params[i]);
    }

    public static GrooveAmpPage Create(IEngineLink engine, GrooveSession g) => new(engine, g, [.. Params.Select(p => GrooveKnobs.Create(p, () => g.Track.Machine))]);

    public override string Title => GrooveKeys.Amp;

    protected override void Draw(Framebuffer fb)
    {
        DrawTrackLine(fb);
        DrawStepRow(fb);
        if (G.Track.Machine == GrooveMachine.Patch)
        {
            DotFont.DrawCentered(fb, fb.Width / 2, PictureTop + 36, "A PATCH BRINGS ITS OWN ENVELOPE", 7);
            return;
        }
        double step = 15.0 / G.Groove.Tempo;
        float attack = Value(GrooveParam.AmpAttack), hold = Value(GrooveParam.AmpHold), decay = Value(GrooveParam.AmpDecay);
        if (hold == 0) hold = (float)(Value(GrooveParam.Gate) * step);
        bool endless = decay >= GrooveMachines.InfiniteDecay;
        // The picture covers one beat, or more when the envelope is longer.
        float seconds = MathF.Max((float)step * 4, attack + hold + (endless ? 0 : decay * 0.8f));
        int x0 = 8, w = fb.Width - 16, bottom = PictureTop + PictureHeight - 2, height = PictureHeight - 8, previous = bottom;
        for (double t = 0; t < seconds; t += step) fb.VLine(x0 + (int)(t / seconds * w), bottom, 3, 5); // sixteenths
        for (int x = 0; x < w; x++)
        {
            float t = x / (float)w * seconds;
            float v = t < attack ? t / attack : t < attack + hold || endless ? 1f : MathF.Exp(-5f * (t - attack - hold) / decay);
            int y = bottom - (int)(v * height);
            fb.VLine(x0 + x, y, bottom - y, 3);
            if (x > 0) fb.Line(x0 + x - 1, previous, x0 + x, y, 13);
            previous = y;
        }
    }
}

/// <summary>One LFO per track, locked to the tempo, pushing any of the track's sound settings.</summary>
public sealed class GrooveLfoPage : GroovePage
{
    private static readonly GrooveParam[] Params = [GrooveParam.LfoDest, GrooveParam.LfoDepth, GrooveParam.LfoRate, GrooveParam.LfoShape,
        GrooveParam.LfoMode, GrooveParam.LfoPhase];

    private GrooveLfoPage(IEngineLink engine, GrooveSession g, ParamControl[] controls) : base(engine, g, [.. controls, null, null])
    {
        for (int i = 0; i < controls.Length; i++)
        {
            Bind(controls[i], Params[i]);
            OverrideLabel(i, GrooveText.Name(Params[i], g.Track.Machine).Replace("LFO ", ""));
        }
    }

    public static GrooveLfoPage Create(IEngineLink engine, GrooveSession g) => new(engine, g, [.. Params.Select(p => GrooveKnobs.Create(p, () => g.Track.Machine))]);

    public override string Title => GrooveKeys.Lfo;

    protected override void Draw(Framebuffer fb)
    {
        DrawTrackLine(fb);
        DrawStepRow(fb);
        int mid = PictureTop + PictureHeight / 2, half = PictureHeight / 2 - 4, w = fb.Width - 16, previous = mid;
        float depth = Value(GrooveParam.LfoDepth), cycle = NoteDivisions.BeatsOf((int)Value(GrooveParam.LfoRate)), phase = Value(GrooveParam.LfoPhase);
        var shape = (LfoShape)(int)Value(GrooveParam.LfoShape);
        float beats = MathF.Max(4, cycle * 2);                       // one bar, or two cycles of a slow one
        for (int b = 0; b <= beats; b++) for (int y = mid - half; y < mid + half; y += 6) fb.Set(8 + (int)(b / beats * (w - 1)), y, 3);
        for (int x = 0; x < w; x += 3) fb.Set(8 + x, mid, 4);
        for (int x = 0; x < w; x++)
        {
            int y = mid - (int)(GroovePictures.Lfo(shape, x / (float)w * beats / cycle + phase) * depth * half);
            if (x > 0) fb.Line(7 + x, previous, 8 + x, y, 13);
            previous = y;
        }
        if (depth == 0) DotFont.DrawCentered(fb, fb.Width / 2, mid - 16, "TURN DEPTH UP", 6);
    }
}

/// <summary>
/// The pattern: which, how long (click: double it, copying the steps), and the selected track's
/// own LENGTH and SPEED against it. Second bank: what to COPY (turn) and doing it (click),
/// PASTE, CLEAR and UNDO.
/// </summary>
public sealed class GroovePatternPage : GroovePage
{
    private static readonly string[] Scopes = ["PATTRN", "TRACK", "STEP"];

    private GroovePatternPage(IEngineLink engine, GrooveSession g, ParamControl pattern, ParamControl length, ParamControl trackLength, ParamControl speed,
        ParamControl copy, ParamControl paste, ParamControl clear, ParamControl undo)
        : base(engine, g, pattern, length, trackLength, speed, copy, paste, clear, undo)
    {
        Bind(pattern, () => g.ChosenPattern, v => g.SelectPattern((int)v));
        Bind(length, () => g.Pattern.Length, v => { g.Pattern.Length = (int)v; g.LengthChanged(); });
        Bind(trackLength, () => g.Lane.Length, v => { g.Lane.Length = (int)v; g.LengthChanged(); });
        Bind(speed, () => g.Lane.Speed, v => { g.Lane.Speed = (int)v; g.Changed(); });
        Bind(copy, () => (int)g.Scope, v => g.Scope = (GrooveScope)(int)v);
    }

    public static GroovePatternPage Create(IEngineLink engine, GrooveSession g) => new(engine, g,
        ParamControl.Choice("PATTERN", null, GrooveSnapshot.Patterns, 0, i => ($"P{i + 1}", i != g.PatternIndex ? "NEXT" : g.Pattern.IsEmpty ? "EMPTY" : "")),
        new ParamControl("LENGTH", null, GrooveSnapshot.MaxSteps - 1, 1, 16, i => i + 1, v => ($"{v:0}", v > 32 ? "STEPS" : "CLICK: DOUBLE")),
        ParamControl.Choice("TRK LEN", null, GrooveSnapshot.MaxSteps + 1, 0, i => i == 0 ? ("PATTRN", $"T{g.TrackIndex + 1} FOLLOWS") : ($"{i}", $"T{g.TrackIndex + 1} ALONE")),
        ParamControl.Choice("SPEED", null, LaneSpeeds.Names.Length, LaneSpeeds.Normal, i => (LaneSpeeds.Names[i], $"T{g.TrackIndex + 1}")),
        ParamControl.Choice("COPY", null, Scopes.Length, 0, i => (Scopes[i], "CLICK: COPY")),
        ParamControl.Button("PASTE", () => (g.CanPaste ? "PASTE" : "--", g.CanPaste ? Scopes[(int)g.Scope] : "EMPTY")),
        ParamControl.Button("CLEAR", () => ("CLEAR", Scopes[(int)g.Scope])),
        ParamControl.Button("UNDO", () => (g.CanUndo ? "UNDO" : "--", "")));

    public override string Title => GrooveKeys.Pattern;

    protected override bool HasAction(int encoder) => encoder is 1 or 4 or 5 or 6 or 7;

    protected override void Clicked(int encoder)
    {
        switch (encoder)
        {
            case 1: G.DoublePattern(); break;
            case 4: G.Copy(); break;
            case 5: G.Paste(); break;
            case 6: G.Clear(); break;
            case 7: G.Undo(); break;
        }
    }

    /// <summary>Every step of every track, one row each.</summary>
    protected override void Draw(Framebuffer fb)
    {
        DotFont.Draw(fb, 6, BodyTop + 4, $"P{G.PatternIndex + 1}", Framebuffer.Max, 2);
        DotFont.Draw(fb, 48, BodyTop + 4, $"{G.Pattern.Length} STEPS", 9);
        DotFont.Draw(fb, 48, BodyTop + 13, $"{G.Pattern.Length / 16f:0.##} BARS", 6);
        DrawState(fb, BodyTop + 4);
        for (int t = 0; t < GrooveSnapshot.Tracks; t++)
        {
            GrooveLaneFile lane = G.Pattern.Lanes[t];
            int y = BodyTop + 30 + t * 16, length = G.Pattern.LengthOf(t), playing = G.Monitor?.Step(t) ?? -1;
            bool sel = t == G.TrackIndex;
            DotFont.Draw(fb, 6, y + 2, $"{t + 1}", (byte)(sel ? Framebuffer.Max : 6));
            for (int i = 0; i < length; i++)
            {
                GrooveStep s = lane.Steps[i];
                byte level = (byte)(i == playing ? Framebuffer.Max : s.On ? (sel ? 12 : 8) : s.Locks.Count > 0 ? 5 : i % 16 == 0 ? 4 : 2);
                fb.FillRect(16 + i * 4 + i / 16 * 2, y, 3, 11, level);
            }
            if (lane.Speed != LaneSpeeds.Normal) DotFont.DrawRight(fb, fb.Width - 4, y + 2, LaneSpeeds.Names[lane.Speed], 9);
            else if (lane.Length > 0) DotFont.DrawRight(fb, fb.Width - 4, y + 2, $"{lane.Length}", 7);
        }
    }
}

/// <summary>
/// Patterns one after another, round and round. SLOT moves along the chain, PATTERN fills the
/// slot (the empty one at the end adds to it), REMOVE takes the slot out, CHAIN turns it on.
/// </summary>
public sealed class GrooveChainPage : GroovePage
{
    private readonly ParamControl _slot, _pattern;
    private int _at;

    private GrooveChainPage(IEngineLink engine, GrooveSession g, ParamControl slot, ParamControl pattern, ParamControl remove, ParamControl on)
        : base(engine, g, slot, pattern, remove, on)
    {
        _slot = slot;
        _pattern = pattern;
        Bind(slot, () => _at, v => _at = (int)v);
        Bind(pattern, () => _at < Chain.Count ? Chain[_at] + 1 : 0, v => Fill((int)v - 1));
        Bind(on, () => g.Groove.ChainOn ? 1 : 0, v => { g.Groove.ChainOn = v > 0; g.Changed(pattern: false); });
    }

    private List<int> Chain => G.Groove.Chain;

    public static GrooveChainPage Create(IEngineLink engine, GrooveSession g)
    {
        GrooveChainPage? page = null;
        return page = new GrooveChainPage(engine, g,
            ParamControl.Choice("SLOT", null, 1, 0, i => ($"{i + 1}", i >= g.Groove.Chain.Count ? "ADD HERE" : $"OF {g.Groove.Chain.Count}")),
            ParamControl.Choice("PATTERN", null, GrooveSnapshot.Patterns + 1, 0, i => i == 0 ? ("--", "TURN: ADD") : ($"P{i}", g.Groove.Patterns[i - 1].IsEmpty ? "EMPTY" : "")),
            ParamControl.Button("REMOVE", () => (page is not null && page._at < g.Groove.Chain.Count ? "CUT" : "--", "THIS SLOT")),
            ParamControl.Choice("CHAIN", null, ["OFF", "ON"], 0));
    }

    public override string Title => GrooveKeys.Chain;

    protected override void BeforeSync()
    {
        _slot.SetChoiceCount(Math.Min(GrooveSnapshot.MaxChain, Chain.Count + 1));
        _at = Math.Min(_at, _slot.Steps);
    }

    private void Fill(int pattern)
    {
        if (_at < Chain.Count) Chain[_at] = Math.Max(0, pattern);
        else if (pattern >= 0) Chain.Add(pattern);
        G.Changed(pattern: false);
    }

    protected override bool HasAction(int encoder) => encoder == 2 && _at < Chain.Count;

    protected override void Clicked(int encoder)
    {
        if (encoder != 2 || _at >= Chain.Count) return;
        Chain.RemoveAt(_at);
        G.Changed(pattern: false);
    }

    protected override void Draw(Framebuffer fb)
    {
        DotFont.Draw(fb, 6, BodyTop + 4, G.Groove.ChainOn ? "CHAIN ON" : "CHAIN OFF", (byte)(G.Groove.ChainOn ? Framebuffer.Max : 6));
        DotFont.Draw(fb, 76, BodyTop + 4, $"{Chain.Sum(p => G.Groove.Patterns[p].Length) / 16f:0.##} BARS", 7);
        DrawState(fb, BodyTop + 4);
        for (int i = 0; i <= Chain.Count && i < GrooveSnapshot.MaxChain; i++)
        {
            int x = 8 + i % 8 * 38, y = BodyTop + 22 + i / 8 * 32;
            bool filled = i < Chain.Count, sel = i == _at;
            if (sel) fb.Rect(x - 2, y - 2, 37, 26, Framebuffer.Max);
            if (filled) fb.FillRect(x, y, 33, 22, (byte)(Chain[i] == G.PatternIndex && G.IsPlaying ? 9 : 4));
            else fb.Rect(x, y, 33, 22, 3);
            DotFont.DrawCentered(fb, x + 17, y + 7, filled ? $"P{Chain[i] + 1}" : "+", filled ? Framebuffer.Max : (byte)6);
        }
        DotFont.Draw(fb, 6, BodyTop + BodyHeight - 9, "ALSO: PATTERN BUTTON, THEN SHIFT + PADS", 4);
    }
}

/// <summary>What all tracks share: the SPACE reverb and ECHO delay they send to, the compressor, DUCK (track 1 pushes the rest down) and MASTER.</summary>
public sealed class GrooveMixPage : GroovePage
{
    private GrooveMixPage(IEngineLink engine, GrooveSession g, ParamControl space, ParamControl size, ParamControl echo, ParamControl feedback,
        ParamControl comp, ParamControl duck, ParamControl master)
        : base(engine, g, space, size, echo, feedback, comp, duck, master, null)
    {
        void On(ParamControl c, Func<float> get, Action<float> set) => Bind(c, get, v => { set(v); g.Changed(pattern: false); });
        On(space, () => g.Groove.SpaceDecay, v => g.Groove.SpaceDecay = v);
        On(size, () => g.Groove.SpaceSize, v => g.Groove.SpaceSize = v);
        On(echo, () => g.Groove.EchoDivision, v => g.Groove.EchoDivision = (int)v);
        On(feedback, () => g.Groove.EchoFeedback, v => g.Groove.EchoFeedback = v);
        On(comp, () => g.Groove.Compress, v => g.Groove.Compress = v);
        On(duck, () => g.Groove.Duck, v => g.Groove.Duck = v);
        On(master, () => g.Groove.Master, v => g.Groove.Master = v);
    }

    public static GrooveMixPage Create(IEngineLink engine, GrooveSession g) => new(engine, g,
        ParamControl.Exponential("SPACE", null, 0.2f, 20, 80, 4, 1.8f, Formats.Time),
        ParamControl.Linear("SIZE", null, 0, 1, 100, 4, 0.6f, Formats.Percent),
        ParamControl.Choice("ECHO", null, NoteDivisions.Names.Length, 8, i => (NoteDivisions.Names[i], "SYNC")),
        ParamControl.Linear("FEEDBACK", null, 0, 0.9f, 90, 5, 0.4f, Formats.Percent),
        ParamControl.Linear("COMP", null, 0, 1, 100, 4, 0.3f, Formats.Percent),
        ParamControl.Linear("DUCK", null, 0, 1, 100, 4, 0, v => (Formats.Percent(v).Item1, v == 0 ? "OFF" : "% BY T1")),
        ParamControl.Linear("MASTER", null, 0, 1, 100, 4, 0.8f, Formats.Percent));

    public override string Title => GrooveKeys.Mix;

    /// <summary>How much of each track goes where.</summary>
    protected override void Draw(Framebuffer fb)
    {
        DotFont.Draw(fb, 100, BodyTop + 4, "LEVEL", 6);
        DotFont.Draw(fb, 176, BodyTop + 4, "ECHO", 6);
        DotFont.Draw(fb, 250, BodyTop + 4, "SPACE", 6);
        for (int i = 0; i < GrooveSnapshot.Tracks; i++)
        {
            GrooveTrackFile t = G.Groove.Tracks[i];
            int y = BodyTop + 20 + i * 17;
            byte text = (byte)(i == G.TrackIndex ? Framebuffer.Max : t.Mute ? 4 : 8);
            DotFont.Draw(fb, 6, y, $"{i + 1} {Trim(t.Title, 12)}", text);
            Bar(100, t.Values[(int)GrooveParam.Level]);
            Bar(176, t.Values[(int)GrooveParam.Echo]);
            Bar(250, t.Values[(int)GrooveParam.Space]);

            void Bar(int x, float v)
            {
                for (int k = 0; k < 60; k += 3) fb.Set(x + k, y + 3, 3);
                fb.FillRect(x, y + 1, (int)(v * 60), 5, (byte)(t.Mute ? 4 : 10));
            }
        }
    }
}

/// <summary>
/// The groove as a file: FILE (NEW, DEMO or a saved one; click loads), SAVE, and EXPORT: LOOPS
/// times round to a WAV that loops without a seam, in Samples/Exports. QUANT: whether LIVE
/// recording snaps to steps.
/// </summary>
public sealed class GrooveFilePage : GroovePage
{
    private const int BuiltIn = 2;
    private readonly ParamControl _file;
    private readonly TextEntryPage _name;
    private IReadOnlyList<string> _saved = [];
    private bool _armed;

    private GrooveFilePage(IEngineLink engine, GrooveSession g, TextEntryPage name, ParamControl file, ParamControl save, ParamControl loops, ParamControl export, ParamControl quant)
        : base(engine, g, file, save, loops, export, quant, null, null, null)
    {
        _file = file;
        _name = name;
        Bind(loops, () => g.Groove.ExportLoops, v => { g.Groove.ExportLoops = (int)v; g.Changed(pattern: false); });
        Bind(quant, () => g.Quantize ? 1 : 0, v => g.Quantize = v > 0);
    }

    public static GrooveFilePage Create(IEngineLink engine, GrooveSession g, TextEntryPage name)
    {
        GrooveFilePage? page = null;
        return page = new GrooveFilePage(engine, g, name,
            ParamControl.Choice("FILE", null, BuiltIn, 0, i => (i switch { 0 => "NEW", 1 => "DEMO", _ => Trim(page?._saved.ElementAtOrDefault(i - BuiltIn) ?? "", 6) },
                page is { _armed: true } ? "SURE? CLICK" : i == 0 ? "CLICK: START" : "CLICK: LOAD")),
            ParamControl.Button("SAVE", () => (g.IsModified ? "SAVE*" : "SAVE", "CLICK: NAME")),
            new ParamControl("LOOPS", null, 15, 1, 1, i => i + 1, v => ($"{v:0}", $"{v * g.LoopBeats * 60 / g.Groove.Tempo:0.0} S")),
            ParamControl.Button("EXPORT", () => g.ExportJob is { } job ? ($"{job.Progress * 100:0}%", "RENDERING") : ("GO", "CLICK: RENDER")),
            ParamControl.Choice("QUANT", null, 2, 1, i => (i == 0 ? "OFF" : "ON", i == 0 ? "AS PLAYED" : "LIVE REC")));
    }

    public override string Title => GrooveKeys.File;

    public override void Enter(IPanelFeedback panel)
    {
        _saved = G.Saved();
        _file.SetChoiceCount(_saved.Count + BuiltIn);
        base.Enter(panel);
    }

    public override void Leave() => _armed = false;

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _file) _armed = false;
        base.OnParamChanged(control);
    }

    protected override bool HasAction(int encoder) => encoder is 0 or 1 or 3;

    protected override void Clicked(int encoder)
    {
        switch (encoder)
        {
            case 0 when G.IsModified && !_armed: _armed = true; return; // unsaved changes: a second click confirms
            case 0:
                if (_file.Index == 0) G.New();
                else if (_file.Index == 1) G.LoadDemo();
                else G.Load(_saved[_file.Index - BuiltIn]);
                break;
            case 1:
                _name.Begin(G.Groove.Name);
                Navigator?.GoTo(GrooveKeys.Name);
                break;
            case 3: G.StartExport(); break;
        }
        _armed = false;
    }

    protected override void Draw(Framebuffer fb)
    {
        GrooveFile g = G.Groove;
        DotFont.Draw(fb, 6, BodyTop + 6, g.Name + (G.IsModified ? " *" : ""), Framebuffer.Max, 2);
        DotFont.Draw(fb, 6, BodyTop + 28, $"{g.Tempo:0.#} BPM   {g.Patterns.Count(p => !p.IsEmpty)} PATTERNS USED", 9);
        DotFont.Draw(fb, 6, BodyTop + 48, "EXPORT", 9);
        DotFont.Draw(fb, 54, BodyTop + 48, g.ChainOn && g.Chain.Count > 0 ? "THE CHAIN" : $"PATTERN {G.PatternIndex + 1}", 11);
        DotFont.Draw(fb, 6, BodyTop + 60, $"{G.LoopBeats * g.ExportLoops / 4:0.##} BARS = {G.LoopBeats * g.ExportLoops * 60 / g.Tempo:0.00} S, LOOPS WITHOUT A SEAM", 7);
        DotFont.Draw(fb, 6, BodyTop + 72, G.ExportPath is null ? "NO CONTENT FOLDER" : "INTO SAMPLES/EXPORTS (SHOWS IN LIBRARY)", 5);
        if (G.ExportJob is { } job)
        {
            fb.Rect(6, BodyTop + 88, fb.Width - 12, 14, 6);
            fb.FillRect(8, BodyTop + 90, (int)((fb.Width - 16) * job.Progress), 10, 12);
        }
        if (_armed) DotFont.Draw(fb, 6, BodyTop + 120, "UNSAVED CHANGES: CLICK FILE AGAIN TO DISCARD", Framebuffer.Max);
        else if (G.Notice is { } n) DotFont.Draw(fb, 6, BodyTop + 120, n, Framebuffer.Max);
        DotFont.Draw(fb, 6, BodyTop + 140, G.Directory is null ? "NO CONTENT FOLDER: CAN'T SAVE" : "SAVED IN GROOVES/", 4);
    }
}
