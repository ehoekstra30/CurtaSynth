using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Engine.Groove;

namespace CurtaSynth.Engine.Tests;

public class GrooveEngineTests
{
    private const int Rate = 48000;
    private const int StepSamples = Rate / 8; // a 1/16 at 120 BPM

    /// <summary>A one-sample click: what comes out shows exactly when (and how loud) a track played.</summary>
    private static PreviewClip Click()
    {
        var d = new float[64];
        for (int i = 0; i < 24; i++) d[i] = 1f;
        return new PreviewClip(d, null, Rate);
    }

    private static GrooveSnapshot Groove(Action<GrooveSnapshot>? edit = null)
    {
        var s = new GrooveSnapshot { Master = 1f };
        foreach (GrooveTrackSnapshot t in s.Track)
        {
            t.Machine = GrooveMachine.Sample;
            t.Params = GrooveMachines.Defaults(GrooveMachine.Sample);
            t.Params[(int)GrooveParam.Velocity] = 1;
            t.Params[(int)GrooveParam.Level] = 1;
            t.Sample = Click();
        }
        edit?.Invoke(s);
        return s;
    }

    private static void Trig(GrooveSnapshot s, int track, int step, params GrooveLock[] locks) => Trig(s, 0, track, step, locks);

    private static void Trig(GrooveSnapshot s, int pattern, int track, int step, GrooveLock[] locks) =>
        s.Pattern[pattern].Lanes[track].Steps[step] = new GrooveStepSnapshot(true, locks);

    private static float[] Listen(GrooveHost host, double steps, int block = 256)
    {
        int total = (int)Math.Round(steps * StepSamples);
        var left = new float[total];
        for (int done = 0; done < total; done += block)
        {
            int n = Math.Min(block, total - done);
            host.MixIn.MixInto(left.AsSpan(done, n), new float[n]);
        }
        return left;
    }

    private static float[] Play(GrooveSnapshot s, double steps, int pattern = 0)
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(s);
        host.SelectPattern(pattern);
        host.Play();
        return Listen(host, steps);
    }

    /// <summary>Where clicks start, in steps.</summary>
    private static double[] Hits(float[] audio)
    {
        var hits = new List<double>();
        for (int i = 0; i < audio.Length; i++)
        {
            if (MathF.Abs(audio[i]) < 0.02f) continue;
            hits.Add(Math.Round(i / (double)StepSamples, 2));
            i += 200;
        }
        return [.. hits];
    }

    private static GrooveLock L(GrooveParam p, float v) => new(p, v);
    private static GrooveLock If(TrigConditionKind kind, int a = 0, int b = 0) => new(GrooveParam.Condition, TrigCondition.IndexOf(new TrigCondition(kind, a, b)));

    [Fact]
    public void Trigs_PlayOnTheirSteps_ToTheSample()
    {
        GrooveSnapshot s = Groove(s => { Trig(s, 0, 0); Trig(s, 3, 4); Trig(s, 1, 7); });
        float[] a = Play(s, 20);
        Assert.Equal([0, 4, 7, 16], Hits(a));
        int at = Array.FindIndex(a, 3 * StepSamples, v => v > 0.001f);
        Assert.InRange(at - 4 * StepSamples, -2, 2);
    }

    [Fact]
    public void Swing_Micro_AndSpeed_MoveTrigs()
    {
        Assert.Equal([0, 1.5, 2, 3.5], Hits(Play(Groove(s => { s.Swing = 0.75f; for (int i = 0; i < 4; i++) Trig(s, 0, i); }), 5)));
        Assert.Equal([1.75, 4.25], Hits(Play(Groove(s => { Trig(s, 0, 2, L(GrooveParam.Micro, -0.25f)); Trig(s, 0, 4, L(GrooveParam.Micro, 0.25f)); }), 8)));
        Assert.Equal([0, 0.5, 8, 8.5], Hits(Play(Groove(s => { Trig(s, 0, 0); Trig(s, 0, 1); s.Pattern[0].Lanes[0].Speed = LaneSpeeds.Values.Length - 1; }), 16)));
    }

    [Fact]
    public void ATrackWithItsOwnLength_TurnsAgainstThePattern() =>
        Assert.Equal([0, 3, 6, 9, 12, 15, 18], Hits(Play(Groove(s => { Trig(s, 0, 0); s.Pattern[0].Lanes[0].Length = 3; }), 20)));

    [Fact]
    public void Retrig_RepeatsAndFades()
    {
        float[] a = Play(Groove(s => Trig(s, 0, 0, L(GrooveParam.RetrigRate, 5), L(GrooveParam.RetrigCount, 4), L(GrooveParam.RetrigFade, -0.8f))), 8);
        Assert.Equal([0, 0.5, 1, 1.5], Hits(a)); // 1/32 apart
        float Peak(double step) => a.AsSpan((int)(step * StepSamples), 200).ToArray().Max();
        Assert.True(Peak(0) > 2 * Peak(1) && Peak(1) > Peak(1.5));
    }

    [Fact]
    public void Conditions_CountRoundsOfTheTrack()
    {
        GrooveSnapshot s = Groove(s =>
        {
            foreach (GroovePatternSnapshot p in s.Pattern) { p.Length = 4; foreach (GrooveLaneSnapshot l in p.Lanes) l.Length = 4; }
            Trig(s, 0, 0, If(TrigConditionKind.Ratio, 2, 3));
            Trig(s, 1, 1, If(TrigConditionKind.First));
            Trig(s, 2, 2, If(TrigConditionKind.NotFirst));
            Trig(s, 3, 3, If(TrigConditionKind.Percent, 99));
        });
        double[] hits = Hits(Play(s, 24));
        Assert.Equal([4, 16], hits.Where(h => h % 4 == 0));     // 2nd of every 3 rounds
        Assert.Equal([1], hits.Where(h => h % 4 == 1));
        Assert.Equal([6, 10, 14, 18, 22], hits.Where(h => h % 4 == 2));
        Assert.InRange(hits.Count(h => h % 4 == 3), 4, 6);
    }

    [Fact]
    public void PreviousAndNeighbour_FollowAnotherConditionsAnswer()
    {
        GrooveSnapshot s = Groove(s =>
        {
            Trig(s, 0, 0, If(TrigConditionKind.First));
            Trig(s, 0, 4, If(TrigConditionKind.Previous));
            Trig(s, 0, 6, If(TrigConditionKind.NotPrevious));
            Trig(s, 1, 8, If(TrigConditionKind.Neighbor));
        });
        Assert.Equal([0, 4, 8, 22], Hits(Play(s, 32)));
    }

    [Fact]
    public void Fill_PlaysForOneRound_WhenCued()
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Groove(s => { Trig(s, 0, 2, If(TrigConditionKind.Fill)); Trig(s, 0, 8, If(TrigConditionKind.NotFill)); }));
        host.Play();
        Assert.Equal([8], Hits(Listen(host, 10)));
        host.CueFill();
        Assert.Equal(1, host.Monitor.Fill);
        Assert.Equal([8, 30], Hits(Listen(host, 38))); // from step 10: fill step 18, and /FILL again in the round after (40)
    }

    [Fact]
    public void Locks_ReplaceTheTracksValue_AndLastUntilTheNextTrig()
    {
        // A looped DC-ish sample whose level shows the LEVEL in force.
        var flat = new float[4800];
        Array.Fill(flat, 0.5f);
        GrooveSnapshot s = Groove(s =>
        {
            s.Track[0].Sample = new PreviewClip(flat, null, Rate);
            s.Track[0].Params[(int)GrooveParam.Src3] = 1; // LOOP
            s.Track[0].Params[(int)GrooveParam.Gate] = 16;
            s.Track[0].Params[(int)GrooveParam.Level] = 0.8f;
            Trig(s, 0, 0, L(GrooveParam.Level, 0.2f));
            s.Pattern[0].Lanes[0].Steps[4] = new GrooveStepSnapshot(false, [L(GrooveParam.Level, 0.5f)]); // locks alone
            Trig(s, 0, 8);
        });
        float[] a = Play(s, 12);
        float At(double step) => a[(int)(step * StepSamples)];
        Assert.Equal(0.1f, At(2), 2);
        Assert.Equal(0.25f, At(6), 2);
        Assert.Equal(0.4f, At(10), 2);
    }

    [Fact]
    public void AQueuedPattern_StartsWhenThePlayingOneEnds()
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Groove(s => { Trig(s, 0, 0, 0, []); Trig(s, 1, 0, 3, []); }));
        host.Play();
        Listen(host, 4);
        host.SelectPattern(1);
        Assert.Equal(0, host.Monitor.Pattern);
        Assert.Equal([15, 31], Hits(Listen(host, 40))); // from step 4: 19 and 35
        Assert.Equal(1, host.Monitor.Pattern);
        Assert.Equal(-1, host.Monitor.Queued);
    }

    [Fact]
    public void AChain_PlaysItsPatternsInTurn()
    {
        GrooveSnapshot s = Groove(s =>
        {
            s.Chain = [0, 0, 2];
            for (int p = 0; p < 3; p++) s.Pattern[p].Length = 4;
            Trig(s, 0, 0, 0, []);
            Trig(s, 2, 0, 1, [L(GrooveParam.Micro, -0.4f)]);
        });
        foreach (GroovePatternSnapshot p in s.Pattern) foreach (GrooveLaneSnapshot l in p.Lanes) l.Length = 4;
        Assert.Equal([0, 4, 8.6, 12, 16, 20.6], Hits(Play(s, 24)));
    }

    [Fact]
    public void AnEarlyFirstStep_DoesntPlayWhenThePatternIsAboutToChange()
    {
        GrooveSnapshot s = Groove(s =>
        {
            s.Chain = [0, 1];
            s.Pattern[0].Length = s.Pattern[1].Length = 16;
            Trig(s, 0, 0, 0, [L(GrooveParam.Micro, -0.3f)]);
        });
        Assert.Equal([0], Hits(Play(s, 31)));
    }

    [Fact]
    public void TurningLengthWhilePlaying_KeepsTheClockGoing()
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
        GrooveSnapshot With(int length) => Groove(s =>
        {
            s.Pattern[0].Length = length;
            foreach (GrooveLaneSnapshot l in s.Pattern[0].Lanes) l.Length = length;
            Trig(s, 0, 0, 0, []);
            Trig(s, 1, 0, 0, []);
        });
        host.Publish(With(64));
        host.Play();
        Listen(host, 22);
        host.Publish(With(8));
        host.SelectPattern(1);
        Listen(host, 3);
        Assert.Equal(1, host.Monitor.Pattern); // changed at 24, the next whole 8
        Listen(host, 200);
        Assert.Equal(1, host.Monitor.Pattern);
    }

    [Fact]
    public void Mute_StopsTrigs_ButKeysStillPlay()
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Groove(s => { Trig(s, 0, 0); s.Track[0].Mute = true; }));
        host.Play();
        Assert.Empty(Hits(Listen(host, 4)));
        host.Key(0, 60, 1, true);
        Assert.Single(Hits(Listen(host, 2)));
    }

    [Fact]
    public void AStepJustPlayedByHand_IsntDoubled_WhileRecording()
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn) { Recording = true };
        host.Publish(Groove());
        host.Play();
        Listen(host, 3.7);
        host.Key(0, 60, 1, true);
        host.Publish(Groove(s => Trig(s, 0, 4))); // what the UI writes for it
        Assert.Single(Hits(Listen(host, 2)));
        Assert.Equal([14.3], Hits(Listen(host, 16))); // and it plays next time round (step 20)
    }

    [Theory]
    [InlineData(GrooveMachine.Kick)]
    [InlineData(GrooveMachine.Snare)]
    [InlineData(GrooveMachine.Clap)]
    [InlineData(GrooveMachine.Hat)]
    [InlineData(GrooveMachine.Perc)]
    [InlineData(GrooveMachine.Tone)]
    public void EveryMachine_SoundsAndEnds_AtAUsefulLevel(GrooveMachine machine)
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
        host.Publish(Groove(s =>
        {
            s.Track[2].Machine = machine;
            s.Track[2].Params = GrooveMachines.Defaults(machine);
        }));
        host.Key(2, (int)GrooveMachines.Defaults(machine)[0], 1, true);
        float[] hit = Listen(host, 1);
        host.Key(2, (int)GrooveMachines.Defaults(machine)[0], 0, false);
        float peak = hit.Max(MathF.Abs);
        Assert.InRange(peak, 0.15f, 1f);
        Assert.All(hit, v => Assert.True(float.IsFinite(v)));
        Listen(host, 32);
        Assert.True(Listen(host, 1).Max(MathF.Abs) < 1e-3f, "still sounding after 4 seconds");
    }

    /// <summary>The extremes of every setting stay finite and bounded.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void ExtremeSettings_StayBounded(float amount)
    {
        GrooveSnapshot s = Groove(s =>
        {
            for (int t = 0; t < 7; t++)
            {
                var machine = (GrooveMachine)t;
                s.Track[t].Machine = machine;
                float[] p = s.Track[t].Params = GrooveMachines.Defaults(machine);
                for (int i = 0; i < 6; i++) p[(int)GrooveParam.Src1 + i] = amount;
                p[(int)GrooveParam.Tune] = amount * 48 - 24;
                p[(int)GrooveParam.Resonance] = p[(int)GrooveParam.Drive] = p[(int)GrooveParam.RateCrush] = amount;
                p[(int)GrooveParam.FilterEnv] = p[(int)GrooveParam.LfoDepth] = amount * 2 - 1;
                p[(int)GrooveParam.Cutoff] = 2000;
                p[(int)GrooveParam.Bits] = 1 + amount * 3;
                for (int i = 0; i < 16; i += 3) Trig(s, t, i);
            }
        });
        Assert.All(Play(s, 32), v => Assert.True(MathF.Abs(v) < 12f));
    }

    private static double Frequency(float[] a, int from, int count)
    {
        // Rising zero crossings of a sine, interpolated.
        double first = -1, last = -1;
        int n = 0;
        for (int i = from + 1; i < from + count; i++)
        {
            if (!(a[i - 1] < 0 && a[i] >= 0)) continue;
            double at = i - 1 + a[i - 1] / (a[i - 1] - a[i]);
            if (first < 0) first = at; else n++;
            last = at;
        }
        return n * Rate / (last - first);
    }

    [Fact]
    public void ToneIsInTune_AndTuneMovesIt()
    {
        foreach (var (note, tune, hz) in new[] { (69, 0f, 440.0), (57, 12f, 440.0), (36, 0f, 65.41) })
        {
            var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
            host.Publish(Groove(s =>
            {
                s.Track[1].Machine = GrooveMachine.Tone;
                float[] p = s.Track[1].Params = GrooveMachines.Defaults(GrooveMachine.Tone);
                p[(int)GrooveParam.Src1] = p[(int)GrooveParam.Src2] = 0; // plain triangle
                p[(int)GrooveParam.Cutoff] = 20000;
                p[(int)GrooveParam.Tune] = tune;
            }));
            host.Key(1, note, 1, true);
            Assert.InRange(Frequency(Listen(host, 8), 4000, 40000), hz * 0.999, hz * 1.001);
        }
    }

    [Fact]
    public void RetriggeringASustainedTone_DoesntClick()
    {
        GrooveSnapshot s = Groove(s =>
        {
            s.Track[1].Machine = GrooveMachine.Tone;
            float[] p = s.Track[1].Params = GrooveMachines.Defaults(GrooveMachine.Tone);
            p[(int)GrooveParam.Src1] = p[(int)GrooveParam.Src2] = 0;
            p[(int)GrooveParam.Cutoff] = 20000;
            p[(int)GrooveParam.AmpAttack] = 0.005f;
            p[(int)GrooveParam.Gate] = 4;
            for (int i = 0; i < 16; i += 3) Trig(s, 1, i);
        });
        float[] a = Play(s, 16);
        float jump = 0;
        for (int i = 1; i < a.Length; i++) jump = MathF.Max(jump, MathF.Abs(a[i] - a[i - 1]));
        Assert.True(jump < 0.03f, $"jump {jump}");
    }

    [Fact]
    public void AHitAfterSilence_KeepsItsAttack()
    {
        var flat = new float[4800];
        Array.Fill(flat, 0.5f);
        float[] a = Play(Groove(s => { s.Track[0].Sample = new PreviewClip(flat, null, Rate); Trig(s, 0, 0); Trig(s, 0, 8); }), 10);
        int at = Array.FindIndex(a, 4 * StepSamples, v => MathF.Abs(v) > 1e-4f);
        // Only the half-millisecond declick shapes it: partway through that, it's partway up.
        Assert.InRange(a[at + 12] / a[at + 1000], 0.4f, 0.75f);
        Assert.InRange(a[at + 26] / a[at + 1000], 0.98f, 1.02f);
    }

    [Fact]
    public void Hold_IsATime_WhateverTheTrigsLength()
    {
        float LevelAt(float hold, double step)
        {
            var flat = new float[Rate];
            Array.Fill(flat, 0.5f);
            return Play(Groove(s =>
            {
                s.Track[0].Sample = new PreviewClip(flat, null, Rate);
                s.Track[0].Params[(int)GrooveParam.AmpHold] = hold;
                s.Track[0].Params[(int)GrooveParam.AmpDecay] = 0.01f;
                s.Track[0].Params[(int)GrooveParam.Gate] = 1;
                Trig(s, 0, 0);
            }), 6)[(int)(step * StepSamples)];
        }
        Assert.True(LevelAt(0, 0.8) > 0.2f);
        Assert.True(LevelAt(0, 2) < 0.01f);    // the trig's one step
        Assert.True(LevelAt(0.5f, 3) > 0.2f);  // half a second is four
        Assert.True(LevelAt(0.5f, 5) < 0.01f);
    }

    [Fact]
    public void ASample_PlaysBackwards_WhenItsEndComesFirst()
    {
        var ramp = new float[4800];
        for (int i = 0; i < ramp.Length; i++) ramp[i] = i / 4800f;
        float[] a = Play(Groove(s =>
        {
            s.Track[0].Sample = new PreviewClip(ramp, null, Rate);
            s.Track[0].Params[(int)GrooveParam.Src1] = 1;
            s.Track[0].Params[(int)GrooveParam.Src2] = 0;
            Trig(s, 0, 0);
        }), 2);
        Assert.True(a[500] > a[2000] && a[2000] > a[4000] && a[4000] > 0.1f);
    }

    [Fact]
    public void Duck_PushesTheOthersDown_UnderTrackOne()
    {
        float[] Level(float duck)
        {
            var flat = new float[Rate];
            Array.Fill(flat, 0.3f);
            return Play(Groove(s =>
            {
                s.Duck = duck;
                s.Track[0].Machine = GrooveMachine.Kick;
                s.Track[0].Params = GrooveMachines.Defaults(GrooveMachine.Kick);
                s.Track[1].Sample = new PreviewClip(flat, null, Rate);
                s.Track[1].Params[(int)GrooveParam.Gate] = 8;
                Trig(s, 0, 4);
                Trig(s, 1, 0);
            }), 8);
        }
        float[] plain = Level(0), ducked = Level(1);
        int before = 3 * StepSamples, under = (int)(4.1 * StepSamples);
        Assert.Equal(plain[before], ducked[before], 3);
        // The kick itself is the same in both, so the difference is what DUCK took from track 2.
        Assert.True(plain[under] - ducked[under] > 0.15f);
    }

    [Fact]
    public void APatchTrack_PlaysItsChordsThroughItsSynth()
    {
        GrooveSnapshot s = Groove(s =>
        {
            s.Track[4].Machine = GrooveMachine.Patch;
            s.Track[4].Params = GrooveMachines.Defaults(GrooveMachine.Patch);
            s.Track[4].Patch = [];
            Trig(s, 4, 2, L(GrooveParam.Src1, (int)ChordType.Minor7));
        });
        float[] a = Play(s, 8);
        Assert.All(a[..(StepSamples * 2 - 64)], v => Assert.Equal(0f, v));
        Assert.True(a.Max(MathF.Abs) > 0.05f);
    }

    [Fact]
    public void Export_IsExactlyAsLongAsTheLoop_AndWrapsItsTail()
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
        GrooveSnapshot s = Groove(s =>
        {
            Trig(s, 0, 15);
            s.Track[0].Params[(int)GrooveParam.Space] = 1;
            s.SpaceDecay = 3;
        });
        float[] a = host.Render(s, 0, 4, Rate);
        Assert.Equal(16 * StepSamples * 2, a.Length);
        // Nothing plays in the first 15 steps: what's there is the reverb of step 16 coming round.
        Assert.True(a[..(StepSamples * 4)].Max(MathF.Abs) > 0.003f);
        float seam = MathF.Abs(a[0] - a[^2]);
        Assert.True(seam < 0.05f, $"seam {seam}");
    }

    [Fact]
    public void LiveMix_DoesNotAllocate()
    {
        var host = new GrooveHost(Rate, ContentLibrary.BuiltIn);
        GrooveSnapshot s = Groove(s =>
        {
            s.Chain = [0, 1];
            s.Duck = s.Compress = 0.5f;
            for (int t = 0; t < 8; t++)
            {
                s.Track[t].Machine = (GrooveMachine)t;
                float[] p = s.Track[t].Params = GrooveMachines.Defaults((GrooveMachine)t);
                p[(int)GrooveParam.LfoDepth] = 0.5f;
                p[(int)GrooveParam.Space] = p[(int)GrooveParam.Echo] = p[(int)GrooveParam.Drive] = p[(int)GrooveParam.RateCrush] = 0.3f;
                p[(int)GrooveParam.Bits] = 8;
                p[(int)GrooveParam.Cutoff] = 3000;
                for (int i = 0; i < 16; i++)
                {
                    Trig(s, 0, t, i, [L(GrooveParam.RetrigRate, i % 8), If(TrigConditionKind.Percent, 75)]);
                    Trig(s, 1, t, i, [If(TrigConditionKind.Neighbor), L(GrooveParam.Tune, 3)]);
                }
            }
            s.Track[7].Patch = [];
        });
        host.Publish(s);
        host.Play();
        var engine = new SynthEngine(Rate) { MixIn = new MixInGroup(host.MixIn) };
        var buffer = new float[512];
        for (int i = 0; i < 3000; i++) engine.Render(buffer, 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3000; i++)
        {
            if (i % 50 == 0) { host.Key(i / 50 % 8, 60, 1, true); host.CueFill(); }
            if (i % 50 == 25) host.Key(i / 50 % 8, 60, 0, false);
            engine.Render(buffer, 2);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
