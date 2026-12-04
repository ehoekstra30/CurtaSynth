using System.Text.Json;
using System.Text.Json.Serialization;
using CurtaSynth.Core;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui.Create;

/// <summary>
/// A CREATE project on disk (Projects/NAME.json). Samples are stored as paths inside the
/// library's Samples folder; synth patches are embedded (so a project keeps sounding the same
/// when the patch is later edited or deleted) along with where they came from.
/// </summary>
public sealed class ProjectFile
{
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;
    public string Name { get; set; } = "NEW SCENE";
    public float Tempo { get; set; } = 90f;
    public int Root { get; set; } = 9;                 // A
    public ScaleType Scale { get; set; } = ScaleType.Minor;
    public float SpaceDecay { get; set; } = 6f;
    public int EchoDivision { get; set; } = 8;        // 1/8.
    public float EchoFeedback { get; set; } = 0.45f;
    public float Master { get; set; } = 0.8f;

    // Export
    public int ExportBars { get; set; } = 16;
    public bool Seamless { get; set; } = true;
    public bool Stems { get; set; }

    public List<LayerFile> Layers { get; set; } = [];

    /// <summary>Always 8 layers, however many the file had.</summary>
    public void Normalize()
    {
        while (Layers.Count < ProjectSnapshot.Layers) Layers.Add(new LayerFile());
        if (Layers.Count > ProjectSnapshot.Layers) Layers.RemoveRange(ProjectSnapshot.Layers, Layers.Count - ProjectSnapshot.Layers);
        foreach (LayerFile l in Layers) l.Normalize();
    }

    public double Seconds(int bars) => bars * 4 * 60.0 / Tempo;

    /// <summary>The project as JSON. Untouched steps at the end of each layer are left out (loading pads them back).</summary>
    public string ToJson()
    {
        foreach (LayerFile l in Layers) l.TrimSteps();
        try
        {
            return JsonSerializer.Serialize(this, ProjectJson.Default.ProjectFile);
        }
        finally
        {
            foreach (LayerFile l in Layers) l.Normalize();
        }
    }

    public static ProjectFile FromJson(string json)
    {
        ProjectFile file = JsonSerializer.Deserialize(json, ProjectJson.Default.ProjectFile) ?? throw new InvalidDataException("Empty project.");
        if (file.Format > CurrentFormat) throw new InvalidDataException($"Project format {file.Format} is newer than this CurtaSynth.");
        file.Normalize();
        return file;
    }

    public static ProjectFile New()
    {
        var p = new ProjectFile();
        p.Normalize();
        return p;
    }
}

public sealed class LayerFile
{
    public LayerType Type { get; set; }
    public bool Mute { get; set; }
    public float Level { get; set; } = 0.8f;
    public float Focus { get; set; } = 1f;
    public float Pan { get; set; }
    public float Cutoff { get; set; } = 20000f;
    public float Space { get; set; } = 0.25f;
    public float Echo { get; set; }
    public float Pitch { get; set; }        // semitones

    // SAMPLE
    public string? Sample { get; set; }     // path inside Samples/
    public SampleMode SampleMode { get; set; }
    public float Density { get; set; } = 12f;
    public float PitchRandom { get; set; }
    public float PanRandom { get; set; } = 0.6f;
    public float LevelRandom { get; set; } = 0.4f;
    public ScatterPick Pick { get; set; }   // SCATTER: this file, or any file in its folder

    // SYNTH
    public string? PatchName { get; set; }  // "BANK/NAME", for display
    public PatchFile? Patch { get; set; }
    public SynthMode SynthMode { get; set; }
    public int Length { get; set; } = 16;
    public int Division { get; set; } = 12; // 1/16
    public float Gate { get; set; } = 0.5f;  // before per-step gates: every step's gate; now the gate new steps start with
    public List<StepFile> Steps { get; set; } = [];

    // WANDER (see LayerSnapshot)
    public float WanderChance { get; set; } = 0.7f;
    public float WanderMove { get; set; } = 0.3f;
    public int WanderHold { get; set; } = 2;
    public float WanderOctave { get; set; } = 0.15f;

    // LIVE: a loop of LiveBars bars holding what was played into it.
    public int LiveBars { get; set; } = 4;
    public int LiveQuantize { get; set; } = 1; // index into LiveQuantizeBeats: OFF, 1/16, 1/8, 1/4
    public List<LiveNoteFile> LiveNotes { get; set; } = [];

    /// <summary>Recording grid in beats for each LiveQuantize setting (0 = as played).</summary>
    public static readonly float[] LiveQuantizeBeats = [0f, 0.25f, 0.5f, 1f];
    public static readonly string[] LiveQuantizeNames = ["OFF", "1/16", "1/8", "1/4"];
    public const int MaxLiveNotes = 512;

    public List<MoverFile> Movers { get; set; } = [];

    public void Normalize()
    {
        while (Steps.Count < LayerSnapshot.MaxSteps) Steps.Add(new StepFile());
        if (Steps.Count > LayerSnapshot.MaxSteps) Steps.RemoveRange(LayerSnapshot.MaxSteps, Steps.Count - LayerSnapshot.MaxSteps);
        while (Movers.Count < LayerSnapshot.Movers) Movers.Add(new MoverFile());
        if (Movers.Count > LayerSnapshot.Movers) Movers.RemoveRange(LayerSnapshot.Movers, Movers.Count - LayerSnapshot.Movers);
        Length = Math.Clamp(Length, 1, LayerSnapshot.MaxSteps);
        Gate = Math.Clamp(Gate, 0.05f, 1f);
        foreach (StepFile st in Steps) st.Gate = st.Gate <= 0 ? Gate : Math.Clamp(st.Gate, 0.05f, LayerSnapshot.MaxGate);
        WanderHold = Math.Clamp(WanderHold, 1, 16);
        LiveBars = Math.Clamp(LiveBars, 1, 16);
        LiveQuantize = Math.Clamp(LiveQuantize, 0, LiveQuantizeBeats.Length - 1);
        if (LiveNotes.Count > MaxLiveNotes) LiveNotes.RemoveRange(MaxLiveNotes, LiveNotes.Count - MaxLiveNotes);
    }

    /// <summary>Drops trailing steps that are still as new (for a smaller file); <see cref="Normalize"/> restores them.</summary>
    public void TrimSteps()
    {
        int n = Steps.Count;
        while (n > 0 && Steps[n - 1].IsBlank(Gate)) n--;
        Steps.RemoveRange(n, Steps.Count - n);
    }

    /// <summary>The steps from <paramref name="from"/> (length <paramref name="count"/>) copied over the ones at <paramref name="to"/>.</summary>
    public void CopySteps(int from, int to, int count)
    {
        for (int i = 0; i < count && to + i < Steps.Count; i++) Steps[to + i] = Steps[from + i].Clone();
    }

    /// <summary>A short name for lists: the sample's file name, the patch name, or EMPTY.</summary>
    public string Title => Type switch
    {
        LayerType.Sample when Sample is not null => Path.GetFileNameWithoutExtension(Sample).ToUpperInvariant(),
        LayerType.Synth when PatchName is not null => PatchName[(PatchName.LastIndexOf('/') + 1)..],
        LayerType.Sample => "NO SAMPLE",
        LayerType.Synth => "INIT",
        _ => "EMPTY",
    };
}

public sealed class StepFile
{
    public bool On { get; set; }
    public int Note { get; set; } = 57;     // A3
    public ChordType Chord { get; set; }
    public float Probability { get; set; } = 1f;
    public bool RandomNote { get; set; }
    public float Velocity { get; set; } = 0.8f;
    public float Gate { get; set; }          // in steps (above 1 ties over the next steps); 0 in older files = the layer's Gate

    public StepFile Clone() => (StepFile)MemberwiseClone();

    /// <summary>Off, and every setting as a new step has it (with the layer's <paramref name="gate"/>).</summary>
    public bool IsBlank(float gate) =>
        !On && Note == 57 && Chord == ChordType.None && Probability == 1f && !RandomNote && Velocity == 0.8f && Gate == gate;
}

/// <summary>A recorded note of a LIVE layer: Start and Length in beats (Start within the loop).</summary>
public sealed class LiveNoteFile
{
    public float Start { get; set; }
    public float Length { get; set; } = 0.25f;
    public int Note { get; set; } = 60;
    public float Velocity { get; set; } = 0.8f;
}

public sealed class MoverFile
{
    public MotionTarget Target { get; set; }
    public MotionShape Shape { get; set; } = MotionShape.Drift;
    public float Period { get; set; } = 30f;
    public float Depth { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ProjectFile))]
internal sealed partial class ProjectJson : JsonSerializerContext;
