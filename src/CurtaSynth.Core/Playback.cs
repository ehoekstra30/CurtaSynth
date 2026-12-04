namespace CurtaSynth.Core;

/// <summary>Audio for the library's preview player: left (or mono) and optional right channel.</summary>
public sealed class PreviewClip(float[] left, float[]? right, int sampleRate)
{
    public float[] Left { get; } = left;
    public float[]? Right { get; } = right;
    public int SampleRate { get; } = sampleRate;
}

/// <summary>Engine → UI: where a playback is (0..1 of its source), or that it's stopped.</summary>
public sealed class PlaybackMonitor
{
    private float _position = -1;

    public void Publish(float position) => Volatile.Write(ref _position, position);
    public void Stop() => Volatile.Write(ref _position, -1);

    /// <summary>0..1, or null when nothing is playing.</summary>
    public float? Position => Volatile.Read(ref _position) is >= 0 and var p ? p : null;
}
