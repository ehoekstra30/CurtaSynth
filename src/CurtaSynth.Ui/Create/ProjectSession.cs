using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Ui.Patches;

namespace CurtaSynth.Ui.Create;

/// <summary>
/// The open CREATE project: the editable <see cref="ProjectFile"/>, which layer is selected,
/// loading/saving, and turning every edit into a fresh <see cref="ProjectSnapshot"/> for the
/// audio side. Samples decode in the background; patches become engine commands once per
/// assignment (so editing a layer's level doesn't rebuild its synth).
/// </summary>
public sealed class ProjectSession
{
    private readonly IProjectHost? _host;
    private readonly ContentLibrary _content;
    private readonly PatchRegistry _registry;
    private readonly Dictionary<string, SampleSource?> _samples = [];
    private readonly Dictionary<string, Task<SampleSource?>> _loading = [];
    private readonly PatchFile?[] _patchOf = new PatchFile?[ProjectSnapshot.Layers];
    private readonly EngineCommand[]?[] _commands = new EngineCommand[]?[ProjectSnapshot.Layers];
    private string _savedJson;

    public ProjectSession(IProjectHost? host, ContentLibrary content, PatchRegistry registry, PatchLibrary patches)
    {
        _host = host;
        _content = content;
        _registry = registry;
        Patches = patches;
        Directory = content.Root is { } root ? System.IO.Path.Combine(root, "Projects") : null;
        Project = ProjectFile.New();
        _savedJson = Project.ToJson();
        Publish();
    }

    public ProjectFile Project { get; private set; }
    public PatchLibrary Patches { get; }
    public SampleLibrary? Library => _content.Library;
    public string? Directory { get; }

    /// <summary>Exports go into the library (Samples/Exports), so they can be browsed, previewed and reused.</summary>
    public string? ExportDirectory => _content.Library is { } l ? System.IO.Path.Combine(l.Directory, "Exports") : null;

    public int Selected { get; private set; }
    public LayerFile Layer => Project.Layers[Selected];

    /// <summary>Bumped when the selection or the whole project changes, so pages re-read their knobs.</summary>
    public int Version { get; private set; }

    public string? Notice { get; set; }
    public bool IsPlaying => _host?.IsPlaying ?? false;
    public LayerMonitor? Monitor => _host?.Monitor;
    public RenderJob? Export { get; private set; }
    public bool IsModified => Project.ToJson() != _savedJson;

    public void Select(int layer)
    {
        int next = Math.Clamp(layer, 0, ProjectSnapshot.Layers - 1);
        if (next == Selected) return;
        Selected = next;
        Version++;
    }

    /// <summary>
    /// Where the keyboard plays in CREATE: the selected layer (heard through its focus, tone and
    /// sends): a SYNTH layer's own synth, or a SAMPLE layer's sample across the keys. Null (the
    /// live synth) only when the selected layer is OFF.
    /// </summary>
    public bool KeysPlayLayer => _host is not null && Layer.Type != LayerType.Off;

    public Action<EngineCommand>? KeyboardTarget()
    {
        if (_host is not { } host || !KeysPlayLayer) return null;
        int layer = Selected;
        return c =>
        {
            host.SendNote(layer, c);
            if (Recording && layer == _recordLayer) Capture(c);
        };
    }

    public void TogglePlay()
    {
        if (_host is null) return;
        if (_host.IsPlaying)
        {
            _host.Stop();
            StopRecording();
        }
        else _host.Play();
    }

    // ---- LIVE recording -------------------------------------------------------------------------

    /// <summary>Whether keys played on the recording layer are being added to its LIVE loop.</summary>
    public bool Recording { get; private set; }

    /// <summary>The layer being recorded into.</summary>
    public int RecordLayer => _recordLayer;

    private int _recordLayer;
    private readonly double[] _pressBeat = new double[128];
    private readonly float[] _pressVelocity = new float[128];
    private readonly bool[] _pressed = new bool[128];

    /// <summary>
    /// REC on the LIVE page: starts adding what the keyboard plays on the selected LIVE layer to
    /// its loop (overdub; the scene starts playing if it wasn't), or stops.
    /// </summary>
    public void ToggleRecord()
    {
        if (Recording)
        {
            StopRecording();
            return;
        }
        if (_host is null || Layer is not { Type: LayerType.Synth, SynthMode: SynthMode.Live }) return;
        _recordLayer = Selected;
        Array.Clear(_pressed);
        Recording = true;
        if (!_host.IsPlaying) _host.Play();
        Version++;
    }

    private void StopRecording()
    {
        if (!Recording) return;
        Recording = false;
        Array.Clear(_pressed); // notes still held aren't kept: they never ended
        Version++;
    }

    /// <summary>A key on the recording layer: note its beat at the press, and add the note at the release.</summary>
    private void Capture(in EngineCommand c)
    {
        if (_host is null || (uint)c.Note >= 128) return;
        double beat = _host.Monitor.Beat;
        if (c.Type == EngineCommandType.NoteOn)
        {
            _pressed[c.Note] = true;
            _pressBeat[c.Note] = beat;
            _pressVelocity[c.Note] = c.Value;
        }
        else if (c.Type == EngineCommandType.NoteOff && _pressed[c.Note])
        {
            _pressed[c.Note] = false;
            AddLiveNote(_recordLayer, _pressBeat[c.Note], beat - _pressBeat[c.Note], c.Note, _pressVelocity[c.Note]);
        }
    }

    /// <summary>Adds a played note to a LIVE layer's loop: quantized (start only) and wrapped into the loop.</summary>
    public void AddLiveNote(int layer, double startBeat, double lengthBeats, int note, float velocity)
    {
        LayerFile l = Project.Layers[layer];
        if (l.LiveNotes.Count >= LayerFile.MaxLiveNotes) return;
        double loop = l.LiveBars * 4.0;
        double grid = LayerFile.LiveQuantizeBeats[l.LiveQuantize];
        if (grid > 0) startBeat = Math.Round(startBeat / grid) * grid;
        double start = ((startBeat % loop) + loop) % loop;
        l.LiveNotes.Add(new LiveNoteFile
        {
            Start = (float)start,
            Length = (float)Math.Clamp(lengthBeats, 0.05, loop),
            Note = note,
            Velocity = velocity,
        });
        Changed();
    }

    /// <summary>Erases the selected layer's recording.</summary>
    public void ClearLive()
    {
        Layer.LiveNotes.Clear();
        Changed();
        Version++;
    }

    // ---- sources ------------------------------------------------------------------------------

    /// <summary>Puts a library file on the selected layer (decoded in the background).</summary>
    public void SetSample(string? file)
    {
        Layer.Sample = file;
        if (file is not null) Request(file);
        RequestVariants(Layer);
        Changed();
    }

    /// <summary>Most files one SCATTER layer picks among (PICK FOLDER), so a huge folder can't fill memory.</summary>
    public const int MaxVariants = 32;

    /// <summary>
    /// The files a SCATTER layer with PICK FOLDER plays: those in its sample's folder (not subfolders),
    /// in name order, at most <see cref="MaxVariants"/>, always including the sample itself.
    /// </summary>
    public IReadOnlyList<string> VariantFiles(LayerFile layer)
    {
        if (layer.Sample is not { } file || _content.Library is not { } library) return [];
        int slash = file.LastIndexOf('/');
        string folder = slash < 0 ? "" : file[..slash];
        var files = library.FilesIn(folder).Order(StringComparer.OrdinalIgnoreCase).Take(MaxVariants).ToList();
        if (!files.Contains(file))
        {
            if (files.Count == MaxVariants) files[^1] = file;
            else files.Add(file);
        }
        return files;
    }

    /// <summary>Starts decoding a layer's folder files when it picks among them.</summary>
    public void RequestVariants(LayerFile layer)
    {
        if (layer.Type != LayerType.Sample || layer.Pick != ScatterPick.Folder) return;
        foreach (string f in VariantFiles(layer)) Request(f);
    }

    private static PreviewClip Clip(SampleSource s) => new(s.Left ?? s.Data, s.Right, s.SampleRate);

    public void SetPatch(PatchEntry? entry)
    {
        Layer.Patch = entry is null ? null : Patches.Read(entry);
        Layer.PatchName = entry is null ? null : $"{entry.Bank}/{entry.Name}";
        Changed();
    }

    /// <summary>The decoded sample for a layer, or null (none, still loading, or missing).</summary>
    public SampleSource? SampleOf(LayerFile layer) =>
        layer.Sample is { } f && _samples.TryGetValue(f, out SampleSource? s) ? s : null;

    public IEnumerable<LayerFile> Layers() => Project.Layers;

    /// <summary>The layer's sample (or, PICK FOLDER, any of its folder's files) is still decoding.</summary>
    public bool IsLoading(LayerFile layer) =>
        layer.Sample is { } f && (_loading.ContainsKey(f) ||
            layer.Pick == ScatterPick.Folder && layer.Type == LayerType.Sample && VariantFiles(layer).Any(_loading.ContainsKey));

    private void Request(string file)
    {
        if (_samples.ContainsKey(file) || _loading.ContainsKey(file) || _content.Library is not { } library) return;
        _loading[file] = library.LoadAsync(file);
    }

    /// <summary>Once a frame: pick up finished decodes and exports.</summary>
    public void Update()
    {
        if (_loading.Count > 0)
        {
            bool any = false;
            foreach (var (file, task) in _loading.ToList())
            {
                if (!task.IsCompleted) continue;
                _loading.Remove(file);
                _samples[file] = task.IsCompletedSuccessfully ? task.Result : null;
                if (_samples[file] is null) Notice = $"MISSING {System.IO.Path.GetFileNameWithoutExtension(file).ToUpperInvariant()}";
                any = true;
            }
            if (any) Publish();
        }
        if (Export is { IsDone: true } job)
        {
            Notice = job.Error is null ? $"EXPORTED {System.IO.Path.GetFileNameWithoutExtension(job.Path).ToUpperInvariant()}" : "EXPORT FAILED";
            if (job.Error is null) _content.Library?.Rescan();
            Export = null;
        }
    }

    // ---- edits → audio --------------------------------------------------------------------------

    /// <summary>Call after editing <see cref="Project"/>: sends the new state to the player.</summary>
    public void Changed() => Publish();

    private void Publish() => _host?.Publish(BuildSnapshot());

    public ProjectSnapshot BuildSnapshot()
    {
        ProjectFile p = Project;
        var s = new ProjectSnapshot
        {
            Tempo = p.Tempo, Root = p.Root, Scale = p.Scale, SpaceDecay = p.SpaceDecay,
            EchoDivision = p.EchoDivision, EchoFeedback = p.EchoFeedback, Master = p.Master,
        };
        for (int i = 0; i < ProjectSnapshot.Layers; i++)
        {
            LayerFile l = p.Layers[i];
            if (l.Type == LayerType.Off) continue;
            var snap = new LayerSnapshot
            {
                Type = l.Type, Mute = l.Mute, Level = l.Level, Focus = l.Focus, Pan = l.Pan, Cutoff = l.Cutoff,
                Space = l.Space, Echo = l.Echo, Pitch = l.Pitch,
                SampleMode = l.SampleMode, Density = l.Density, PitchRandom = l.PitchRandom, PanRandom = l.PanRandom, LevelRandom = l.LevelRandom,
                SynthMode = l.SynthMode, Length = l.Length, Division = l.Division, Gate = l.Gate,
                WanderChance = l.WanderChance, WanderMove = l.WanderMove, WanderHold = l.WanderHold, WanderOctave = l.WanderOctave,
                LiveBeats = l.LiveBars * 4f,
                LiveNotes = [.. l.LiveNotes.Select(n => new LiveNote(n.Start, n.Length, n.Note, n.Velocity))],
            };
            if (l.Type == LayerType.Sample && SampleOf(l) is { } sample)
                snap.Sample = Clip(sample);
            snap.Pick = l.Pick;
            if (l.Type == LayerType.Sample && l.Pick == ScatterPick.Folder)
                snap.Variants = [.. VariantFiles(l).Select(f => _samples.GetValueOrDefault(f)).OfType<SampleSource>().Select(Clip)];
            if (l.Type == LayerType.Synth) snap.Patch = CommandsFor(i, l.Patch);
            for (int k = 0; k < LayerSnapshot.MaxSteps; k++)
            {
                StepFile st = l.Steps[k];
                snap.Steps[k] = new StepSnapshot
                {
                    On = st.On, Note = st.Note, Chord = st.Chord, Probability = st.Probability, RandomNote = st.RandomNote, Velocity = st.Velocity, Gate = st.Gate,
                };
            }
            for (int m = 0; m < LayerSnapshot.Movers; m++)
            {
                MoverFile mv = l.Movers[m];
                snap.Mover[m] = new MoverSnapshot { Target = mv.Target, Shape = mv.Shape, Period = mv.Period, Depth = mv.Depth };
            }
            s.Layer[i] = snap;
        }
        return s;
    }

    /// <summary>The layer's patch as engine commands; the same array until the patch changes (so its synth isn't rebuilt).</summary>
    private EngineCommand[] CommandsFor(int layer, PatchFile? patch)
    {
        if (_commands[layer] is { } cached && ReferenceEquals(_patchOf[layer], patch)) return cached;
        int[] live = _registry.Snapshot(); // borrow the registry to translate the file, then put the live synth back
        try
        {
            if (patch is not null) _registry.Apply(patch);
            else _registry.Apply(new PatchFile());
            _commands[layer] = [.. _registry.Commands()];
        }
        finally
        {
            _registry.Restore(live);
        }
        _patchOf[layer] = patch;
        return _commands[layer]!;
    }

    // ---- files ---------------------------------------------------------------------------------

    public IReadOnlyList<string> SavedProjects() =>
        Directory is { } d && System.IO.Directory.Exists(d)
            ? System.IO.Directory.GetFiles(d, "*.json").Select(f => System.IO.Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal).ToList()
            : [];

    public void New()
    {
        Replace(ProjectFile.New());
        Notice = "NEW SCENE";
    }

    public bool Load(string name)
    {
        if (Directory is null) return false;
        try
        {
            Replace(ProjectFile.FromJson(File.ReadAllText(System.IO.Path.Combine(Directory, name + ".json"))));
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
        if (Directory is null) return false;
        name = PatchLibrary.CleanName(name);
        if (name.Length == 0) return false;
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            Project.Name = name;
            string json = Project.ToJson();
            File.WriteAllText(System.IO.Path.Combine(Directory, name + ".json"), json);
            _savedJson = json;
            Notice = $"SAVED {name}";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = "COULDN'T SAVE";
            return false;
        }
    }

    private void Replace(ProjectFile project)
    {
        _host?.Stop();
        Project = project;
        _savedJson = project.ToJson();
        Array.Clear(_patchOf);
        Array.Clear(_commands);
        foreach (LayerFile l in project.Layers)
        {
            if (l.Sample is { } f) Request(f);
            RequestVariants(l);
        }
        Selected = 0;
        Version++;
        Publish();
    }

    // ---- export --------------------------------------------------------------------------------

    public string? ExportPath => ExportDirectory is { } d ? System.IO.Path.Combine(d, Project.Name + ".wav") : null;

    public bool StartExport()
    {
        if (_host is null || ExportPath is not { } path || Export is not null) return false;
        if (Layers().Any(l => l.Type == LayerType.Sample && IsLoading(l))) // only the scene's own samples; browsing may load others
        {
            Notice = "WAIT: SAMPLES LOADING";
            return false;
        }
        Export = _host.Export(BuildSnapshot(), new ProjectExportRequest(path, Project.Seconds(Project.ExportBars), Project.Seamless, Project.Stems));
        Notice = null;
        return true;
    }
}
