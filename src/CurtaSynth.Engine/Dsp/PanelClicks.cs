using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp;

/// <summary>
/// The panel's mechanical sounds: knob detents and switch clicks, synthesized (no samples).
/// Each click is a high-passed noise burst (the contact) plus one or two decaying sine pings
/// (the case resonating), a few milliseconds long, mixed after everything else at a fixed
/// quiet level, so it never depends on the patch or the volume knob.
///
/// The UI asks for a click by bumping a per-sound counter; the audio thread starts one click
/// per sound per block when a counter moved. No locks, no allocation.
/// </summary>
internal sealed class PanelClicks(int sampleRate)
{
    private const int VoiceCount = 4;
    private const float SilenceLevel = 1e-5f;

    /// <summary>Detents closer together than this merge into one tick (a fast spin is a purr, not a buzz).</summary>
    private const float DetentGapSeconds = 0.012f;

    private readonly int[] _requested = new int[3];
    private readonly int[] _seen = new int[3];
    private readonly Voice[] _voices = new Voice[VoiceCount];
    private int _next;
    private uint _rng = 0x9E3779B9u;
    private int _sinceDetent = int.MaxValue / 2;

    private struct Voice
    {
        public float Noise, NoiseDecay, LastNoise;
        public float Ping1, Ping1Decay, Phase1, Step1;
        public float Ping2, Ping2Decay, Phase2, Step2;
        public bool Active;
    }

    /// <summary>UI thread.</summary>
    public void Request(PanelSound sound) => Interlocked.Increment(ref _requested[(int)sound]);

    /// <summary>Audio thread: start what was asked for since the last block, then mix all sounding clicks in.</summary>
    public void Mix(Span<float> left, Span<float> right)
    {
        for (int s = 0; s < _requested.Length; s++)
        {
            int count = Volatile.Read(ref _requested[s]);
            if (count == _seen[s]) continue;
            _seen[s] = count;
            var sound = (PanelSound)s;
            if (sound == PanelSound.Detent)
            {
                if (_sinceDetent < DetentGapSeconds * sampleRate) continue;
                _sinceDetent = 0;
            }
            Start(sound);
        }
        _sinceDetent = Math.Min(_sinceDetent + left.Length, int.MaxValue / 2);

        for (int v = 0; v < _voices.Length; v++)
        {
            ref Voice voice = ref _voices[v];
            if (!voice.Active) continue;
            for (int i = 0; i < left.Length; i++)
            {
                float white = NextNoise();
                float contact = (white - voice.LastNoise) * voice.Noise; // differentiated: a bright, papery tick
                voice.LastNoise = white;
                float ring = voice.Ping1 * MathF.Sin(voice.Phase1) + voice.Ping2 * MathF.Sin(voice.Phase2);
                voice.Phase1 += voice.Step1;
                voice.Phase2 += voice.Step2;
                if (voice.Phase1 > MathF.Tau) voice.Phase1 -= MathF.Tau;
                if (voice.Phase2 > MathF.Tau) voice.Phase2 -= MathF.Tau;
                voice.Noise *= voice.NoiseDecay;
                voice.Ping1 *= voice.Ping1Decay;
                voice.Ping2 *= voice.Ping2Decay;
                float x = contact + ring;
                left[i] += x;
                right[i] += x;
            }
            if (voice.Noise < SilenceLevel && voice.Ping1 < SilenceLevel && voice.Ping2 < SilenceLevel) voice.Active = false;
        }
    }

    private void Start(PanelSound sound)
    {
        ref Voice v = ref _voices[_next];
        _next = (_next + 1) % VoiceCount;
        float wobble = 1f + 0.06f * (NextNoise()); // no two clicks quite alike
        // (noise level, noise ms), (ping Hz, level, ms), (ping Hz, level, ms)
        switch (sound)
        {
            case PanelSound.Detent:
                Set(ref v, 0.05f, 0.35f, 3900f * wobble, 0.03f, 1.1f, 7100f * wobble, 0.012f, 0.5f);
                break;
            case PanelSound.Press:
                Set(ref v, 0.05f, 0.6f, 1550f * wobble, 0.035f, 3.5f, 430f * wobble, 0.02f, 6f);
                break;
            default:
                Set(ref v, 0.05f, 0.4f, 2400f * wobble, 0.035f, 2f, 610f * wobble, 0.015f, 4f);
                break;
        }
    }

    private void Set(ref Voice v, float noise, float noiseMs, float hz1, float level1, float ms1, float hz2, float level2, float ms2)
    {
        v.Noise = noise;
        v.NoiseDecay = Decay(noiseMs);
        v.LastNoise = 0;
        v.Ping1 = level1;
        v.Ping1Decay = Decay(ms1);
        v.Step1 = MathF.Tau * hz1 / sampleRate;
        v.Phase1 = 0;
        v.Ping2 = level2;
        v.Ping2Decay = Decay(ms2);
        v.Step2 = MathF.Tau * hz2 / sampleRate;
        v.Phase2 = 0;
        v.Active = true;
    }

    /// <summary>Per-sample multiplier for an exponential decay with time constant <paramref name="ms"/>.</summary>
    private float Decay(float ms) => MathF.Exp(-1000f / (ms * sampleRate));

    /// <summary>White noise in -1..1 (xorshift).</summary>
    private float NextNoise()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return (_rng >> 8) * (2f / (1 << 24)) - 1f;
    }
}
