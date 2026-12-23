namespace CurtaSynth.Core;

/// <summary>
/// What makes a GROOVE track's sound. The drum machines are synthesized; SAMPLE plays a library
/// file; PATCH plays a synth patch (polyphonic, through the track's filter and sends).
/// </summary>
public enum GrooveMachine { Kick, Snare, Clap, Hat, Perc, Tone, Sample, Patch }

/// <summary>
/// Every setting a GROOVE track has. All of them can be locked per step (parameter locks): a
/// step's lock replaces the track's value from that step until the track's next trig.
/// Saved by name, so the order may change but the names may not.
/// </summary>
public enum GrooveParam
{
    // TRIG
    Note, Velocity, Gate, Condition, Micro, RetrigRate, RetrigCount, RetrigFade,
    // SRC: Tune, then six that mean something different on each machine (GrooveMachines)
    Tune, Src1, Src2, Src3, Src4, Src5, Src6,
    // FLTR
    FilterType, Cutoff, Resonance, FilterEnv, FilterAttack, FilterDecay, Bits, RateCrush,
    // AMP
    AmpAttack, AmpHold, AmpDecay, Drive, Level, Pan, Echo, Space,
    // LFO
    LfoRate, LfoDepth, LfoDest, LfoShape, LfoMode, LfoPhase,
}

/// <summary>A machine's name, what its SRC settings are called (null = unused), and how it differs from the common defaults.</summary>
public sealed record GrooveMachineInfo(string Name, string[] Source, float[] Defaults, (GrooveParam Param, float Value)[] Overrides);

public static class GrooveMachines
{
    public const int ParamCount = (int)GrooveParam.LfoPhase + 1;
    public const int SourceParams = 6;

    /// <summary>AmpDecay at or above this never decays by itself (INF): the machine's own decay, or the sample's end, finishes the sound.</summary>
    public const float InfiniteDecay = 10f;

    public static readonly GrooveMachineInfo[] All =
    [
        new("KICK", ["DECAY", "SWEEP", "SWP TIME", "CLICK", "SHAPE"], [0.5f, 0.5f, 0.35f, 0.3f, 0.15f], []),
        new("SNARE", ["DECAY", "SNAP", "COLOR", "BODY", "BEND"], [0.45f, 0.6f, 0.4f, 0.4f, 0.3f], []),
        new("CLAP", ["DECAY", "COLOR", "SPREAD"], [0.45f, 0.4f, 0.45f], []),
        new("HAT", ["DECAY", "COLOR", "METAL"], [0.25f, 0.5f, 0.6f], []),
        new("PERC", ["DECAY", "RATIO", "FM", "FM DECAY", "NOISE"], [0.4f, 0.3f, 0.2f, 0.4f, 0f], []),
        new("TONE", ["WAVE", "SUB", "DETUNE", "WIDTH", "GLIDE", "NOISE"], [0.5f, 0.3f, 0f, 0.5f, 0f, 0f],
            [(GrooveParam.Note, 36), (GrooveParam.AmpDecay, 0.25f), (GrooveParam.FilterType, 1), (GrooveParam.Cutoff, 900), (GrooveParam.FilterEnv, 0.4f)]),
        new("SAMPLE", ["START", "END", "LOOP"], [0f, 1f, 0f], []),
        new("PATCH", ["CHORD"], [0f], [(GrooveParam.Gate, 2)]),
    ];

    public static GrooveMachineInfo Info(GrooveMachine machine) => All[(int)machine];

    /// <summary>A fresh track's settings for a machine, indexed by <see cref="GrooveParam"/>.</summary>
    public static float[] Defaults(GrooveMachine machine)
    {
        var v = new float[ParamCount];
        void Set(GrooveParam p, float value) => v[(int)p] = value;
        Set(GrooveParam.Note, 60);
        Set(GrooveParam.Velocity, 0.8f);
        Set(GrooveParam.Gate, 1);
        Set(GrooveParam.RetrigCount, 4);
        Set(GrooveParam.Cutoff, 20000);
        Set(GrooveParam.FilterDecay, 0.2f);
        Set(GrooveParam.Bits, 16);
        Set(GrooveParam.AmpDecay, InfiniteDecay);
        Set(GrooveParam.Level, 0.75f);
        Set(GrooveParam.LfoRate, 6); // 1/4
        Set(GrooveParam.LfoDest, 7); // FREQ
        GrooveMachineInfo info = Info(machine);
        for (int i = 0; i < info.Defaults.Length; i++) v[(int)GrooveParam.Src1 + i] = info.Defaults[i];
        foreach (var (p, value) in info.Overrides) Set(p, value);
        return v;
    }

    /// <summary>What an LFO can push, in LfoDest order (append only: files store the index).</summary>
    public static readonly GrooveParam[] LfoDests =
    [
        GrooveParam.Tune, GrooveParam.Src1, GrooveParam.Src2, GrooveParam.Src3, GrooveParam.Src4, GrooveParam.Src5, GrooveParam.Src6,
        GrooveParam.Cutoff, GrooveParam.Resonance, GrooveParam.Drive, GrooveParam.Level, GrooveParam.Pan, GrooveParam.Echo, GrooveParam.Space,
    ];
}

public enum GrooveFilter { LowPass12, LowPass24, BandPass, HighPass }

/// <summary>Retrigs: how far apart a trig's repeats are. Index 0 = off.</summary>
public static class Retrigs
{
    public static readonly string[] Names = ["OFF", "1/8", "1/8T", "1/16", "1/16T", "1/32", "1/32T", "1/64"];
    public static readonly float[] Beats = [0f, 0.5f, 1f / 3f, 0.25f, 1f / 6f, 0.125f, 1f / 12f, 0.0625f];
}

/// <summary>How fast a track runs against the pattern. Index 3 = 1x (a step is 1/16).</summary>
public static class LaneSpeeds
{
    public const int Normal = 3;
    public static readonly string[] Names = ["1/4X", "1/2X", "3/4X", "1X", "3/2X", "2X"];
    public static readonly float[] Values = [0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f];
    public static double StepBeats(int speed) => 0.25 / Values[Math.Clamp(speed, 0, Values.Length - 1)];
}

public enum TrigConditionKind { Always, Percent, Fill, NotFill, Previous, NotPrevious, Neighbor, NotNeighbor, First, NotFirst, Ratio }

/// <summary>
/// When a trig plays. FILL: only while a fill is on. PRE: the track's previous condition passed.
/// NEI: the track above's last condition passed. 1ST: the first time round. A:B: the Ath of every
/// B times round. The same with "/" in front means the opposite.
/// </summary>
public readonly record struct TrigCondition(TrigConditionKind Kind, int A = 0, int B = 0)
{
    /// <summary>All conditions, in knob order. Append only: files store the index.</summary>
    public static readonly TrigCondition[] All = Build();

    private static TrigCondition[] Build()
    {
        var list = new List<TrigCondition> { new(TrigConditionKind.Always) };
        foreach (int percent in (int[])[1, 3, 5, 10, 15, 20, 25, 33, 40, 50, 60, 67, 75, 80, 85, 90, 95, 99])
            list.Add(new(TrigConditionKind.Percent, percent));
        for (TrigConditionKind k = TrigConditionKind.Fill; k <= TrigConditionKind.NotFirst; k++) list.Add(new(k));
        for (int b = 2; b <= 8; b++)
            for (int a = 1; a <= b; a++) list.Add(new(TrigConditionKind.Ratio, a, b));
        return [.. list];
    }

    public static int IndexOf(TrigCondition condition) => Array.IndexOf(All, condition);

    public string Name => Kind switch
    {
        TrigConditionKind.Percent => $"{A}%",
        TrigConditionKind.Fill => "FILL",
        TrigConditionKind.NotFill => "/FILL",
        TrigConditionKind.Previous => "PRE",
        TrigConditionKind.NotPrevious => "/PRE",
        TrigConditionKind.Neighbor => "NEI",
        TrigConditionKind.NotNeighbor => "/NEI",
        TrigConditionKind.First => "1ST",
        TrigConditionKind.NotFirst => "/1ST",
        TrigConditionKind.Ratio => $"{A}:{B}",
        _ => "ALWAYS",
    };
}

public readonly record struct GrooveLock(GrooveParam Param, float Value);

/// <summary>One step: a trig (On), parameter locks, or both. Locks without a trig change the sound that is already playing.</summary>
public readonly record struct GrooveStepSnapshot(bool On, GrooveLock[]? Locks)
{
    public float Get(GrooveParam param, float[] track)
    {
        if (Locks is not null)
            foreach (GrooveLock l in Locks) if (l.Param == param) return l.Value;
        return track[(int)param];
    }
}

/// <summary>One track's steps in one pattern.</summary>
public sealed class GrooveLaneSnapshot
{
    public int Length = 16;
    public int Speed = LaneSpeeds.Normal;
    public GrooveStepSnapshot[] Steps = new GrooveStepSnapshot[GrooveSnapshot.MaxSteps];
}

public sealed class GroovePatternSnapshot
{
    /// <summary>In 1/16 steps. Queued patterns and chains change over at the end of this; tracks with their own length just keep turning.</summary>
    public int Length = 16;
    public GrooveLaneSnapshot[] Lanes = [.. Enumerable.Range(0, GrooveSnapshot.Tracks).Select(_ => new GrooveLaneSnapshot())];
}

public sealed class GrooveTrackSnapshot
{
    public GrooveMachine Machine;
    public bool Mute;
    public float[] Params = GrooveMachines.Defaults(GrooveMachine.Kick);

    // SAMPLE
    public PreviewClip? Sample;
    public int SampleRoot = 60;

    /// <summary>PATCH: the patch as engine commands. A new array means a new patch (a fresh synth is built for it).</summary>
    public EngineCommand[]? Patch;
}

/// <summary>The whole groove as the audio side sees it. Never modified once published; the UI builds a new one on every edit.</summary>
public sealed class GrooveSnapshot
{
    public const int Tracks = 8, Patterns = 16, MaxSteps = 64, StepsPerBar = 16, MaxChain = 32;

    public float Tempo = 120f;
    public float Swing = 0.5f;           // 0.5 (straight) .. 0.75
    public GrooveTrackSnapshot[] Track = [.. Enumerable.Range(0, Tracks).Select(_ => new GrooveTrackSnapshot())];
    public GroovePatternSnapshot[] Pattern = [.. Enumerable.Range(0, Patterns).Select(_ => new GroovePatternSnapshot())];
    public int[] Chain = [];             // patterns played one after another, round and round (empty = stay on the pattern)

    public float SpaceDecay = 1.8f, SpaceSize = 0.6f;
    public int EchoDivision = 8;         // NoteDivisions index (1/8 dotted)
    public float EchoFeedback = 0.4f;
    public float Compress, Duck, Master = 0.8f;
}

/// <summary>Engine → UI: where the groove is.</summary>
public sealed class GrooveMonitor
{
    private int _pattern, _queued = -1, _fill;
    private long _beat;
    private readonly int[] _step = new int[GrooveSnapshot.Tracks];
    private readonly long[] _position = new long[GrooveSnapshot.Tracks];
    private readonly float[] _level = new float[GrooveSnapshot.Tracks];

    /// <summary>Mono tap of the groove's output, for the scope.</summary>
    public SampleRing Scope { get; } = new(16384);

    /// <summary>The playing pattern.</summary>
    public int Pattern { get => Volatile.Read(ref _pattern); set => Volatile.Write(ref _pattern, value); }

    /// <summary>The pattern that starts when the playing one ends, or −1.</summary>
    public int Queued { get => Volatile.Read(ref _queued); set => Volatile.Write(ref _queued, value); }

    /// <summary>0 = no fill, 1 = cued for the next time round, 2 = playing.</summary>
    public int Fill { get => Volatile.Read(ref _fill); set => Volatile.Write(ref _fill, value); }

    /// <summary>Beats since PLAY.</summary>
    public double Beat
    {
        get => BitConverter.Int64BitsToDouble(Volatile.Read(ref _beat));
        set => Volatile.Write(ref _beat, BitConverter.DoubleToInt64Bits(value));
    }

    /// <summary>The step a track is on (−1 while stopped).</summary>
    public int Step(int track) => Volatile.Read(ref _step[track]);

    /// <summary>A track's position in its own steps since the pattern started, not wrapped to its length (for recording).</summary>
    public double Position(int track) => BitConverter.Int64BitsToDouble(Volatile.Read(ref _position[track]));

    public float Level(int track) => Volatile.Read(ref _level[track]);

    public void Publish(int track, int step, double position)
    {
        Volatile.Write(ref _step[track], step);
        Volatile.Write(ref _position[track], BitConverter.DoubleToInt64Bits(position));
    }

    public void PublishLevel(int track, float level) => Volatile.Write(ref _level[track], level);
}

/// <summary>A note that came in over MIDI, for the UI to record: the track's position when it arrived.</summary>
public readonly record struct GroovePlayedNote(int Track, int Note, float Velocity, bool On, double Position);

/// <summary>UI → audio: the GROOVE player.</summary>
public interface IGrooveHost
{
    GrooveMonitor Monitor { get; }
    bool IsPlaying { get; }
    void Publish(GrooveSnapshot snapshot);
    void Play();
    void Stop();

    /// <summary>Stopped: the pattern PLAY starts with. Playing: queued until the playing pattern ends.</summary>
    void SelectPattern(int pattern);

    /// <summary>Fill conditions pass during the next time round the pattern.</summary>
    void CueFill();

    /// <summary>While true, a step that was just played by hand isn't played again by the sequencer.</summary>
    bool Recording { set; }

    /// <summary>Plays a track by hand (UI thread), whether or not the groove runs.</summary>
    void Key(int track, int note, float velocity, bool on);

    /// <summary>The track MIDI notes play.</summary>
    int MidiTrack { set; }

    /// <summary>A MIDI note for <see cref="MidiTrack"/> (the MIDI thread only).</summary>
    void MidiNote(in EngineCommand note);

    /// <summary>MIDI notes that have arrived since the last call, for recording (UI thread).</summary>
    bool TryTakePlayed(out GroovePlayedNote note);

    /// <summary>
    /// Renders <paramref name="beats"/> beats from the top to a stereo WAV that loops without a
    /// seam: what still rings at the end is mixed back over the start.
    /// </summary>
    RenderJob Export(GrooveSnapshot snapshot, int pattern, double beats, string path, int sampleRate = 48000);
}
