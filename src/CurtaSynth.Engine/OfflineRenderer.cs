using CurtaSynth.Content;
using CurtaSynth.Core;

namespace CurtaSynth.Engine;

/// <summary>
/// Renders a patch into a stereo 32-bit float WAV on a worker thread, using its own engine
/// instance: the live engine (and whatever you're playing) is unaffected.
/// </summary>
public sealed class OfflineRenderer(ContentLibrary content) : IOfflineRenderer
{
    private const int Block = 512;
    private const float SilenceThreshold = 1e-4f;   // −80 dB
    private const float SilenceSeconds = 0.25f;     // this long below threshold ends the tail

    public RenderJob Start(IReadOnlyList<EngineCommand> setup, RenderRequest request)
    {
        var job = new RenderJob(request.Path);
        EngineCommand[] commands = [.. setup];
        job.Task = Task.Run(() =>
        {
            try
            {
                float[] audio = Render(commands, request, job);
                Directory.CreateDirectory(Path.GetDirectoryName(request.Path)!);
                WavFile.WriteFloat(request.Path, audio, 2, request.SampleRate);
                job.Report(1f);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                job.Fail(ex.Message);
            }
        });
        return job;
    }

    /// <summary>Synchronous core, also used by tests: returns interleaved stereo.</summary>
    public float[] Render(IReadOnlyList<EngineCommand> setup, RenderRequest request, RenderJob? job = null)
    {
        var engine = new SynthEngine(request.SampleRate, content);
        var buffer = new float[Block * 2];
        var output = new List<float>();

        int holdBlocks = Math.Max(1, (int)(request.HoldSeconds * request.SampleRate / Block));
        int maxTailBlocks = (int)(request.MaxTailSeconds * request.SampleRate / Block);
        int silentBlocksNeeded = Math.Max(1, (int)(SilenceSeconds * request.SampleRate / Block));
        int total = holdBlocks + Math.Max(1, maxTailBlocks);

        foreach (EngineCommand c in setup)
        {
            // The command queue is bounded: drain it with a silent block when it fills up.
            while (!engine.Send(c)) engine.Render(buffer, 2);
        }
        engine.Send(EngineCommand.NoteOn(request.Note, 1f));

        for (int b = 0; b < holdBlocks; b++)
        {
            engine.Render(buffer, 2);
            output.AddRange(buffer);
            job?.Report(0.99f * b / total);
        }

        engine.Send(EngineCommand.NoteOff(request.Note));
        int silent = 0;
        for (int b = 0; b < maxTailBlocks && silent < silentBlocksNeeded; b++)
        {
            engine.Render(buffer, 2);
            output.AddRange(buffer);
            float peak = 0;
            foreach (float v in buffer) peak = MathF.Max(peak, MathF.Abs(v));
            silent = peak < SilenceThreshold ? silent + 1 : 0;
            job?.Report(0.99f * (holdBlocks + b) / total);
        }
        return [.. output];
    }
}
