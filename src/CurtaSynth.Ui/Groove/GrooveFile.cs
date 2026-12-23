using System.Text.Json;
using System.Text.Json.Serialization;
using CurtaSynth.Core;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui.Groove;

/// <summary>
/// A groove on disk (Grooves/NAME.json) and in the editor: one kit of 8 tracks, 16 patterns
/// that play it, and the mix bus. Settings are stored by <see cref="GrooveParam"/> name with
/// engine values, so knob ranges may change. Samples are paths inside Samples/; patches are
/// embedded, as in CREATE. Only steps that hold something are written.
/// </summary>
public sealed class GrooveFile
{
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;
    public string Name { get; set; } = "NEW GROOVE";
    public float Tempo { get; set; } = 120f;
    public float Swing { get; set; } = 0.5f;
    public float SpaceDecay { get; set; } = 1.8f;
    public float SpaceSize { get; set; } = 0.6f;
    public int EchoDivision { get; set; } = 8;
    public float EchoFeedback { get; set; } = 0.4f;
    public float Compress { get; set; } = 0.3f;
    public float Duck { get; set; }
    public float Master { get; set; } = 0.8f;
    public int ExportLoops { get; set; } = 1;
    public List<GrooveTrackFile> Tracks { get; set; } = [];
    public List<GroovePatternFile> Patterns { get; set; } = [];
    public List<int> Chain { get; set; } = [];
    public bool ChainOn { get; set; }

    public void Normalize()
    {
        Fit(Tracks, GrooveSnapshot.Tracks);
        Fit(Patterns, GrooveSnapshot.Patterns);
        foreach (GroovePatternFile p in Patterns) p.Normalize();
        Tempo = Math.Clamp(Tempo, 30f, 300f);
        Swing = Math.Clamp(Swing, 0.5f, 0.75f);
        ExportLoops = Math.Clamp(ExportLoops, 1, 16);
        Chain.RemoveAll(p => p is < 0 or >= GrooveSnapshot.Patterns);
        if (Chain.Count > GrooveSnapshot.MaxChain) Chain.RemoveRange(GrooveSnapshot.MaxChain, Chain.Count - GrooveSnapshot.MaxChain);
    }

    internal static void Fit<T>(List<T> list, int count) where T : new()
    {
        while (list.Count < count) list.Add(new T());
        if (list.Count > count) list.RemoveRange(count, list.Count - count);
    }

    public string ToJson() => JsonSerializer.Serialize(this, GrooveJson.Default.GrooveFile);

    public static GrooveFile FromJson(string json)
    {
        GrooveFile file = JsonSerializer.Deserialize(json, GrooveJson.Default.GrooveFile) ?? throw new InvalidDataException("Empty groove.");
        if (file.Format > CurrentFormat) throw new InvalidDataException($"Groove format {file.Format} is newer than this CurtaSynth.");
        file.Normalize();
        return file;
    }

    internal static bool TryParam(string name, out GrooveParam param) => Enum.TryParse(name, out param) && Enum.IsDefined(param);
}

public sealed class GrooveTrackFile
{
    public GrooveMachine Machine { get; set; }
    public bool Mute { get; set; }
    public string? Sample { get; set; }
    public string? PatchName { get; set; }
    public PatchFile? Patch { get; set; }

    /// <summary>Every setting, indexed by <see cref="GrooveParam"/>.</summary>
    [JsonIgnore]
    public float[] Values { get; private set; } = GrooveMachines.Defaults(GrooveMachine.Kick);

    /// <summary>The settings as stored: by name.</summary>
    public Dictionary<string, float> Params
    {
        get => Enum.GetValues<GrooveParam>().ToDictionary(p => p.ToString(), p => Values[(int)p]);
        set
        {
            Values = GrooveMachines.Defaults(Machine); // Machine is written before Params
            foreach (var (name, v) in value) if (GrooveFile.TryParam(name, out GrooveParam p)) Values[(int)p] = v;
        }
    }

    /// <summary>Switches machine, starting from its own sound but keeping where the track sits in the mix.</summary>
    public void SetMachine(GrooveMachine machine)
    {
        float[] old = Values;
        Machine = machine;
        Values = GrooveMachines.Defaults(machine);
        foreach (GrooveParam keep in (GrooveParam[])[GrooveParam.Level, GrooveParam.Pan, GrooveParam.Space, GrooveParam.Echo])
            Values[(int)keep] = old[(int)keep];
    }

    /// <summary>A short name for lists: the machine, the sample's file name, or the patch.</summary>
    [JsonIgnore]
    public string Title => Machine switch
    {
        GrooveMachine.Sample => Sample is null ? "NO SAMPLE" : Path.GetFileNameWithoutExtension(Sample).ToUpperInvariant().Replace('_', ' '),
        GrooveMachine.Patch => PatchName is null ? "INIT" : PatchName[(PatchName.LastIndexOf('/') + 1)..],
        _ => GrooveMachines.Info(Machine).Name,
    };
}

public sealed class GroovePatternFile
{
    public int Length { get; set; } = 16;
    public List<GrooveLaneFile> Lanes { get; set; } = [];

    public void Normalize()
    {
        GrooveFile.Fit(Lanes, GrooveSnapshot.Tracks);
        Length = Math.Clamp(Length, 1, GrooveSnapshot.MaxSteps);
        foreach (GrooveLaneFile l in Lanes)
        {
            l.Length = Math.Clamp(l.Length, 0, GrooveSnapshot.MaxSteps);
            l.Speed = Math.Clamp(l.Speed, 0, LaneSpeeds.Values.Length - 1);
        }
    }

    [JsonIgnore]
    public bool IsEmpty => Lanes.All(l => l.IsEmpty);

    /// <summary>How many steps a track has: its own length, or the pattern's.</summary>
    public int LengthOf(int track) => Lanes[track].Length > 0 ? Lanes[track].Length : Length;

    public GroovePatternFile Clone() => new() { Length = Length, Lanes = [.. Lanes.Select(l => l.Clone())] };
}

public sealed class GrooveLaneFile
{
    public int Length { get; set; }                       // 0 = as long as the pattern
    public int Speed { get; set; } = LaneSpeeds.Normal;

    [JsonIgnore]
    public GrooveStep[] Steps { get; private set; } = NewSteps();

    private static GrooveStep[] NewSteps() => [.. Enumerable.Range(0, GrooveSnapshot.MaxSteps).Select(_ => new GrooveStep())];

    /// <summary>The steps as stored: only those that hold a trig or locks.</summary>
    public List<GrooveStepFile> Trigs
    {
        get => [.. Steps.Select((s, i) => (s, i)).Where(x => !x.s.IsBlank).Select(x => new GrooveStepFile
            { Step = x.i, On = x.s.On, Locks = x.s.Locks.Count == 0 ? null : x.s.Locks.ToDictionary(l => l.Key.ToString(), l => l.Value) })];
        set
        {
            Steps = NewSteps();
            foreach (GrooveStepFile f in value)
            {
                if ((uint)f.Step >= GrooveSnapshot.MaxSteps) continue;
                GrooveStep s = Steps[f.Step];
                s.On = f.On;
                foreach (var (name, v) in f.Locks ?? []) if (GrooveFile.TryParam(name, out GrooveParam p)) s.Locks[p] = v;
            }
        }
    }

    [JsonIgnore]
    public bool IsEmpty => Steps.All(s => s.IsBlank);

    public GrooveLaneFile Clone() => new() { Length = Length, Speed = Speed, Steps = [.. Steps.Select(s => s.Clone())] };
}

/// <summary>A step in the editor: a trig, its parameter locks, or both.</summary>
public sealed class GrooveStep
{
    public bool On { get; set; }
    public SortedDictionary<GrooveParam, float> Locks { get; private init; } = [];
    public bool IsBlank => !On && Locks.Count == 0;

    public void Clear()
    {
        On = false;
        Locks.Clear();
    }

    public GrooveStep Clone() => new() { On = On, Locks = new(Locks) };
}

public sealed class GrooveStepFile
{
    public int Step { get; set; }
    public bool On { get; set; }
    public Dictionary<string, float>? Locks { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(GrooveFile))]
internal sealed partial class GrooveJson : JsonSerializerContext;
