namespace CurtaSynth.Content;

/// <summary>Procedurally generated wavetables and granular sources, so the synth has material with no files installed.</summary>
public static class BuiltInContent
{
    private const int Frames = 64;
    private const int N = Wavetable.FrameSize;

    // ---- wavetables ------------------------------------------------------------------------

    public static IEnumerable<Wavetable> Wavetables()
    {
        yield return Build("CLASSIC", (p, t) =>
        {
            // sine -> triangle -> saw -> square across the table
            double sine = Math.Sin(2 * Math.PI * p);
            double tri = p < 0.25 ? 4 * p : p < 0.75 ? 2 - 4 * p : 4 * p - 4;
            double saw = 2 * p - 1;
            double sq = p < 0.5 ? 1 : -1;
            double s = t * 3;
            return s < 1 ? Mix(sine, tri, s) : s < 2 ? Mix(tri, saw, s - 1) : Mix(saw, sq, s - 2);
        });
        yield return Build("PULSE", (p, t) => p < 0.5 - 0.47 * t ? 1 : -1);
        yield return BuildHarmonics("HARMONIC", (t, amps) =>
        {
            int count = 1 + (int)Math.Round(t * 47); // harmonics fade in one by one
            for (int k = 1; k <= count; k++) amps[k] = 1.0 / k;
        });
        yield return BuildHarmonics("FORMANT", (t, amps) =>
        {
            // Vowel formants (F1, F2, F3 in Hz) for A E I O U, morphed across the table, on a 130 Hz voice.
            double pos = t * (Vowels.Length - 1);
            int a = Math.Min((int)pos, Vowels.Length - 2);
            double f = pos - a;
            for (int k = 1; k <= 60; k++)
            {
                double hz = 130.0 * k, amp = 0;
                for (int i = 0; i < 3; i++)
                {
                    double formant = Mix(Vowels[a][i], Vowels[a + 1][i], f);
                    amp += Math.Exp(-Math.Pow((hz - formant) / (90 + 40 * i), 2)) / (1 + i);
                }
                amps[k] = amp / Math.Sqrt(k);
            }
        });
        yield return Build("SYNC", (p, t) =>
        {
            double r = 1 + 7 * t; // hard-synced slave saw sweeping up
            double slave = p * r;
            return 2 * (slave - Math.Floor(slave)) - 1;
        });
        yield return Build("FOLD", (p, t) =>
        {
            double gain = 1 + 7 * t; // wavefolded sine
            return Math.Sin(Math.PI / 2 * gain * Math.Sin(2 * Math.PI * p));
        });
    }

    private static Wavetable Build(string name, Func<double, double, double> shape)
    {
        var frames = new List<float[]>(Frames);
        for (int f = 0; f < Frames; f++)
        {
            double t = f / (double)(Frames - 1);
            var frame = new float[N];
            for (int i = 0; i < N; i++) frame[i] = (float)shape(i / (double)N, t);
            frames.Add(frame);
        }
        return Wavetable.FromFrames(name, frames);
    }

    /// <summary>
    /// Builds frames from sine-harmonic amplitudes (index = harmonic number) with one inverse
    /// FFT per frame, instead of summing sines sample by sample.
    /// </summary>
    private static Wavetable BuildHarmonics(string name, Action<double, double[]> harmonics)
    {
        var frames = new List<float[]>(Frames);
        var amps = new double[N / 2];
        var re = new double[N];
        var im = new double[N];
        for (int f = 0; f < Frames; f++)
        {
            Array.Clear(amps);
            harmonics(f / (double)(Frames - 1), amps);
            Array.Clear(re);
            Array.Clear(im);
            for (int k = 1; k < N / 2; k++)
            {
                // a·sin(2πkn/N) ⇔ X[k] = -i·a/2, X[N-k] = +i·a/2 (with an unnormalized inverse FFT).
                im[k] = -amps[k] / 2;
                im[N - k] = amps[k] / 2;
            }
            Fft.Transform(re, im, inverse: true);
            var frame = new float[N];
            for (int i = 0; i < N; i++) frame[i] = (float)re[i];
            frames.Add(frame);
        }
        return Wavetable.FromFrames(name, frames);
    }

    private static readonly double[][] Vowels = [[800, 1150, 2900], [400, 1600, 2700], [350, 2300, 3000], [450, 800, 2830], [325, 700, 2530]];

    private static double Mix(double a, double b, double t) => a + (b - a) * t;

    // ---- granular sources ------------------------------------------------------------------

    private const int Rate = 48000;
    private const double Root = 261.6256; // C4: sources play at original pitch on middle C

    public static IEnumerable<SampleSource> Samples()
    {
        yield return new SampleSource("PAD", Pad(), Rate);
        yield return new SampleSource("AIR", Air(), Rate);
        yield return new SampleSource("BELLS", Bells(), Rate);
        yield return new SampleSource("VOX", Vox(), Rate);
    }

    /// <summary>Slowly breathing major-seventh chord of detuned harmonic voices.</summary>
    private static float[] Pad()
    {
        // Every voice is the same 6-harmonic cycle at a different speed, so render the cycle once and read it.
        const int cycleSize = 4096;
        var cycle = new float[cycleSize + 1];
        for (int i = 0; i <= cycleSize; i++)
        {
            double x = i / (double)cycleSize, v = 0;
            for (int k = 1; k <= 6; k++) v += Math.Sin(2 * Math.PI * k * x) / (k * k);
            cycle[i] = (float)v;
        }

        var o = new float[Rate * 6];
        double[] chord = [1, 1.2599, 1.4983, 1.8877, 2];
        var rng = new Random(1);
        foreach (double ratio in chord)
        {
            double lfoRate = 0.1 + rng.NextDouble() * 0.25, lfoPhase = rng.NextDouble() * Math.PI * 2;
            for (int d = -1; d <= 1; d++)
            {
                double inc = Root * ratio * Math.Pow(2, d * 8 / 1200.0) / Rate;
                double phase = rng.NextDouble();
                for (int i = 0; i < o.Length; i++)
                {
                    double swell = 0.55 + 0.45 * Math.Sin(2 * Math.PI * lfoRate * i / Rate + lfoPhase);
                    double x = phase * cycleSize;
                    int idx = (int)x;
                    o[i] += (float)((cycle[idx] + (cycle[idx + 1] - cycle[idx]) * (x - idx)) * swell);
                    phase += inc;
                    if (phase >= 1) phase -= 1;
                }
            }
        }
        return Normalize(o);
    }

    /// <summary>Wind: noise through a slowly sweeping resonant band-pass.</summary>
    private static float[] Air()
    {
        var o = new float[Rate * 6];
        var rng = new Random(2);
        double low = 0, band = 0;
        for (int i = 0; i < o.Length; i++)
        {
            double t = i / (double)Rate;
            double cutoff = 500 + 1800 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * 0.13 * t) * Math.Sin(2 * Math.PI * 0.037 * t + 1));
            double f = 2 * Math.Sin(Math.PI * cutoff / Rate), q = 0.12;
            double input = rng.NextDouble() * 2 - 1;
            low += f * band;
            double high = input - low - q * band;
            band += f * high;
            o[i] = (float)(band * (0.6 + 0.4 * Math.Sin(2 * Math.PI * 0.21 * t)));
        }
        return Normalize(o);
    }

    /// <summary>Scattered inharmonic bell strikes on a pentatonic scale.</summary>
    private static float[] Bells()
    {
        var o = new float[Rate * 6];
        var rng = new Random(3);
        double[] scale = [1, 1.125, 1.25, 1.5, 1.6667, 2];
        double[] partials = [1, 2.76, 5.40, 8.93];
        for (int strike = 0; strike < 14; strike++)
        {
            int start = rng.Next(0, o.Length - Rate / 2);
            double f0 = Root * scale[rng.Next(scale.Length)];
            for (int p = 0; p < partials.Length; p++)
            {
                // Sine by recurrence (s[n+1] = 2cos(w)·s[n] − s[n−1]) and a per-sample decay multiplier.
                double w = 2 * Math.PI * f0 * partials[p] / Rate, k = 2 * Math.Cos(w);
                double s1 = 0, s2 = -Math.Sin(w);
                double decay = Math.Exp(-1.0 / (2.5 / (1 + p * 1.5) * Rate)), env = 1.0 / (1 + p);
                for (int i = start; i < o.Length && env > 1e-4; i++)
                {
                    double attack = Math.Min(1, (i - start) / 24.0); // 0.5 ms click guard
                    o[i] += (float)(s1 * env * attack);
                    double next = k * s1 - s2;
                    s2 = s1; s1 = next;
                    env *= decay;
                }
            }
        }
        return Normalize(o);
    }

    /// <summary>Glottal pulse train through three formant filters morphing A-E-I-O-U.</summary>
    private static float[] Vox()
    {
        var o = new float[Rate * 6];
        double[][] vowels = Vowels;
        var low = new double[3];
        var band = new double[3];
        double phase = 0;
        for (int i = 0; i < o.Length; i++)
        {
            double t = i / (double)o.Length;
            double pos = t * (vowels.Length - 1);
            int a = Math.Min((int)pos, vowels.Length - 2);
            double frac = pos - a;

            double vibrato = 1 + 0.006 * Math.Sin(2 * Math.PI * 5.2 * i / Rate);
            phase += Root * vibrato / Rate;
            if (phase >= 1) phase -= 1;
            double source = Math.Pow(1 - phase, 6) - 1.0 / 7; // band-rich glottal-ish pulse, DC removed

            double sum = 0;
            for (int fi = 0; fi < 3; fi++)
            {
                double formant = Mix(vowels[a][fi], vowels[a + 1][fi], frac);
                double f = 2 * Math.Sin(Math.PI * formant / Rate), q = 0.08 + 0.04 * fi;
                low[fi] += f * band[fi];
                double high = source - low[fi] - q * band[fi];
                band[fi] += f * high;
                sum += band[fi] / (1 + fi);
            }
            o[i] = (float)sum;
        }
        return Normalize(o);
    }

    private static float[] Normalize(float[] data)
    {
        float peak = data.Max(MathF.Abs);
        if (peak > 0) for (int i = 0; i < data.Length; i++) data[i] *= 0.9f / peak;
        return data;
    }
}
