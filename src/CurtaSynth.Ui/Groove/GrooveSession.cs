using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui.Groove;

/// <summary>OFF: pads play. GRID: pads edit steps. LIVE: pads, keys and knob turns are recorded as the groove plays.</summary>
public enum GrooveRecord { Off, Grid, Live }

/// <summary>What the next pad picks (after the TRACK or PATTERN button).</summary>
public enum GroovePick { None, Track, Pattern }

/// <summary>What COPY, PASTE and CLEAR work on.</summary>
public enum GrooveScope { Pattern, Track, Step }

/// <summary>
/// The open groove and how it's being edited: the selected track, pattern and steps, the pads,
/// parameter locks, recording, chains, files and export. Every edit goes out as a new
/// <see cref="GrooveSnapshot"/>.
///
/// Parameter locks: while any step is held (<see cref="HeldStep"/>), <see cref="Set"/> writes to
/// the held steps rather than the track. A step is held by keeping its pad down, or latched with
/// LOCK (or Shift + pad), which needs no pads and only one hand.
/// </summary>
public sealed class GrooveSession
{
    /// <summary>A pad held longer than this and let go without an edit leaves its trig alone.</summary>
    private const double TapSeconds = 0.4;
    private const float NoPlayedVelocity = -1f;

    private readonly IGrooveHost? _host;
    private readonly ContentLibrary _content;
    private readonly PatchRegistry _registry;
    private readonly Dictionary<string, SampleSource?> _samples = [];
    private readonly Dictionary<string, Task<SampleSource?>> _loading = [];
    private readonly PatchFile?[] _patchOf = new PatchFile?[GrooveSnapshot.Tracks];
    private readonly EngineCommand[]?[] _commands = new EngineCommand[]?[GrooveSnapshot.Tracks];
    private readonly GroovePatternSnapshot?[] _patterns = new GroovePatternSnapshot?[GrooveSnapshot.Patterns];
    private int _revision, _savedRevision;
    private double _clock;

    public GrooveSession(IGrooveHost? host, ContentLibrary content, PatchRegistry registry, PatchLibrary patches)
    {
        _host = host;
        _content = content;
        _registry = registry;
        Patches = patches;
        Directory = content.Root is { } root ? Path.Combine(root, "Grooves") : null;
        Groove = GrooveKits.New();
        Publish();
    }

    public GrooveFile Groove { get; private set; }
    public PatchLibrary Patches { get; }
    public SampleLibrary? Library => _content.Library;
    public string? Directory { get; }
    private const double NoticeSeconds = 4;
    private double _noticeUntil;

    /// <summary>A short message for the pages to show, for a few seconds.</summary>
    public string? Notice
    {
        get => _clock < _noticeUntil ? field : null;
        private set
        {
            field = value;
            _noticeUntil = _clock + NoticeSeconds;
        }
    }

    public bool IsModified => _revision != _savedRevision;

    /// <summary>Bumped when anything but a knob of the current page changed, so pages re-read their knobs.</summary>
    public int Version { get; private set; }

    public GrooveMonitor? Monitor => _host?.Monitor;
    public bool IsPlaying => _host?.IsPlaying ?? false;

    // ---- selection ------------------------------------------------------------------------------

    public int TrackIndex { get; private set; }
    public GrooveTrackFile Track => Groove.Tracks[TrackIndex];

    /// <summary>The pattern being edited: the playing one while the groove runs.</summary>
    public int PatternIndex { get; private set; }
    public GroovePatternFile Pattern => Groove.Patterns[PatternIndex];
    public GrooveLaneFile Lane => Pattern.Lanes[TrackIndex];
    public int LaneLength => Pattern.LengthOf(TrackIndex);

    /// <summary>The STEP knob's step.</summary>
    public int Cursor { get; private set; }

    /// <summary>Which 16 steps the pads and grids show.</summary>
    public int Bar { get; private set; }

    /// <summary>The pattern that will be edited once it starts (queued), else the current one.</summary>
    public int ChosenPattern => IsPlaying && Monitor is { Queued: >= 0 and var q } ? q : PatternIndex;

    public void SelectTrack(int track)
    {
        track = Math.Clamp(track, 0, GrooveSnapshot.Tracks - 1);
        if (track == TrackIndex) return;
        ReleaseSteps();
        TrackIndex = track;
        if (_host is not null) _host.MidiTrack = track;
        KeepInside();
        Version++;
    }

    public void SelectStep(int step)
    {
        Cursor = Math.Clamp(step, 0, LaneLength - 1);
        Bar = Cursor / GrooveSnapshot.StepsPerBar;
        if (Latched != 0) Latched = 1UL << Cursor; // LOCK follows the cursor
        Version++;
    }

    public void MoveBar(int delta)
    {
        Bar = Math.Clamp(Bar + delta, 0, (LaneLength - 1) / GrooveSnapshot.StepsPerBar);
        if (Latched == 0) Cursor = Math.Min(LaneLength - 1, Bar * GrooveSnapshot.StepsPerBar + Cursor % GrooveSnapshot.StepsPerBar);
        Version++;
    }

    /// <summary>Stopped: switches now. Playing: queued until the playing pattern ends. Either way a running chain is left.</summary>
    public void SelectPattern(int pattern)
    {
        pattern = Math.Clamp(pattern, 0, GrooveSnapshot.Patterns - 1);
        if (IsPlaying && Groove.ChainOn)
        {
            Groove.ChainOn = false;
            Changed(pattern: false);
        }
        _host?.SelectPattern(pattern);
        if (!IsPlaying) ShowPattern(pattern);
        Version++;
    }

    private void ShowPattern(int pattern)
    {
        ReleaseSteps();
        PatternIndex = pattern;
        KeepInside();
        Version++;
    }

    private void KeepInside()
    {
        Cursor = Math.Min(Cursor, LaneLength - 1);
        Bar = Math.Min(Bar, (LaneLength - 1) / GrooveSnapshot.StepsPerBar);
    }

    // ---- steps and parameter locks -----------------------------------------------------------------

    private ulong _padHeld;
    private ulong _addedByPress;                       // pads that put their trig there by being pressed
    private bool _editedWhileHeld;
    private readonly double[] _pressedAt = new double[GrooveSnapshot.MaxSteps];
    private readonly Dictionary<GrooveParam, float> _liveTurns = []; // where knobs recorded LIVE have got to

    /// <summary>Steps latched for editing (one bit each).</summary>
    public ulong Latched { get; private set; }

    /// <summary>Steps that knob turns lock, one bit each.</summary>
    public ulong Held => _padHeld | Latched;

    /// <summary>The first held step, or −1. Knobs show its values.</summary>
    public int HeldStep => Held == 0 ? -1 : System.Numerics.BitOperations.TrailingZeroCount(Held);

    private IEnumerable<GrooveStep> HeldSteps()
    {
        for (int i = 0; i < GrooveSnapshot.MaxSteps; i++) if ((Held >> i & 1) != 0) yield return Lane.Steps[i];
    }

    private bool RecordsKnobs => Record == GrooveRecord.Live && IsPlaying && Held == 0;

    public float Get(GrooveParam param)
    {
        if (HeldStep is >= 0 and var i && Lane.Steps[i].Locks.TryGetValue(param, out float locked)) return locked;
        if (RecordsKnobs && _liveTurns.TryGetValue(param, out float turned)) return turned;
        return Track.Values[(int)param];
    }

    /// <summary>Whether the value <see cref="Get"/> returns is the held step's own.</summary>
    public bool IsLocked(GrooveParam param) => HeldStep is >= 0 and var i && Lane.Steps[i].Locks.ContainsKey(param);

    /// <summary>Sets the track's value; or locks it on the held steps; or, recording LIVE, on the step that's playing.</summary>
    public void Set(GrooveParam param, float value)
    {
        if (Held != 0)
        {
            foreach (GrooveStep s in HeldSteps()) s.Locks[param] = value;
            _editedWhileHeld = true;
            Changed();
            return;
        }
        if (RecordsKnobs && Monitor!.Step(TrackIndex) is >= 0 and var playing)
        {
            _liveTurns[param] = value;
            Lane.Steps[playing].Locks[param] = value;
            Changed();
            return;
        }
        Track.Values[(int)param] = value;
        Changed(pattern: false);
    }

    /// <summary>Takes a lock off the held steps. False when none is held (the click means something else then).</summary>
    public bool ClearLock(GrooveParam param)
    {
        if (Held == 0) return false;
        foreach (GrooveStep s in HeldSteps()) s.Locks.Remove(param);
        _editedWhileHeld = true;
        Changed();
        Version++;
        return true;
    }

    public void ToggleStep(int step)
    {
        GrooveStep s = Lane.Steps[step];
        if (s.On) s.Clear();
        else s.On = true;
        Changed();
        Version++;
    }

    /// <summary>LOCK: latches a step for editing, or lets it go.</summary>
    public void ToggleLatch(int step)
    {
        ulong bit = 1UL << step;
        Latched = (Latched & bit) != 0 ? Latched & ~bit : Latched | bit;
        if (Latched != 0) Cursor = step;
        Version++;
    }

    private void ReleaseSteps()
    {
        _padHeld = _addedByPress = Latched = 0;
        _editedWhileHeld = false;
    }

    // ---- pads and buttons --------------------------------------------------------------------------

    public GrooveRecord Record { get; private set; } = GrooveRecord.Grid;
    public GroovePick Pick { get; private set; }

    /// <summary>The piano is up instead of the pads, playing the selected track.</summary>
    public bool KeysOn { get; private set; }

    private readonly Dictionary<int, (int Track, int Note)> _padPlaying = [];

    /// <summary>The GROOVE buttons. Returns false for buttons that aren't its business.</summary>
    public bool HandleButton(PanelButton button, bool shift)
    {
        switch (button)
        {
            case PanelButton.Record:
                SetRecord(shift ? (Record == GrooveRecord.Live ? GrooveRecord.Off : GrooveRecord.Live)
                    : Record == GrooveRecord.Off ? GrooveRecord.Grid : GrooveRecord.Off);
                return true;
            case PanelButton.Track: Pick = Pick == GroovePick.Track ? GroovePick.None : GroovePick.Track; return true;
            case PanelButton.Pattern: Pick = Pick == GroovePick.Pattern ? GroovePick.None : GroovePick.Pattern; return true;
            case PanelButton.Keys: KeysOn = !KeysOn; Pick = GroovePick.None; _padHeld = 0; return true;
            case PanelButton.Play: TogglePlay(); return true;
            case PanelButton.OctaveDown when !KeysOn: MoveBar(-1); return true;
            case PanelButton.OctaveUp when !KeysOn: MoveBar(+1); return true;
            default: return false;
        }
    }

    public void SetRecord(GrooveRecord mode)
    {
        Record = mode;
        _padHeld = 0;
        _liveTurns.Clear();
        if (_host is not null) _host.Recording = mode == GrooveRecord.Live;
        Version++;
    }

    public void HandlePad(int pad, bool pressed, bool shift)
    {
        if ((uint)pad >= Panel.PadCount) return;
        if (!pressed)
        {
            if (_padPlaying.Remove(pad, out var playing)) _host?.Key(playing.Track, playing.Note, 0, false);
            ReleasePad(pad);
            return;
        }
        if (Pick == GroovePick.Pattern)
        {
            Pick = GroovePick.None;
            if (shift) AddToChain(pad);
            else SelectPattern(pad);
        }
        else if (Pick == GroovePick.Track)
        {
            Pick = GroovePick.None;
            if (pad < GrooveSnapshot.Tracks) SelectTrack(pad);
            else ToggleMute(pad - GrooveSnapshot.Tracks);
        }
        else if (Record == GrooveRecord.Grid) PressStep(pad, shift);
        else if (pad >= GrooveSnapshot.Tracks) ToggleMute(pad - GrooveSnapshot.Tracks);
        else
        {
            SelectTrack(pad);
            float[] values = Track.Values;
            int note = (int)values[(int)GrooveParam.Note];
            _padPlaying[pad] = (pad, note);
            _host?.Key(pad, note, values[(int)GrooveParam.Velocity], true);
            if (Monitor is { } m) Capture(new GroovePlayedNote(pad, note, NoPlayedVelocity, true, m.Position(pad)));
        }
    }

    private void PressStep(int pad, bool shift)
    {
        int step = Bar * GrooveSnapshot.StepsPerBar + pad;
        if (step >= LaneLength) return;
        if (shift)
        {
            ToggleLatch(step);
            return;
        }
        Cursor = step;
        ulong bit = 1UL << step;
        if (_padHeld == 0) _editedWhileHeld = false;
        _padHeld |= bit;
        _pressedAt[step] = _clock;
        GrooveStep s = Lane.Steps[step];
        if (!s.On)
        {
            s.On = true;
            _addedByPress |= bit;
            Changed();
        }
        Version++;
    }

    private void ReleasePad(int pad)
    {
        // The bar may have moved while the pad was down: find the step it pressed.
        for (int step = pad; step < GrooveSnapshot.MaxSteps; step += GrooveSnapshot.StepsPerBar)
        {
            ulong bit = 1UL << step;
            if ((_padHeld & bit) == 0) continue;
            _padHeld &= ~bit;
            bool added = (_addedByPress & bit) != 0;
            _addedByPress &= ~bit;
            if (!added && !_editedWhileHeld && _clock - _pressedAt[step] < TapSeconds)
            {
                Lane.Steps[step].Clear(); // a tap on a trig takes it away
                Changed();
            }
            Version++;
            return;
        }
    }

    public void ToggleMute(int track)
    {
        Groove.Tracks[track].Mute = !Groove.Tracks[track].Mute;
        Changed(pattern: false);
        Version++;
    }

    public void TogglePlay()
    {
        if (_host is null) return;
        if (_host.IsPlaying)
        {
            int next = ChosenPattern;
            _host.Stop();
            if (next != PatternIndex) ShowPattern(next); // a pattern still waiting its turn is the one PLAY starts with
        }
        else
        {
            Notice = null;
            _host.SelectPattern(PatternIndex);
            _host.Play();
        }
        _liveTurns.Clear();
    }

    private (int Track, int Note, double Until)? _audition;

    /// <summary>Plays the selected track once, for when the pads are busy with steps.</summary>
    public void Audition()
    {
        EndAudition();
        int note = (int)Get(GrooveParam.Note);
        _host?.Key(TrackIndex, note, Get(GrooveParam.Velocity), true);
        _audition = (TrackIndex, note, _clock + 0.25);
    }

    private void EndAudition()
    {
        if (_audition is { } a) _host?.Key(a.Track, a.Note, 0, false);
        _audition = null;
    }

    public void CueFill() => _host?.CueFill();

    /// <summary>Lights the pads and buttons.</summary>
    public void ShowPanel(IPanelFeedback panel)
    {
        bool blink = _clock % 0.5 < 0.25;
        panel.SetPadsActive(!KeysOn);
        for (int i = 0; i < Panel.PadCount; i++)
        {
            var (level, label) = PadLight(i, blink);
            panel.SetPad(i, level, label);
        }
        panel.SetButton(PanelButton.Record, Record == GrooveRecord.Grid || (Record == GrooveRecord.Live && blink), Record == GrooveRecord.Live ? "LIVE" : "REC");
        panel.SetButton(PanelButton.Track, Pick == GroovePick.Track, "TRACK");
        panel.SetButton(PanelButton.Pattern, Pick == GroovePick.Pattern, "PATTRN");
        panel.SetButton(PanelButton.Keys, KeysOn, "KEYS");
        panel.SetButton(PanelButton.OctaveDown, false, KeysOn ? "OCT -" : "BAR -");
        panel.SetButton(PanelButton.OctaveUp, false, KeysOn ? "OCT +" : "BAR +");
        panel.SetButton(PanelButton.Play, IsPlaying, IsPlaying ? "STOP" : "PLAY");
    }

    private (byte Level, string Label) PadLight(int pad, bool blink)
    {
        if (Pick == GroovePick.Pattern)
        {
            bool waiting = IsPlaying && Monitor?.Queued == pad;
            return ((byte)(pad == PatternIndex ? 15 : waiting ? (blink ? 15 : 2) : Groove.Patterns[pad].IsEmpty ? 1 : 7), $"P{pad + 1}");
        }
        if (Pick == GroovePick.None && Record == GrooveRecord.Grid)
        {
            int step = Bar * GrooveSnapshot.StepsPerBar + pad;
            if (step >= LaneLength) return (0, "");
            GrooveStep s = Lane.Steps[step];
            int playing = Monitor?.Step(TrackIndex) ?? -1;
            int level = step == playing || (_padHeld >> step & 1) != 0 ? 15 : (Latched >> step & 1) != 0 ? (blink ? 15 : 5) : s.On ? 11 : s.Locks.Count > 0 ? 5 : pad % 4 == 0 ? 2 : 1;
            return ((byte)level, $"{step + 1}");
        }
        int track = pad % GrooveSnapshot.Tracks;
        if (pad >= GrooveSnapshot.Tracks) return ((byte)(Groove.Tracks[track].Mute ? 12 : 1), $"MUTE {track + 1}");
        int hit = (int)(MathF.Min(1f, (Monitor?.Level(track) ?? 0) * 2f) * 10);
        return ((byte)Math.Max(track == TrackIndex ? 9 : 2, hit + 4 * Math.Sign(hit)), ShortName(track));
    }

    /// <summary>A track's name in at most 6 letters.</summary>
    public string ShortName(int track)
    {
        string title = Groove.Tracks[track].Title;
        return title.Length > 6 ? title[..6].TrimEnd() : title;
    }

    // ---- playing and recording ---------------------------------------------------------------------

    /// <summary>Where the keyboard plays in GROOVE: the selected track.</summary>
    public Action<EngineCommand>? KeyboardTarget()
    {
        if (_host is not { } host) return null;
        int track = TrackIndex;
        return c =>
        {
            bool on = c.Type == EngineCommandType.NoteOn;
            host.Key(track, c.Note, c.Value, on);
            Played(new GroovePlayedNote(track, c.Note, c.Value, on, host.Monitor.Position(track)));
        };
    }

    /// <summary>For MIDI notes (on the MIDI thread).</summary>
    public void MidiNote(EngineCommand c) => _host?.MidiNote(c);

    private readonly Dictionary<int, (GrooveStep Step, double From)> _recorded = []; // note → what it wrote, until it's let go

    /// <summary>With a step held, a key sets the step's note; recording LIVE, it's written where it was played.</summary>
    private void Played(GroovePlayedNote n)
    {
        if (n.On && Held != 0 && n.Track == TrackIndex)
        {
            Set(GrooveParam.Note, n.Note);
            Version++;
            return;
        }
        Capture(n);
    }

    /// <summary>LIVE recording snaps to the nearest step (QUANT ON), or keeps the timing as MICRO.</summary>
    public bool Quantize { get; set; } = true;

    private void Capture(GroovePlayedNote n)
    {
        if (!n.On)
        {
            if (_recorded.Remove(n.Note, out var r) && r.Step.On)
            {
                r.Step.Locks[GrooveParam.Gate] = (float)Math.Clamp(Math.Round((n.Position - r.From) * 4) / 4, 0.25, 64);
                Changed();
            }
            return;
        }
        if (Record != GrooveRecord.Live || !IsPlaying) return;
        GrooveTrackFile track = Groove.Tracks[n.Track];
        int length = Pattern.LengthOf(n.Track);
        long nearest = (long)Math.Round(n.Position);
        GrooveStep s = Pattern.Lanes[n.Track].Steps[(int)(nearest % length)];
        s.On = true;
        s.Locks.Remove(GrooveParam.Gate);
        Write(GrooveParam.Note, n.Note);
        Write(GrooveParam.Velocity, n.Velocity < 0 ? track.Values[(int)GrooveParam.Velocity] : n.Velocity);
        double swing = (nearest & 1) == 1 ? (Groove.Swing - 0.5) * 2 : 0;
        Write(GrooveParam.Micro, Quantize ? track.Values[(int)GrooveParam.Micro] : (float)Math.Clamp(n.Position - nearest - swing, -0.48, 0.48));
        if (n.Velocity >= 0) _recorded[n.Note] = (s, n.Position);
        Changed();
        Version++;

        void Write(GrooveParam p, float v)
        {
            if (MathF.Abs(track.Values[(int)p] - v) < 0.01f) s.Locks.Remove(p); // as the track has it: no lock needed
            else s.Locks[p] = v;
        }
    }

    // ---- patterns ----------------------------------------------------------------------------------

    public GrooveScope Scope { get; set; }
    private GroovePatternFile? _copiedPattern, _cleared;
    private GrooveLaneFile? _copiedLane;
    private GrooveStep? _copiedStep;
    private int _clearedPattern;

    public bool CanPaste => Scope switch { GrooveScope.Pattern => _copiedPattern is not null, GrooveScope.Track => _copiedLane is not null, _ => _copiedStep is not null };

    /// <summary>The step that STEP copies, pastes and clears.</summary>
    private int ScopeStep => HeldStep >= 0 ? HeldStep : Cursor;

    public void Copy()
    {
        switch (Scope)
        {
            case GrooveScope.Pattern: _copiedPattern = Pattern.Clone(); Notice = $"COPIED PATTERN {PatternIndex + 1}"; break;
            case GrooveScope.Track: _copiedLane = Lane.Clone(); Notice = $"COPIED TRACK {TrackIndex + 1} STEPS"; break;
            default: _copiedStep = Lane.Steps[ScopeStep].Clone(); Notice = $"COPIED STEP {ScopeStep + 1}"; break;
        }
    }

    public void Paste()
    {
        if (!CanPaste)
        {
            Notice = "NOTHING COPIED";
            return;
        }
        Remember();
        switch (Scope)
        {
            case GrooveScope.Pattern: Groove.Patterns[PatternIndex] = _copiedPattern!.Clone(); break;
            case GrooveScope.Track: Pattern.Lanes[TrackIndex] = _copiedLane!.Clone(); break;
            default: Lane.Steps[ScopeStep] = _copiedStep!.Clone(); break;
        }
        Notice = "PASTED";
        Rewritten();
    }

    public void Clear()
    {
        Remember();
        switch (Scope)
        {
            case GrooveScope.Pattern:
                int length = Pattern.Length;
                Groove.Patterns[PatternIndex] = new GroovePatternFile { Length = length };
                Pattern.Normalize();
                break;
            case GrooveScope.Track: Pattern.Lanes[TrackIndex] = new GrooveLaneFile { Length = Lane.Length, Speed = Lane.Speed }; break;
            default: Lane.Steps[ScopeStep].Clear(); break;
        }
        Notice = "CLEARED - UNDO BRINGS IT BACK";
        Rewritten();
    }

    private void Remember()
    {
        _cleared = Pattern.Clone();
        _clearedPattern = PatternIndex;
    }

    public bool CanUndo => _cleared is not null && _clearedPattern == PatternIndex;

    /// <summary>Swaps the pattern with how it was before the last paste or clear (again: redo).</summary>
    public void Undo()
    {
        if (!CanUndo) return;
        (Groove.Patterns[PatternIndex], _cleared) = (_cleared!, Pattern);
        Notice = "UNDONE";
        Rewritten();
    }

    private void Rewritten()
    {
        ReleaseSteps();
        KeepInside();
        Changed();
        Version++;
    }

    /// <summary>LENGTH click: twice as long, the new half a copy of the first (every track).</summary>
    public void DoublePattern()
    {
        int length = Pattern.Length;
        if (length * 2 > GrooveSnapshot.MaxSteps) return;
        Remember();
        foreach (GrooveLaneFile lane in Pattern.Lanes)
        {
            if (lane.Length > 0) continue; // has its own length
            for (int i = 0; i < length; i++) lane.Steps[length + i] = lane.Steps[i].Clone();
        }
        Pattern.Length = length * 2;
        Rewritten();
    }

    public void LengthChanged()
    {
        KeepInside();
        ReleaseSteps();
        Changed();
        Version++;
    }

    /// <summary>Adds a pattern to the chain; with the chain off, starts a new one.</summary>
    public void AddToChain(int pattern)
    {
        if (!Groove.ChainOn) Groove.Chain.Clear();
        if (Groove.Chain.Count < GrooveSnapshot.MaxChain) Groove.Chain.Add(pattern);
        Groove.ChainOn = true;
        Notice = "CHAIN " + string.Join(" ", Groove.Chain.TakeLast(8).Select(p => p + 1));
        Changed(pattern: false);
        Version++;
    }

    // ---- sounds ------------------------------------------------------------------------------------

    public void SetMachine(GrooveMachine machine)
    {
        if (machine == Track.Machine) return;
        Track.SetMachine(machine);
        Changed(pattern: false);
        Version++;
    }

    public void SetSample(string file)
    {
        Track.Sample = file;
        Request(file);
        Changed(pattern: false);
    }

    public void SetPatch(PatchEntry entry)
    {
        Track.Patch = Patches.Read(entry);
        Track.PatchName = $"{entry.Bank}/{entry.Name}";
        Changed(pattern: false);
    }

    public void ApplyKit(int kit)
    {
        GrooveKits.Apply(Groove, kit);
        RequestAll();
        Notice = $"KIT {GrooveKits.Names[kit]}";
        Changed(pattern: false);
        Version++;
    }

    public SampleSource? SampleOf(GrooveTrackFile track) =>
        track.Machine == GrooveMachine.Sample && track.Sample is { } f ? _samples.GetValueOrDefault(f) : null;

    public bool IsLoading => Groove.Tracks.Any(t => t.Machine == GrooveMachine.Sample && t.Sample is { } f && _loading.ContainsKey(f));

    private void Request(string file)
    {
        if (_samples.ContainsKey(file) || _loading.ContainsKey(file) || Library is not { } library) return;
        _loading[file] = library.LoadAsync(file);
    }

    private void RequestAll()
    {
        foreach (GrooveTrackFile t in Groove.Tracks) if (t is { Machine: GrooveMachine.Sample, Sample: { } f }) Request(f);
    }

    /// <summary>Once a frame, on any page: finished decodes and exports, MIDI to record, the playing pattern.</summary>
    public void Update(double dt)
    {
        _clock += dt;
        if (_audition is { } a && _clock >= a.Until) EndAudition();
        if (_loading.Count > 0)
        {
            bool any = false;
            foreach (var (file, task) in _loading.ToList())
            {
                if (!task.IsCompleted) continue;
                _loading.Remove(file);
                _samples[file] = task.IsCompletedSuccessfully ? task.Result : null;
                if (_samples[file] is null) Notice = $"MISSING {Path.GetFileNameWithoutExtension(file).ToUpperInvariant()}";
                any = true;
            }
            if (any) Publish();
        }
        while (_host is not null && _host.TryTakePlayed(out GroovePlayedNote n)) Played(n);
        if (IsPlaying && Monitor is { Beat: > 0 } m && m.Pattern != PatternIndex) ShowPattern(m.Pattern);
        if (ExportJob is { IsDone: true } job)
        {
            Notice = job.Error is null ? $"EXPORTED {Path.GetFileNameWithoutExtension(job.Path)}" : "EXPORT FAILED";
            if (job.Error is null) Library?.Rescan();
            ExportJob = null;
        }
    }

    // ---- edits → audio -----------------------------------------------------------------------------

    /// <summary>Call after editing <see cref="Groove"/>. <paramref name="pattern"/>: the current pattern's steps may have changed.</summary>
    public void Changed(bool pattern = true)
    {
        if (pattern) _patterns[PatternIndex] = null;
        _revision++;
        Publish();
    }

    private void Publish() => _host?.Publish(BuildSnapshot());

    public GrooveSnapshot BuildSnapshot()
    {
        GrooveFile g = Groove;
        var s = new GrooveSnapshot
        {
            Tempo = g.Tempo, Swing = g.Swing, SpaceDecay = g.SpaceDecay, SpaceSize = g.SpaceSize, EchoDivision = g.EchoDivision,
            EchoFeedback = g.EchoFeedback, Compress = g.Compress, Duck = g.Duck, Master = g.Master, Chain = g.ChainOn ? [.. g.Chain] : [],
            Track = new GrooveTrackSnapshot[GrooveSnapshot.Tracks], Pattern = new GroovePatternSnapshot[GrooveSnapshot.Patterns],
        };
        for (int i = 0; i < GrooveSnapshot.Tracks; i++)
        {
            GrooveTrackFile t = g.Tracks[i];
            var snap = new GrooveTrackSnapshot { Machine = t.Machine, Mute = t.Mute, Params = [.. t.Values] };
            if (SampleOf(t) is { } sample)
            {
                snap.Sample = new PreviewClip(sample.Left ?? sample.Data, sample.Right, sample.SampleRate);
                snap.SampleRoot = sample.Root;
            }
            if (t.Machine == GrooveMachine.Patch) snap.Patch = CommandsFor(i, t.Patch);
            s.Track[i] = snap;
        }
        for (int i = 0; i < GrooveSnapshot.Patterns; i++) s.Pattern[i] = _patterns[i] ??= Build(g.Patterns[i]); // unedited patterns are shared
        return s;
    }

    private static GroovePatternSnapshot Build(GroovePatternFile p) => new()
    {
        Length = p.Length,
        Lanes = [.. p.Lanes.Select((l, track) => new GrooveLaneSnapshot
        {
            Length = p.LengthOf(track),
            Speed = l.Speed,
            Steps = [.. l.Steps.Select(st => new GrooveStepSnapshot(st.On, st.Locks.Count == 0 ? null : [.. st.Locks.Select(k => new GrooveLock(k.Key, k.Value))]))],
        })],
    };

    private EngineCommand[] CommandsFor(int track, PatchFile? patch)
    {
        if (_commands[track] is { } cached && ReferenceEquals(_patchOf[track], patch)) return cached;
        _patchOf[track] = patch;
        return _commands[track] = _registry.CommandsOf(patch);
    }

    // ---- files -------------------------------------------------------------------------------------

    public IReadOnlyList<string> Saved() => Directory is { } d && System.IO.Directory.Exists(d)
        ? System.IO.Directory.GetFiles(d, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal).ToList()
        : [];

    public void New()
    {
        Replace(GrooveKits.New());
        Notice = "NEW GROOVE";
    }

    public void LoadDemo()
    {
        Replace(GrooveKits.Demo());
        Notice = "PRESS PLAY";
    }

    public bool Load(string name)
    {
        if (Directory is null) return false;
        try
        {
            Replace(GrooveFile.FromJson(File.ReadAllText(Path.Combine(Directory, name + ".json"))));
            Notice = $"LOADED {name}";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            Notice = "COULDN'T LOAD";
            return false;
        }
    }

    public bool Save(string name)
    {
        name = PatchLibrary.CleanName(name);
        if (Directory is null || name.Length == 0) return false;
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            Groove.Name = name;
            File.WriteAllText(Path.Combine(Directory, name + ".json"), Groove.ToJson());
            _savedRevision = _revision;
            Notice = $"SAVED {name}";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = "COULDN'T SAVE";
            return false;
        }
    }

    private void Replace(GrooveFile groove)
    {
        _host?.Stop();
        Groove = groove;
        Array.Clear(_patchOf);
        Array.Clear(_commands);
        Array.Clear(_patterns);
        ReleaseSteps();
        _recorded.Clear();
        _cleared = null;
        TrackIndex = PatternIndex = Cursor = Bar = 0;
        _host?.SelectPattern(0);
        if (_host is not null) _host.MidiTrack = 0;
        RequestAll();
        Publish();
        _savedRevision = _revision;
        Version++;
    }

    // ---- export ------------------------------------------------------------------------------------

    public RenderJob? ExportJob { get; private set; }

    public string? ExportPath => Library is { } l ? Path.Combine(l.Directory, "Exports", Groove.Name + " GROOVE.wav") : null;

    /// <summary>How long one time round is: the chain, or the current pattern.</summary>
    public double LoopBeats => (Groove is { ChainOn: true, Chain.Count: > 0 } ? Groove.Chain.Sum(p => Groove.Patterns[p].Length) : Pattern.Length) * 0.25;

    public bool StartExport()
    {
        if (_host is null || ExportPath is not { } path || ExportJob is not null) return false;
        if (IsLoading)
        {
            Notice = "WAIT: SAMPLES LOADING";
            return false;
        }
        ExportJob = _host.Export(BuildSnapshot(), PatternIndex, LoopBeats * Groove.ExportLoops, path);
        Notice = null;
        return true;
    }
}
