using System.Collections.Concurrent;
using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Engine.Create;

namespace CurtaSynth.Engine.Groove;

/// <summary>
/// The engine side of GROOVE: owns the player the live engine mixes in, builds a synth for each
/// PATCH track (on the UI thread, when its patch changes), passes keys on, and exports loops on
/// a worker thread with their own player and synths.
/// </summary>
public sealed class GrooveHost(int sampleRate, ContentLibrary content) : IGrooveHost
{
    private const int Block = 512;
    private const double TailSeconds = 10;

    private readonly GroovePlayer _player = new(sampleRate);
    private readonly SynthEngine?[] _synths = new SynthEngine?[GrooveSnapshot.Tracks];
    private readonly EngineCommand[]?[] _patches = new EngineCommand[]?[GrooveSnapshot.Tracks];
    private readonly ConcurrentQueue<GroovePlayedNote> _played = new(); // MIDI thread → UI thread, never the audio thread
    private readonly int[] _midiTrackOf = new int[128];
    private int _midiTrack;

    /// <summary>What the live engine mixes in.</summary>
    public IAudioMixIn MixIn => _player;

    public GrooveMonitor Monitor => _player.Monitor;
    public bool IsPlaying => _player.IsPlaying;
    public void Play() => _player.Play();
    public void Stop() => _player.Stop();
    public void SelectPattern(int pattern) => _player.Select(pattern);
    public void CueFill() => _player.CueFill();
    public bool Recording { set => _player.Recording = value; }
    public void Key(int track, int note, float velocity, bool on) => _player.Key(track, note, velocity, on, midi: false);
    public int MidiTrack { set => Volatile.Write(ref _midiTrack, value); }

    public void MidiNote(in EngineCommand note)
    {
        if ((uint)note.Note >= 128 || note.Type is not (EngineCommandType.NoteOn or EngineCommandType.NoteOff)) return;
        bool on = note.Type == EngineCommandType.NoteOn;
        // The key goes up on the track it went down on, even if another is selected by then.
        int track = on ? _midiTrackOf[note.Note] = Volatile.Read(ref _midiTrack) : _midiTrackOf[note.Note];
        _player.Key(track, note.Note, note.Value, on, midi: true);
        if (_played.Count < 256) _played.Enqueue(new GroovePlayedNote(track, note.Note, note.Value, on, Monitor.Position(track)));
    }

    public bool TryTakePlayed(out GroovePlayedNote note) => _played.TryDequeue(out note);

    public void Publish(GrooveSnapshot snapshot)
    {
        for (int i = 0; i < GrooveSnapshot.Tracks; i++)
        {
            EngineCommand[]? patch = PatchOf(snapshot, i);
            if (ReferenceEquals(patch, _patches[i])) continue;
            _patches[i] = patch;
            _synths[i] = patch is null ? null : ProjectHost.Build(patch, sampleRate, content);
        }
        _player.Publish(new GroovePlayer.Published(snapshot, [.. _synths]));
    }

    private static EngineCommand[]? PatchOf(GrooveSnapshot s, int track) =>
        s.Track[track] is { Machine: GrooveMachine.Patch } t ? t.Patch : null;

    public RenderJob Export(GrooveSnapshot snapshot, int pattern, double beats, string path, int exportRate = 48000)
    {
        var job = new RenderJob(path);
        job.Task = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                WavFile.WriteFloat(path, Render(snapshot, pattern, beats, exportRate, p => job.Report(0.99f * p)), 2, exportRate);
                job.Report(1f);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                job.Fail(ex.Message);
            }
        });
        return job;
    }

    /// <summary>The groove from the top, as interleaved stereo; the tail after the last beat is mixed back over the start.</summary>
    public float[] Render(GrooveSnapshot snapshot, int pattern, double beats, int renderRate, Action<float>? progress = null)
    {
        var player = new GroovePlayer(renderRate) { EndBeat = beats };
        var synths = new SynthEngine?[GrooveSnapshot.Tracks];
        for (int i = 0; i < synths.Length; i++)
            if (PatchOf(snapshot, i) is { } patch) synths[i] = ProjectHost.Build(patch, renderRate, content);
        player.Publish(new GroovePlayer.Published(snapshot, synths));
        player.Select(pattern);
        player.Play();

        int length = (int)Math.Round(beats * 60 / snapshot.Tempo * renderRate), total = length + (int)(TailSeconds * renderRate);
        var output = new float[length * 2];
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
                int at = (done + i) % length * 2;
                output[at] += l[i];
                output[at + 1] += r[i];
            }
            progress?.Invoke(done / (float)total);
        }
        for (int i = 0; i < output.Length; i++) output[i] = MathF.Tanh(output[i]);
        return output;
    }
}

/// <summary>Several mix-ins as one (the CREATE scene and the groove).</summary>
public sealed class MixInGroup(params IAudioMixIn[] parts) : IAudioMixIn
{
    public void MixInto(Span<float> left, Span<float> right)
    {
        foreach (IAudioMixIn part in parts) part.MixInto(left, right);
    }
}
