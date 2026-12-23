using CurtaSynth.Content;
using CurtaSynth.Core;

namespace CurtaSynth.Engine.Create;

/// <summary>
/// The engine side of CREATE: owns the <see cref="ProjectPlayer"/> that the live engine mixes
/// in, builds a synth for each SYNTH layer's patch (on the UI thread, when the patch changes),
/// and exports projects on a worker thread with their own player and synths.
/// </summary>
public sealed class ProjectHost : IProjectHost
{
    private const int Block = 512;
    private const double MaxCrossfadeSeconds = 4;

    private readonly ContentLibrary _content;
    private readonly int _rate;
    private readonly ProjectPlayer _player;
    private readonly SynthEngine?[] _synths = new SynthEngine?[ProjectSnapshot.Layers];
    private readonly EngineCommand[]?[] _patches = new EngineCommand[]?[ProjectSnapshot.Layers];

    public ProjectHost(int sampleRate, ContentLibrary content)
    {
        _rate = sampleRate;
        _content = content;
        _player = new ProjectPlayer(sampleRate);
    }

    /// <summary>What the live engine mixes in: <c>engine.MixIn = host.MixIn</c>.</summary>
    public IAudioMixIn MixIn => _player;

    public LayerMonitor Monitor => _player.Monitor;
    public bool IsPlaying => _player.IsPlaying;
    public void Play() => _player.Play();
    public void Stop() => _player.Stop();

    private readonly int[] _held = new int[ProjectSnapshot.Layers];

    public void SendNote(int layer, in EngineCommand note)
    {
        if ((uint)layer >= ProjectSnapshot.Layers) return;
        if (_synths[layer] is not { } synth)
        {
            // Not a SYNTH layer: the player plays the key on the layer's sample (if it is a SAMPLE layer).
            if (note.Type is EngineCommandType.NoteOn or EngineCommandType.NoteOff)
                _player.Key(layer, note.Note, note.Value, note.Type == EngineCommandType.NoteOn);
            return;
        }
        // UI thread → the synth's command queue (its single producer is the UI; the player uses the realtime queue).
        synth.Send(note);
        if (note.Type == EngineCommandType.NoteOn) _held[layer]++;
        else if (note.Type == EngineCommandType.NoteOff) _held[layer] = Math.Max(0, _held[layer] - 1);
        _player.SetHeld(layer, _held[layer] > 0); // keep it rendering while keys are down, even when stopped
    }

    public void Publish(ProjectSnapshot snapshot)
    {
        for (int i = 0; i < ProjectSnapshot.Layers; i++)
        {
            EngineCommand[]? patch = snapshot.Layer[i] is { Type: LayerType.Synth } l ? l.Patch : null;
            if (ReferenceEquals(patch, _patches[i])) continue;
            _patches[i] = patch;
            _held[i] = 0; // a new synth: nothing is held on it
            _player.SetHeld(i, false);
            _synths[i] = patch is null ? null : Build(patch, _rate, _content);
        }
        _player.Publish(new ProjectPlayer.Published(snapshot, [.. _synths]));
    }

    internal static SynthEngine Build(EngineCommand[] patch, int rate, ContentLibrary content)
    {
        var engine = new SynthEngine(rate, content);
        foreach (EngineCommand c in patch) // decode the samples the patch plays (on a worker; the bank is shared)
            if (c.Type == EngineCommandType.SetParam && c.Param is ParamId.SmpSource or ParamId.GrSource) content.Samples.Request((int)c.Value);
        var scratch = new float[Block * 2];
        foreach (EngineCommand c in patch)
            while (!engine.Send(c)) engine.Render(scratch, 2); // not rendering live yet: drain if the queue fills
        return engine;
    }

    public RenderJob Export(ProjectSnapshot snapshot, ProjectExportRequest request)
    {
        var job = new RenderJob(request.Path);
        job.Task = Task.Run(() =>
        {
            try
            {
                int passes = 1 + (request.Stems ? CountLayers(snapshot) : 0), pass = 0;
                Directory.CreateDirectory(Path.GetDirectoryName(request.Path)!);
                WavFile.WriteFloat(request.Path, Render(snapshot, request, -1, p => job.Report(0.99f * (pass + p) / passes)), 2, request.SampleRate);
                if (request.Stems)
                {
                    for (int i = 0; i < ProjectSnapshot.Layers; i++)
                    {
                        if (snapshot.Layer[i] is not { Type: not LayerType.Off }) continue;
                        pass++;
                        WavFile.WriteFloat(StemPath(request.Path, i), Render(snapshot, request, i, p => job.Report(0.99f * (pass + p) / passes)), 2, request.SampleRate);
                    }
                }
                job.Report(1f);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                job.Fail(ex.Message);
            }
        });
        return job;
    }

    public static string StemPath(string mixPath, int layer) =>
        Path.Combine(Path.GetDirectoryName(mixPath)!, $"{Path.GetFileNameWithoutExtension(mixPath)} LAYER {layer + 1}.wav");

    private static int CountLayers(ProjectSnapshot s) => s.Layer.Count(l => l is { Type: not LayerType.Off });

    /// <summary>
    /// Renders the project from the top with its own player and synths. Returns interleaved stereo.
    /// Seamless: renders past the end and crossfades that continuation over the start, so the last
    /// sample flows into the first (reverb tails included).
    /// </summary>
    public float[] Render(ProjectSnapshot snapshot, ProjectExportRequest request, int solo = -1, Action<float>? progress = null)
    {
        int rate = request.SampleRate;
        var player = new ProjectPlayer(rate) { Solo = solo };
        var synths = new SynthEngine?[ProjectSnapshot.Layers];
        for (int i = 0; i < synths.Length; i++)
            if (snapshot.Layer[i] is { Type: LayerType.Synth, Patch: { } patch }) synths[i] = Build(patch, rate, _content);
        player.Publish(new ProjectPlayer.Published(snapshot, synths));
        player.Play();

        int length = (int)(request.Seconds * rate);
        int fade = request.Seamless ? (int)(Math.Min(MaxCrossfadeSeconds, request.Seconds / 4) * rate) : 0;
        int total = length + fade;
        var all = new float[total * 2];
        var l = new float[Block];
        var r = new float[Block];
        for (int done = 0; done < total; done += Block)
        {
            int n = Math.Min(Block, total - done);
            Array.Clear(l);
            Array.Clear(r);
            player.MixInto(l.AsSpan(0, n), r.AsSpan(0, n));
            for (int i = 0; i < n; i++)
            {
                all[(done + i) * 2] = l[i];
                all[(done + i) * 2 + 1] = r[i];
            }
            progress?.Invoke(done / (float)total);
        }

        var output = new float[length * 2];
        Array.Copy(all, output, output.Length);
        for (int i = 0; i < fade; i++)
        {
            // Equal-power: the start fades in under the continuation of the end.
            double t = (i + 0.5) / fade;
            float fadeIn = (float)Math.Sin(t * Math.PI / 2), fadeOut = (float)Math.Cos(t * Math.PI / 2);
            for (int c = 0; c < 2; c++)
                output[i * 2 + c] = output[i * 2 + c] * fadeIn + all[(length + i) * 2 + c] * fadeOut;
        }
        for (int i = 0; i < output.Length; i++) output[i] = MathF.Tanh(output[i]);
        return output;
    }
}
