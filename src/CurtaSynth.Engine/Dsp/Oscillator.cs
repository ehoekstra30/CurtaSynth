using CurtaSynth.Core;

namespace CurtaSynth.Engine.Dsp;

/// <summary>
/// Band-limited (PolyBLEP) oscillator. Cheap tier; a detailed analog-drift tier comes later.
/// </summary>
internal struct Oscillator
{
    private double _phase; // [0, 1)

    public void Reset(double phase = 0) => _phase = phase;

    /// <param name="inc">Phase increment per sample: frequency / sampleRate. Must be in (0, 0.5).</param>
    /// <param name="pulseWidth">Square wave duty cycle, 0.05..0.95 (0.5 = square). DC is removed so narrow pulses stay centred.</param>
    public float Next(Waveform waveform, double inc, float pulseWidth = 0.5f)
    {
        double t = _phase;
        float value = waveform switch
        {
            Waveform.Sine => SineTable.Sin(t),
            Waveform.Triangle => (float)(1 - 4 * Math.Abs(t - 0.5)),
            Waveform.Saw => (float)(2 * t - 1 - PolyBlep(t, inc)),
            Waveform.Square => Pulse(t, inc, pulseWidth),
            _ => 0f,
        };

        _phase += inc;
        if (_phase >= 1) _phase -= 1;
        return value;
    }

    /// <summary>Phase 0..1 of the current cycle (for hard sync and display).</summary>
    public readonly double Phase => _phase;

    private static float Pulse(double t, double inc, float width)
    {
        double w = Math.Clamp(width, 0.05, 0.95);
        double v = (t < w ? 1 : -1) + PolyBlep(t, inc) - PolyBlep((t - w + 1) % 1.0, inc);
        return (float)(v - (2 * w - 1)); // remove the duty-cycle DC offset
    }

    /// <summary>Polynomial correction around a discontinuity at phase 0.</summary>
    private static double PolyBlep(double t, double dt)
    {
        if (t < dt)
        {
            t /= dt;
            return t + t - t * t - 1;
        }
        if (t > 1 - dt)
        {
            t = (t - 1) / dt;
            return t * t + t + t + 1;
        }
        return 0;
    }
}
