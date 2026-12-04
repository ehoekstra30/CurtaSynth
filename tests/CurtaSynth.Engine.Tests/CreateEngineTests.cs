using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Engine.Create;

namespace CurtaSynth.Engine.Tests;

public class CreateEngineTests
{
    private const int Rate = 48000;

    private static PreviewClip Sine(double hz, double seconds)
    {
        var d = new float[(int)(seconds * Rate)];
        for (int i = 0; i < d.Length; i++) d[i] = 0.5f * MathF.Sin((float)(2 * Math.PI * hz * i / Rate));
        return new PreviewClip(d, null, Rate);
    }

    private static PreviewClip Noise(double seconds)
    {
        var rng = new Random(7);
        var d = new float[(int)(seconds * Rate)];
        for (int i = 0; i < d.Length; i++) d[i] = (float)(rng.NextDouble() - 0.5);
        return new PreviewClip(d, null, Rate);
    }

    private static ProjectSnapshot Project(params LayerSnapshot[] layers)
    {
        var p = new ProjectSnapshot();
        for (int i = 0; i < layers.Length; i++) p.Layer[i] = layers[i];
        return p;
    }

    private static LayerSnapshot Bed(PreviewClip clip, float focus = 1f) => new()
    {
        Type = LayerType.Sample, Sample = clip, SampleMode = SampleMode.Bed, Focus = focus, Space = 0, Level = 1,
    };

    /// <summary>Runs the host's live player for <paramref name="seconds"/>; returns the left channel.</summary>
    private static float[] Play(ProjectHost host, double seconds)
    {
        var mixIn = host.MixIn;
        int total = (int)(seconds * Rate);
        var left = new float[total];
        var l = new float[256];
        var r = new float[256];
        for (int done = 0; done < total; done += 256)
        {
            int n = Math.Min(256, total - done);
            Array.Clear(l); Array.Clear(r);
            mixIn.MixInto(l.AsSpan(0, n), r.AsSpan(0, n));
            l.AsSpan(0, n).CopyTo(left.AsSpan(done));
        }
        return left;
    }

    private static double Rms(ReadOnlySpan<float> s)
    {
        double e = 0;
        foreach (float v in s) e += v * v;
        return Math.Sqrt(e / s.Length);
    }

    private static double Brightness(ReadOnlySpan<float> s)
    {
        double e = 0, d = 0;
        for (int i = 1; i < s.Length; i++) { e += s[i] * s[i]; d += (s[i] - s[i - 1]) * (s[i] - s[i - 1]); }
        return d / e;
    }

    [Fact]
    public void Harmony_ScalesAndChords()
    {
        Assert.Equal(60, Harmony.Degree(0, ScaleType.Major, 0));
        Assert.Equal(64, Harmony.Degree(0, ScaleType.Major, 2));
        Assert.Equal(72, Harmony.Degree(0, ScaleType.Major, 7));
        Assert.Equal(58, Harmony.Degree(0, ScaleType.Minor, -1));
        Assert.Equal([0, 3, 7, 10], Harmony.ChordNotes(ChordType.Minor7).ToArray());
        Assert.Equal("A MIN", Harmony.KeyName(9, ScaleType.Minor));
    }

    [Fact]
    public void Bed_LoopsWithoutGaps_OnlyWhilePlaying()
    {
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(Bed(Noise(0.5))));
        Assert.All(Play(host, 0.2), v => Assert.Equal(0f, v)); // stopped: silent

        host.Play();
        float[] s = Play(host, 2.0);                            // four times the sample's length
        for (int w = 1; w < 20; w++)
            Assert.InRange(Rms(s.AsSpan(w * Rate / 10, Rate / 20)), 0.17, 0.30); // ≈0.23, never drops out at the loop
        host.Stop();
        Play(host, 0.2);
        float[] after = Play(host, 0.1);
        Assert.True(Rms(after) < 1e-3);
    }

    [Fact]
    public void Focus_FarIsQuieterAndDarker()
    {
        PreviewClip saw = Saw();
        var near = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        var far = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        near.Publish(Project(Bed(saw, 1f)));
        far.Publish(Project(Bed(saw, 0f)));
        near.Play(); far.Play();
        float[] a = Play(near, 1), b = Play(far, 1);
        Assert.True(Rms(b.AsSpan(Rate / 2)) < 0.4 * Rms(a.AsSpan(Rate / 2)));
        Assert.True(Brightness(b.AsSpan(Rate / 2)) < 0.2 * Brightness(a.AsSpan(Rate / 2)));

        static PreviewClip Saw()
        {
            var d = new float[Rate];
            for (int i = 0; i < d.Length; i++) d[i] = 0.5f * (2f * (i * 110f / Rate % 1f) - 1f);
            return new PreviewClip(d, null, Rate);
        }
    }

    [Fact]
    public void Mover_PushesFocusOverTime()
    {
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        LayerSnapshot bed = Bed(Sine(220, 1), focus: 0.5f);
        bed.Mover[0] = new MoverSnapshot { Target = MotionTarget.Focus, Shape = MotionShape.Sine, Period = 2f, Depth = 0.5f };
        host.Publish(Project(bed));
        host.Play();
        float[] s = Play(host, 2);
        double peakWindow = Rms(s.AsSpan(Rate * 4 / 10, Rate / 10)), troughWindow = Rms(s.AsSpan(Rate * 14 / 10, Rate / 10));
        Assert.True(peakWindow > 2 * troughWindow, $"{peakWindow} vs {troughWindow}");
    }

    [Fact]
    public void Scatter_FiresAboutDensityHitsPerMinute()
    {
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        var layer = new LayerSnapshot
        {
            Type = LayerType.Sample, Sample = Sine(1000, 0.05), SampleMode = SampleMode.Scatter, Density = 120, Space = 0,
        };
        host.Publish(Project(layer));
        host.Play();
        float[] s = Play(host, 10);
        int onsets = 0;
        bool sounding = false;
        for (int w = 0; w + 480 <= s.Length; w += 480)
        {
            bool now = Rms(s.AsSpan(w, 480)) > 0.01;
            if (now && !sounding) onsets++;
            sounding = now;
        }
        Assert.InRange(onsets, 10, 32); // 120/min over 10 s ≈ 20
    }

    /// <summary>How long each separate hit sounds, in 10 ms windows, in the order they fire.</summary>
    private static List<int> HitLengths(float[] s)
    {
        var lengths = new List<int>();
        int run = 0;
        for (int w = 0; w + 480 <= s.Length; w += 480)
        {
            if (Rms(s.AsSpan(w, 480)) > 0.01) run++;
            else if (run > 0) { lengths.Add(run); run = 0; }
        }
        return lengths;
    }

    [Fact]
    public void Scatter_PickFolder_PlaysEveryFile_NeverTheSameTwiceRunning()
    {
        // Three "files" told apart by length: 50, 150 and 300 ms.
        PreviewClip[] files = [Sine(1000, 0.05), Sine(1000, 0.15), Sine(1000, 0.3)];
        var layer = new LayerSnapshot
        {
            Type = LayerType.Sample, Sample = files[0], SampleMode = SampleMode.Scatter, Density = 40, Space = 0,
            PanRandom = 0, LevelRandom = 0, Pick = ScatterPick.Folder, Variants = files,
        };
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(layer));
        host.Play();
        List<int> lengths = HitLengths(Play(host, 40));
        Assert.True(lengths.Count >= 12, $"only {lengths.Count} hits");
        int Which(int windows) => windows <= 9 ? 0 : windows <= 22 ? 1 : 2;
        int[] picks = [.. lengths.Select(Which)];
        Assert.Equal([0, 1, 2], picks.Distinct().Order());
        for (int i = 1; i < picks.Length; i++) Assert.NotEqual(picks[i - 1], picks[i]);

        // PICK ONE ignores the folder: every hit is the layer's own file.
        layer.Pick = ScatterPick.One;
        var one = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        one.Publish(Project(layer));
        one.Play();
        Assert.All(HitLengths(Play(one, 20)), w => Assert.Equal(0, Which(w)));
    }

    private static LayerSnapshot Sequence(params StepSnapshot[] steps)
    {
        var layer = new LayerSnapshot { Type = LayerType.Synth, Patch = [EngineCommand.Set(ParamId.AmpRelease, 0.01f)], Length = steps.Length, Division = 6, Space = 0 };
        steps.CopyTo(layer.Steps, 0);
        return layer;
    }

    [Fact]
    public void Sequencer_PlaysChordsOnSteps_AndRespectsProbability()
    {
        var on = new StepSnapshot { On = true, Note = 57, Chord = ChordType.Major, Probability = 1, Velocity = 1 };
        var never = on with { Probability = 0 };

        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(Sequence(on, never)));          // 120 BPM quarter steps: 0.5 s each
        host.Play();
        float[] s = Play(host, 2);
        Assert.True(Rms(s.AsSpan(Rate / 10, Rate / 10)) > 0.02);        // step 1 gate (first half of 0.5 s)
        Assert.True(Rms(s.AsSpan(Rate * 6 / 10, Rate / 10)) < 0.002);   // step 2: probability 0
        Assert.True(Rms(s.AsSpan(Rate * 11 / 10, Rate / 10)) > 0.02);   // step 1 again
    }

    [Fact]
    public void Sequencer_StepGateTiesOverLaterSteps_UntilTheNextNote()
    {
        var tied = new StepSnapshot { On = true, Note = 57, Probability = 1, Velocity = 1, Gate = 2.5f };
        var shortNote = tied with { Gate = 0.25f };
        LayerSnapshot layer = Sequence(tied, new StepSnapshot(), new StepSnapshot(), shortNote, new StepSnapshot(), tied with { Gate = 3 }, shortNote, new StepSnapshot());

        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(layer));                        // 120 BPM quarter steps: 0.5 s each
        host.Play();
        float[] s = Play(host, 4);
        double At(double step) => Rms(s.AsSpan((int)(step * Rate / 2), Rate / 20));
        Assert.True(At(1.1) > 0.02);                         // step 1 holds through step 2…
        Assert.True(At(2.2) > 0.02);                         // …and half of step 3
        Assert.True(At(2.8) < 0.002);                        // then ends
        Assert.True(At(3.1) > 0.02);                         // step 4: a quarter-step note
        Assert.True(At(3.6) < 0.002);
        Assert.True(At(5.5) > 0.02);                         // step 6 ties too…
        Assert.True(At(6.1) > 0.02);                         // …until step 7's note takes over
        Assert.True(At(6.6) < 0.002);                        // which is short: the tie is gone
    }

    private static readonly EngineCommand[] SinePatch =
        [EngineCommand.Set(ParamId.Osc1Waveform, (int)Waveform.Sine), EngineCommand.Set(ParamId.AmpRelease, 0.01f)];

    /// <summary>Rough pitch of a stretch of sine from its zero crossings (Hz).</summary>
    private static double Pitch(ReadOnlySpan<float> s)
    {
        int crossings = 0;
        for (int i = 1; i < s.Length; i++) if ((s[i - 1] < 0) != (s[i] < 0)) crossings++;
        return crossings / 2.0 / (s.Length / (double)Rate);
    }

    [Fact]
    public void Wander_WalksOnlyItsNotes_AndRestsWithoutChance()
    {
        var step = new StepSnapshot { On = true, Probability = 1, Velocity = 1 };
        LayerSnapshot wander = Sequence(step with { Note = 57 }, step with { Note = 64 }, new StepSnapshot(), step with { Note = 69 });
        wander.Patch = SinePatch;
        wander.SynthMode = SynthMode.Wander;
        wander.WanderChance = 1;
        wander.WanderHold = 1;
        wander.WanderOctave = 0;
        wander.WanderMove = 1;

        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(wander));                       // 120 BPM, quarter steps: a note every 0.5 s
        host.Play();
        float[] s = Play(host, 8);
        var heard = new HashSet<int>();
        for (int k = 0; k < 16; k++)
        {
            double hz = Pitch(s.AsSpan(k * Rate / 2 + Rate / 10, Rate / 4));
            int note = (int)Math.Round(69 + 12 * Math.Log2(hz / 440));
            Assert.Contains(note, new[] { 57, 64, 69 });      // only its notes (the OFF step is skipped)
            heard.Add(note);
        }
        Assert.True(heard.Count >= 2, "it moves");

        wander.WanderChance = 0;                             // never: all rests
        var quiet = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        quiet.Publish(Project(wander));
        quiet.Play();
        Assert.True(Play(quiet, 2).Max(MathF.Abs) < 1e-4f);
    }

    [Fact]
    public void Wander_WithNoStepsOn_WalksTheKey()
    {
        var wander = new LayerSnapshot { Type = LayerType.Synth, Patch = SinePatch, SynthMode = SynthMode.Wander, Division = 6, Space = 0,
            WanderChance = 1, WanderHold = 1, WanderOctave = 0, WanderMove = 1 };
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        ProjectSnapshot p = Project(wander);
        p.Root = 0;
        p.Scale = ScaleType.MinorPentatonic;                // C Eb F G Bb
        host.Publish(p);
        host.Play();
        float[] s = Play(host, 5);
        for (int k = 0; k < 10; k++)
        {
            double hz = Pitch(s.AsSpan(k * Rate / 2 + Rate / 10, Rate / 4));
            int pc = (((int)Math.Round(69 + 12 * Math.Log2(hz / 440))) % 12 + 12) % 12;
            Assert.Contains(pc, new[] { 0, 3, 5, 7, 10 });
        }
    }

    [Fact]
    public void Live_PlaysTheRecordedNotes_EveryLoop()
    {
        var live = new LayerSnapshot { Type = LayerType.Synth, Patch = SinePatch, SynthMode = SynthMode.Live, Space = 0,
            LiveBeats = 4, LiveNotes = [new LiveNote(1f, 0.5f, 69, 1f)] };   // 120 BPM: a 2 s loop, A4 at 0.5–0.75 s
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(live));
        host.Play();
        float[] s = Play(host, 4.5);
        foreach (double at in new[] { 0.55, 2.55 })
        {
            ReadOnlySpan<float> note = s.AsSpan((int)(at * Rate), Rate / 10);
            Assert.True(Rms(note) > 0.02, $"note at {at} s");
            Assert.InRange(Pitch(note), 430, 450);
        }
        foreach (double at in new[] { 0.1, 1.5, 2.1 })
            Assert.True(Rms(s.AsSpan((int)(at * Rate), Rate / 10)) < 0.002, $"silence at {at} s");
    }

    [Fact]
    public void Export_Seamless_WrapsTheEndIntoTheStart()
    {
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        ProjectSnapshot p = Project(Bed(Sine(220, 0.37)));       // a loop length that doesn't divide the export
        float[] plain = host.Render(p, new ProjectExportRequest("x.wav", 2, Seamless: false, Stems: false));
        float[] loop = host.Render(p, new ProjectExportRequest("x.wav", 2, Seamless: true, Stems: false));
        Assert.Equal(2 * 2 * Rate, loop.Length);

        float Jump(float[] a) => MathF.Abs(a[0] - a[^2]);                 // last left sample → first left sample
        float typical = MathF.Abs(loop[200] - loop[202]) + 0.01f;          // one-sample step size around here
        Assert.True(Jump(loop) < 2 * typical, $"jump {Jump(loop)} vs {typical}");
        Assert.True(Jump(plain) > Jump(loop) || Math.Abs(plain[0]) < 1e-6);
    }

    [Fact]
    public async Task Export_WritesMixAndStems()
    {
        string dir = Path.Combine(Path.GetTempPath(), "cs-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
            string path = Path.Combine(dir, "SCENE.wav");
            RenderJob job = host.Export(Project(Bed(Sine(220, 1)), Bed(Sine(330, 1))), new ProjectExportRequest(path, 1, true, Stems: true));
            await job.Task!;
            Assert.Null(job.Error);
            Assert.True(File.Exists(path));
            Assert.True(File.Exists(ProjectHost.StemPath(path, 0)));
            Assert.True(File.Exists(ProjectHost.StemPath(path, 1)));
            Assert.False(File.Exists(ProjectHost.StemPath(path, 2)));
        }
        finally
        {
            TempDirs.Delete(dir);
        }
    }

    private static int RisingCrossings(ReadOnlySpan<float> s)
    {
        int n = 0;
        for (int i = 1; i < s.Length; i++) if (s[i - 1] < 0f && s[i] >= 0f) n++;
        return n;
    }

    [Fact]
    public void Keys_PlayASampleLayer_AtTheKeysPitch_WhileStopped()
    {
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(Bed(Sine(400, 1.0))));
        Assert.False(host.IsPlaying);
        Assert.All(Play(host, 0.1), v => Assert.Equal(0f, v));

        host.SendNote(0, EngineCommand.NoteOn(72, 1f));   // C5: an octave above as recorded
        float[] held = Play(host, 3);                      // BED: loops while the key is held
        Assert.InRange(RisingCrossings(held.AsSpan(Rate / 2, Rate)), 790, 810);
        Assert.True(Rms(held.AsSpan(Rate * 2, Rate)) > 0.1, "still sounding past the file's end");

        host.SendNote(0, EngineCommand.NoteOff(72));
        Play(host, 0.5);                                   // release
        Assert.True(Play(host, 0.1).Max(MathF.Abs) < 1e-4f);

        host.SendNote(0, EngineCommand.NoteOn(60, 1f));   // C4: as recorded
        Assert.InRange(RisingCrossings(Play(host, 1).AsSpan(Rate / 4, Rate / 2)), 195, 205);
        host.SendNote(0, EngineCommand.NoteOff(60));
    }

    [Fact]
    public void Keys_OnAScatterLayer_PlayTheFileOnce()
    {
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(new LayerSnapshot { Type = LayerType.Sample, Sample = Sine(400, 0.2), SampleMode = SampleMode.Scatter, Space = 0, Level = 1 }));
        host.SendNote(0, EngineCommand.NoteOn(60, 1f));
        float[] s = Play(host, 0.5);
        Assert.True(Rms(s.AsSpan(Rate / 20, Rate / 10)) > 0.1);
        Assert.True(s.AsSpan(Rate / 4).ToArray().Max(MathF.Abs) < 1e-4f, "held, but the one-shot has ended");
        host.SendNote(0, EngineCommand.NoteOff(60));
    }

    [Fact]
    public void LiveMix_DoesNotAllocate()
    {
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        LayerSnapshot bed = Bed(Sine(220, 0.3), 0.6f);
        bed.Mover[0] = new MoverSnapshot { Target = MotionTarget.Cutoff, Shape = MotionShape.Drift, Period = 1f, Depth = 0.5f };
        var scatter = new LayerSnapshot
        {
            Type = LayerType.Sample, Sample = Sine(800, 0.05), SampleMode = SampleMode.Scatter, Density = 600, Space = 0.5f, Echo = 0.5f,
            Pick = ScatterPick.Folder, Variants = [Sine(800, 0.05), Sine(600, 0.08), Sine(400, 0.02)],
        };
        var step = new StepSnapshot { On = true, Note = 60, Chord = ChordType.Minor7, Probability = 0.7f, Velocity = 1, RandomNote = true };
        LayerSnapshot seq = Sequence(step, step, step, step);
        seq.Division = 12;
        var drone = new LayerSnapshot { Type = LayerType.Synth, Patch = [], SynthMode = SynthMode.Drone };
        LayerSnapshot wander = Sequence(step, step);
        wander.SynthMode = SynthMode.Wander;
        wander.Division = 12;
        var live = new LayerSnapshot { Type = LayerType.Synth, Patch = [], SynthMode = SynthMode.Live, LiveBeats = 1,
            LiveNotes = [new LiveNote(0, 0.2f, 60, 1), new LiveNote(0.5f, 0.6f, 64, 1)] };
        host.Publish(Project(bed, scatter, seq, drone, wander, live));
        host.Play();
        var engine = new SynthEngine(Rate) { MixIn = host.MixIn };
        var buffer = new float[512];

        void Run(int blocks)
        {
            for (int i = 0; i < blocks; i++)
            {
                engine.Render(buffer, 2);
                if (i % 200 == 100) host.Stop();
                if (i % 200 == 150) host.Play();
                if (i % 50 == 10) { host.SendNote(0, EngineCommand.NoteOn(67, 1f)); host.SendNote(1, EngineCommand.NoteOn(55, 1f)); }
                if (i % 50 == 30) { host.SendNote(0, EngineCommand.NoteOff(67)); host.SendNote(1, EngineCommand.NoteOff(55)); }
            }
        }

        Run(1000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(1000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Monitor_KeepsALevelHistoryPerLayer()
    {
        var host = new ProjectHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Project(Bed(Sine(220, 1)), new LayerSnapshot()));
        host.Play();
        Play(host, 1.5);
        var h0 = new float[LayerMonitor.History];
        var h1 = new float[LayerMonitor.History];
        host.Monitor.ReadHistory(0, h0);
        host.Monitor.ReadHistory(1, h1);
        Assert.True(h0[^1] > 0.1f);
        Assert.All(h1, v => Assert.Equal(0f, v));
        Assert.InRange(host.Monitor.Beat, 2.9, 3.1);
    }
}
