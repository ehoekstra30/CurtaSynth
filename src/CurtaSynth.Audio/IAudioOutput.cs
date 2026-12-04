namespace CurtaSynth.Audio;

/// <summary>Fills an interleaved float buffer. Called on the audio thread.</summary>
public delegate void RenderCallback(Span<float> interleaved, int channels);

public interface IAudioOutput : IDisposable
{
    int SampleRate { get; }
    int Channels { get; }
    int PeriodFrames { get; }
    void Start();
    void Stop();
}
