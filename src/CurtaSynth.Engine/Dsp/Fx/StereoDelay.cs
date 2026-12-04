using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp.Fx;

/// <summary>
/// Stereo / ping-pong delay with a low-pass in the feedback path (each repeat darker).
/// Delay time glides when changed, like tape, rather than clicking.
/// </summary>
internal sealed class StereoDelay(int sampleRate)
{
    public const float MaxSeconds = 2f;

    private readonly DelayLine _left = new((int)(MaxSeconds * sampleRate) + 16);
    private readonly DelayLine _right = new((int)(MaxSeconds * sampleRate) + 16);
    private float _time = -1;   // smoothed delay in samples
    private float _toneL, _toneR;

    public float Time = 0.375f, Feedback = 0.4f, Tone = 6000f, Mix;
    public DelayMode Mode = DelayMode.PingPong;

    /// <summary>Output only the echoes (for a send bus), instead of adding them to the input.</summary>
    public bool WetOnly;

    public void Process(Span<float> left, Span<float> right)
    {
        float target = Math.Clamp(Time, 0.001f, MaxSeconds) * sampleRate;
        if (_time < 0) _time = target;
        float glide = 1f - MathF.Exp(-1f / (0.08f * sampleRate));
        float toneCoeff = 1f - MathF.Exp(-2f * MathF.PI * Math.Clamp(Tone, 100f, 20000f) / sampleRate);
        float fb = Math.Clamp(Feedback, 0f, 0.95f);

        for (int i = 0; i < left.Length; i++)
        {
            _time += (target - _time) * glide;
            float dl = _left.Read(_time), dr = _right.Read(_time);
            _toneL += (dl - _toneL) * toneCoeff;
            _toneR += (dr - _toneR) * toneCoeff;

            if (Mode == DelayMode.PingPong)
            {
                // Mono input enters the left line; repeats bounce L → R → L.
                _left.Write(0.5f * (left[i] + right[i]) + _toneR * fb);
                _right.Write(_toneL * fb);
            }
            else
            {
                _left.Write(left[i] + _toneL * fb);
                _right.Write(right[i] + _toneR * fb);
            }

            left[i] = (WetOnly ? 0f : left[i]) + dl * Mix;
            right[i] = (WetOnly ? 0f : right[i]) + dr * Mix;
        }
    }
}
