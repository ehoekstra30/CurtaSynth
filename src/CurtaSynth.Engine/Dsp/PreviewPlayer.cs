using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp;

/// <summary>
/// The library's audition player: one stereo clip, mixed in after the effects. The UI hands
/// clips over without locks (publish the clip, then bump a version number). Starting fades in;
/// replacing or stopping fades the old clip out first, so auditioning never clicks.
/// </summary>
internal sealed class PreviewPlayer(int sampleRate)
{
    private const float Gain = 0.8f;
    private const int FadeSamples = 256;

    private PreviewClip? _requested;
    private int _requestVersion, _seenVersion;
    private PreviewClip? _clip, _next;
    private bool _switching;
    private double _pos;
    private float _fade;

    public void Request(PreviewClip? clip)
    {
        Volatile.Write(ref _requested, clip);
        Interlocked.Increment(ref _requestVersion);
    }

    public void Mix(Span<float> left, Span<float> right, PlaybackMonitor monitor)
    {
        int version = Volatile.Read(ref _requestVersion);
        if (version != _seenVersion)
        {
            _seenVersion = version;
            _next = Volatile.Read(ref _requested);
            _switching = true;
            if (_clip is null) Start();
        }
        if (_clip is null)
        {
            return;
        }

        PreviewClip clip = _clip;
        double step = clip.SampleRate / (double)sampleRate;
        float[] l = clip.Left, r = clip.Right ?? clip.Left;
        int length = l.Length;
        for (int i = 0; i < left.Length; i++)
        {
            _fade = _switching ? MathF.Max(0f, _fade - 1f / FadeSamples) : MathF.Min(1f, _fade + 1f / FadeSamples);
            if (_switching && _fade <= 0f)
            {
                Start();
                if (_clip is null) break;
                return; // the new clip starts next block
            }
            int idx = (int)_pos;
            if (idx >= length - 1)
            {
                _clip = null;
                break;
            }
            float frac = (float)(_pos - idx), g = Gain * _fade;
            left[i] += (l[idx] + (l[idx + 1] - l[idx]) * frac) * g;
            right[i] += (r[idx] + (r[idx + 1] - r[idx]) * frac) * g;
            _pos += step;
        }

        if (_clip is null) monitor.Stop();
        else monitor.Publish((float)(_pos / length));
    }

    private void Start()
    {
        _clip = _next;
        _next = null;
        _switching = false;
        _pos = 0;
        _fade = 0;
    }
}
