namespace CurtaSynth.Core;

/// <summary>What to render: one note, held then released, with its tail captured.</summary>
/// <param name="HoldSeconds">How long the note is held.</param>
/// <param name="MaxTailSeconds">Longest tail to capture after release; rendering stops earlier once it falls silent.</param>
public sealed record RenderRequest(int Note, float HoldSeconds, float MaxTailSeconds, string Path, int SampleRate = 48000);

/// <summary>A render running in the background. Poll it from the UI.</summary>
public sealed class RenderJob(string path)
{
    private float _progress;

    public string Path { get; } = path;
    public float Progress => Volatile.Read(ref _progress);
    public bool IsDone => Task?.IsCompleted ?? false;
    public string? Error { get; internal set; }
    public Task? Task { get; set; }

    public void Report(float progress) => Volatile.Write(ref _progress, progress);
    public void Fail(string message) => Error = message;
}

/// <summary>
/// Renders a patch offline (not on the audio thread), e.g. to save a sound as a sample.
/// The setup commands are the complete patch, as the UI would send them to a fresh engine.
/// </summary>
public interface IOfflineRenderer
{
    RenderJob Start(IReadOnlyList<EngineCommand> setup, RenderRequest request);
}
