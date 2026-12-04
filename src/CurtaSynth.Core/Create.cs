namespace CurtaSynth.Core;

/// <summary>Something that adds audio to the engine's output (the project player), called on the audio thread.</summary>
public interface IAudioMixIn
{
    /// <summary>Add (don't overwrite) this block's audio. Audio thread: no allocation, no locks.</summary>
    void MixInto(Span<float> left, Span<float> right);
}

public enum LayerType { Off, Sample, Synth }

/// <summary>SAMPLE layers: BED loops the sample continuously; SCATTER fires random one-shots.</summary>
public enum SampleMode { Bed, Scatter }

/// <summary>What a SCATTER hit plays: always the layer's file, or any file in that file's folder.</summary>
public enum ScatterPick { One, Folder }

/// <summary>
/// SYNTH layers: SEQUENCE plays the step sequencer; DRONE holds the project's root (plus chord of
/// step 1); WANDER walks at random over the sequencer's notes (or the key); LIVE loops a
/// recorded performance.
/// </summary>
public enum SynthMode { Sequence, Drone, Wander, Live }

/// <summary>What a layer's mover pushes.</summary>
public enum MotionTarget { Focus, Level, Pan, Cutoff, Pitch, Density, Space, Echo }

public enum MotionShape { Sine, Triangle, Drift, Random }

public enum ChordType { None, Major, Minor, Sus2, Sus4, Major7, Minor7, Dominant7, Fifth, Octave }

public enum ScaleType { Major, Minor, Dorian, Pentatonic, MinorPentatonic }

/// <summary>Scales and chords as semitone offsets.</summary>
public static class Harmony
{
    public static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
    public static readonly string[] ScaleCodes = ["MAJ", "MIN", "DOR", "PENT", "MPENT"];
    public static readonly string[] ChordCodes = ["-", "MAJ", "MIN", "SUS2", "SUS4", "MAJ7", "MIN7", "7", "5", "OCT"];

    private static readonly int[][] Scales =
    [
        [0, 2, 4, 5, 7, 9, 11],
        [0, 2, 3, 5, 7, 8, 10],
        [0, 2, 3, 5, 7, 9, 10],
        [0, 2, 4, 7, 9],
        [0, 3, 5, 7, 10],
    ];

    private static readonly int[][] Chords =
    [
        [0], [0, 4, 7], [0, 3, 7], [0, 2, 7], [0, 5, 7], [0, 4, 7, 11], [0, 3, 7, 10], [0, 4, 7, 10], [0, 7], [0, 12],
    ];

    public static ReadOnlySpan<int> ScaleSteps(ScaleType scale) => Scales[(int)scale];
    public static ReadOnlySpan<int> ChordNotes(ChordType chord) => Chords[(int)chord];

    /// <summary>A note of the scale: degree 0 = root (in octave 4), wrapping into higher/lower octaves.</summary>
    public static int Degree(int root, ScaleType scale, int degree)
    {
        ReadOnlySpan<int> steps = ScaleSteps(scale);
        int octave = (int)Math.Floor(degree / (double)steps.Length);
        int index = degree - octave * steps.Length;
        return 60 + root + octave * 12 + steps[index];
    }

    public static string KeyName(int root, ScaleType scale) => $"{NoteNames[((root % 12) + 12) % 12]} {ScaleCodes[(int)scale]}";
}

/// <summary>Engine → UI telemetry per project layer: a rolling level history (the TRACK page's rough waveforms), step and playback position.</summary>
public sealed class LayerMonitor
{
    public const int Layers = 8, History = 128;

    private readonly float[] _history = new float[Layers * History];
    private readonly int[] _head = new int[Layers];
    private readonly int[] _step = new int[Layers];
    private readonly float[] _position = new float[Layers];
    private readonly float[] _focus = new float[Layers];
    private long _beatTicks; // beats × 1000 since PLAY

    public void Push(int layer, float peak)
    {
        int h = _head[layer];
        _history[layer * History + h] = peak;
        Volatile.Write(ref _head[layer], (h + 1) % History);
    }

    public void Publish(int layer, int step, float position, float focus)
    {
        Volatile.Write(ref _step[layer], step);
        Volatile.Write(ref _position[layer], position);
        Volatile.Write(ref _focus[layer], focus);
    }

    public void PublishBeat(double beat) => Volatile.Write(ref _beatTicks, (long)(beat * 1000));

    /// <summary>Copies a layer's recent levels, oldest first.</summary>
    public void ReadHistory(int layer, Span<float> into)
    {
        int head = Volatile.Read(ref _head[layer]);
        for (int i = 0; i < History && i < into.Length; i++) into[i] = _history[layer * History + (head + i) % History];
    }

    public int Step(int layer) => Volatile.Read(ref _step[layer]);
    public float Position(int layer) => Volatile.Read(ref _position[layer]);
    public float Focus(int layer) => Volatile.Read(ref _focus[layer]);
    public double Beat => Volatile.Read(ref _beatTicks) / 1000.0;
}

/// <summary>
/// The whole CREATE project as the audio side sees it. The UI builds a new snapshot on every
/// edit and publishes it; once published it is never modified (build a new one instead).
/// </summary>
public sealed class ProjectSnapshot
{
    public const int Layers = LayerMonitor.Layers;

    public float Tempo = 120f;
    public int Root;                 // 0 = C
    public ScaleType Scale = ScaleType.Minor;
    public LayerSnapshot?[] Layer = new LayerSnapshot?[Layers];

    public float SpaceDecay = 6f, SpaceSize = 0.8f;
    public int EchoDivision = 8;     // NoteDivisions index (1/8 dotted)
    public float EchoFeedback = 0.45f;
    public float Master = 0.8f;
}

public sealed class LayerSnapshot
{
    public const int Movers = 4, MaxChordNotes = 4;

    /// <summary>16 bars of 1/16 steps.</summary>
    public const int MaxSteps = 256;

    /// <summary>The longest a step's note may hold, in steps (a tie over the following steps).</summary>
    public const float MaxGate = 16f;

    public LayerType Type;
    public bool Mute;
    public float Level = 0.8f, Focus = 1f, Pan, Cutoff = 20000f, Space = 0.2f, Echo, Pitch;

    // SAMPLE
    public PreviewClip? Sample;
    public SampleMode SampleMode;
    public float Density = 20f, PitchRandom, PanRandom = 0.5f, LevelRandom = 0.3f; // density: hits per minute
    public ScatterPick Pick;
    public PreviewClip[] Variants = [];   // FOLDER: the decoded files of the sample's folder (the sample among them)

    // SYNTH: the patch as engine commands. A new array means a new patch (a fresh synth is built for it).
    public EngineCommand[]? Patch;
    public SynthMode SynthMode;
    public int Length = 16, Division = 12;   // steps, NoteDivisions index (1/16)
    public float Gate = 0.5f;               // fraction of a step, for steps whose own Gate is 0
    public StepSnapshot[] Steps = new StepSnapshot[MaxSteps];

    // WANDER: a random walk over the ON steps' notes (or the project's key when none are on).
    public float WanderChance = 0.7f;   // 0..1: chance of a note at each free step (else a rest)
    public float WanderMove = 0.3f;     // 0..1: how far it may jump along the notes (0 = neighbours, 1 = anywhere)
    public int WanderHold = 2;          // steps each note lasts
    public float WanderOctave = 0.15f;  // 0..1: chance of a note jumping an octave up or down

    // LIVE: a loop of LiveBeats beats; recorded notes, by start (beats into the loop).
    public float LiveBeats = 16f;
    public LiveNote[] LiveNotes = [];

    public MoverSnapshot[] Mover = new MoverSnapshot[Movers];
}

public struct MoverSnapshot
{
    public MotionTarget Target;
    public MotionShape Shape;
    public float Period;   // seconds per cycle
    public float Depth;    // −1..1 (0 = off)
}

public struct StepSnapshot
{
    public bool On;
    public int Note;              // MIDI note
    public ChordType Chord;
    public float Probability;     // 0..1
    public bool RandomNote;       // pick a note from the project scale instead
    public float Velocity;
    public float Gate;            // how long the note holds, in steps (above 1 it ties over the next steps); 0 = the layer's GATE
}

/// <summary>One recorded note of a LIVE layer: beats into the loop, length in beats.</summary>
public readonly record struct LiveNote(float Start, float Length, int Note, float Velocity);

/// <summary>How to export a project: a stereo float WAV of <see cref="Seconds"/>, optionally loop-ready and with stems.</summary>
/// <param name="Seamless">Wrap the end back onto the start (crossfaded continuation), so the file loops without a seam.</param>
/// <param name="Stems">Also write one file per layer next to the mix ("NAME 1 LAYER.wav"…).</param>
public sealed record ProjectExportRequest(string Path, double Seconds, bool Seamless, bool Stems, int SampleRate = 48000);

/// <summary>UI → audio: the CREATE project player (transport, live updates, telemetry and export).</summary>
public interface IProjectHost
{
    LayerMonitor Monitor { get; }
    bool IsPlaying { get; }
    void Publish(ProjectSnapshot snapshot);
    void Play();
    void Stop();
    RenderJob Export(ProjectSnapshot snapshot, ProjectExportRequest request);

    /// <summary>
    /// Plays a note (NoteOn/NoteOff command) on a layer, from the UI thread (the keyboard in CREATE):
    /// a SYNTH layer's own synth, or a SAMPLE layer's sample pitched across the keys (C4 = as recorded).
    /// </summary>
    void SendNote(int layer, in EngineCommand note);
}
