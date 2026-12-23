using CurtaSynth.Core;
using static CurtaSynth.Core.GrooveMachine;
using P = CurtaSynth.Core.GrooveParam;

namespace CurtaSynth.Ui.Groove;

/// <summary>The built-in kits (8 sounds, loaded from the MACHINE page) and the demo groove.</summary>
public static class GrooveKits
{
    private sealed record Sound(GrooveMachine Machine, string? Sample = null, params (P Param, float Value)[] Values);

    private static Sound S(GrooveMachine machine, params (P, float)[] values) => new(machine, null, values);
    private static Sound F(string file, params (P, float)[] values) => new(Sample, "Stock/Hits/" + file, values);

    public static readonly string[] Names = ["ROOM", "CLUB", "BOOM", "CRUNCH", "HANDS"];

    private static readonly Sound[][] Kits =
    [
        // ROOM: a plain kit to start from
        [
            S(Kick),
            S(Snare, (P.Space, 0.12f)),
            S(Clap, (P.Space, 0.18f), (P.Level, 0.65f)),
            S(Hat, (P.Level, 0.55f), (P.Pan, 0.15f)),
            S(Hat, (P.Src1, 0.75f), (P.Level, 0.45f), (P.Pan, 0.15f)),
            S(Perc, (P.Tune, -5), (P.Space, 0.15f), (P.Pan, -0.3f)),
            S(Tone, (P.Level, 0.7f)),
            S(Tone, (P.Note, 60), (P.Src1, 0.75f), (P.Src3, 0.3f), (P.Cutoff, 1800), (P.FilterType, 0), (P.Level, 0.4f), (P.Space, 0.35f), (P.Echo, 0.35f)),
        ],
        // CLUB: tight and bright, for four on the floor
        [
            S(Kick, (P.Src1, 0.42f), (P.Src2, 0.62f), (P.Src4, 0.5f), (P.Src5, 0.3f), (P.Drive, 0.2f), (P.Level, 0.85f)),
            S(Snare, (P.Src1, 0.4f), (P.Src2, 0.7f), (P.Tune, 2)),
            S(Clap, (P.Src1, 0.6f), (P.Space, 0.2f), (P.Level, 0.7f)),
            S(Hat, (P.Src1, 0.2f), (P.Src2, 0.65f), (P.Level, 0.5f)),
            S(Hat, (P.Src1, 0.7f), (P.Src2, 0.6f), (P.Level, 0.5f)),
            S(Perc, (P.Src2, 0.42f), (P.Src3, 0.6f), (P.Src1, 0.35f), (P.Tune, 7), (P.Level, 0.5f), (P.Echo, 0.25f)),
            S(Tone, (P.Src1, 0.5f), (P.Resonance, 0.5f), (P.Cutoff, 500), (P.FilterEnv, 0.5f), (P.AmpDecay, 0.15f), (P.Level, 0.7f)),
            S(Tone, (P.Note, 60), (P.Src1, 0.5f), (P.Src3, 0.5f), (P.Cutoff, 1400), (P.FilterEnv, 0.35f), (P.AmpDecay, 0.4f), (P.Level, 0.45f), (P.Space, 0.4f), (P.Echo, 0.3f)),
        ],
        // BOOM: long, low and slow
        [
            S(Kick, (P.Src1, 0.95f), (P.Src2, 0.4f), (P.Src3, 0.25f), (P.Src4, 0.15f), (P.Src5, 0.35f), (P.Tune, -2), (P.Level, 0.85f)),
            S(Snare, (P.Src1, 0.35f), (P.Src2, 0.75f), (P.Src3, 0.6f), (P.Tune, 3), (P.Space, 0.1f)),
            S(Clap, (P.Src1, 0.5f), (P.Src2, 0.55f), (P.Space, 0.25f), (P.Level, 0.7f)),
            S(Hat, (P.Src1, 0.15f), (P.Src2, 0.7f), (P.Src3, 0.4f), (P.Level, 0.5f)),
            S(Hat, (P.Src1, 0.6f), (P.Src2, 0.7f), (P.Src3, 0.4f), (P.Level, 0.45f)),
            S(Perc, (P.Src1, 0.3f), (P.Src2, 0.6f), (P.Src3, 0.35f), (P.Tune, 12), (P.Level, 0.5f), (P.Pan, 0.3f), (P.Space, 0.3f)),
            S(Tone, (P.Note, 33), (P.Src1, 0f), (P.Src2, 0.1f), (P.Src5, 0.4f), (P.Gate, 4), (P.Cutoff, 1200), (P.Level, 0.8f)),
            S(Tone, (P.Note, 69), (P.Src1, 0.2f), (P.Cutoff, 2400), (P.AmpDecay, 0.8f), (P.Level, 0.35f), (P.Space, 0.5f), (P.Echo, 0.4f)),
        ],
        // CRUNCH: low bits and overdrive
        [
            S(Kick, (P.Src5, 0.6f), (P.Drive, 0.5f), (P.Bits, 8), (P.Level, 0.75f)),
            S(Snare, (P.Bits, 6), (P.RateCrush, 0.45f), (P.Drive, 0.3f), (P.Level, 0.65f)),
            S(Clap, (P.RateCrush, 0.5f), (P.Level, 0.65f)),
            S(Hat, (P.Src3, 1f), (P.RateCrush, 0.3f), (P.Level, 0.45f)),
            S(Hat, (P.Src1, 0.65f), (P.Src3, 1f), (P.RateCrush, 0.3f), (P.Level, 0.4f)),
            S(Perc, (P.Src2, 0.75f), (P.Src3, 0.9f), (P.Src4, 0.6f), (P.RateCrush, 0.35f), (P.Level, 0.45f), (P.Echo, 0.3f)),
            S(Tone, (P.Src1, 1f), (P.Src4, 0.25f), (P.Drive, 0.4f), (P.Bits, 7), (P.Level, 0.6f)),
            S(Tone, (P.Note, 72), (P.Src1, 1f), (P.Src4, 0.15f), (P.AmpDecay, 0.12f), (P.Cutoff, 5000), (P.FilterEnv, 0f), (P.Level, 0.35f), (P.Echo, 0.45f)),
        ],
        // HANDS: the stock hand percussion over a soft kick
        [
            S(Kick, (P.Src1, 0.55f), (P.Src2, 0.3f), (P.Src4, 0.05f), (P.Level, 0.75f)),
            F("Conga/Tumba_HitN_v4_rr1_Sum.wav", (P.Space, 0.15f), (P.Pan, -0.2f)),
            F("Conga/Quinto_HitN_v3_rr1_Sum.wav", (P.Space, 0.15f), (P.Pan, 0.2f)),
            F("Bongos/BongoH_Hit1_v3_rr1_Mid.wav", (P.Space, 0.12f), (P.Pan, 0.35f)),
            F("Bongos/BongoL_Hit1_v3_rr1_Mid.wav", (P.Space, 0.12f), (P.Pan, 0.3f)),
            F("Darbuka/Darbuka_1_hit_vl2_rr1.wav", (P.Space, 0.15f), (P.Pan, -0.35f)),
            F("SLIT DRUM/SLIT DRUM 1.wav", (P.Space, 0.25f), (P.Echo, 0.15f)),
            F("FINGER CYMBALS/FINGER CYMBALS 1.wav", (P.Space, 0.4f), (P.Echo, 0.2f), (P.Level, 0.5f)),
        ],
    ];

    /// <summary>Replaces the sounds of all 8 tracks; patterns stay.</summary>
    public static void Apply(GrooveFile groove, int kit)
    {
        for (int i = 0; i < GrooveSnapshot.Tracks; i++)
        {
            Sound sound = Kits[kit][i];
            var track = new GrooveTrackFile { Mute = groove.Tracks[i].Mute };
            track.SetMachine(sound.Machine);
            float[] defaults = GrooveMachines.Defaults(sound.Machine);
            defaults.CopyTo(track.Values.AsSpan());
            track.Sample = sound.Sample;
            foreach (var (p, v) in sound.Values) track.Values[(int)p] = v;
            groove.Tracks[i] = track;
        }
    }

    public static GrooveFile New()
    {
        var g = new GrooveFile();
        g.Normalize();
        Apply(g, 0);
        return g;
    }

    /// <summary>A two-pattern example that shows the sequencer off: locks, conditions, retrigs, a chain, a fill.</summary>
    public static GrooveFile Demo()
    {
        var g = new GrooveFile { Name = "DEMO", Tempo = 124, Swing = 0.54f, Duck = 0.35f, Compress = 0.4f, Chain = [0, 0, 0, 1], ChainOn = true };
        g.Normalize();
        Apply(g, 1);
        int Cond(TrigConditionKind kind, int a = 0, int b = 0) => TrigCondition.IndexOf(new TrigCondition(kind, a, b));

        GroovePatternFile a = g.Patterns[0];
        Put(a, 0, [0, 4, 8, 12]);
        Put(a, 0, [14], (P.Condition, Cond(TrigConditionKind.Ratio, 4, 4)), (P.Velocity, 0.6f));
        Put(a, 2, [4, 12]);
        Put(a, 3, [0, 1, 3, 4, 5, 7, 8, 9, 11, 12, 13, 15]);
        foreach (GrooveStep s in a.Lanes[3].Steps.Where((s, i) => s.On && i % 2 == 0)) s.Locks[P.Velocity] = 0.55f;
        Put(a, 3, [7], (P.RetrigRate, 5), (P.RetrigCount, 3), (P.RetrigFade, -0.6f), (P.Condition, Cond(TrigConditionKind.Ratio, 2, 2)));
        Put(a, 4, [2, 6, 10, 14]);
        Put(a, 5, [3, 10], (P.Condition, Cond(TrigConditionKind.Percent, 67)));
        Put(a, 5, [13], (P.Tune, 12), (P.Condition, Cond(TrigConditionKind.Percent, 33)));
        a.Lanes[5].Length = 12;                                             // turns against the other tracks
        (int Step, int Note, float Cutoff)[] bass = [(0, 33, 400), (3, 33, 700), (6, 45, 500), (8, 33, 400), (10, 36, 900), (11, 33, 500), (14, 40, 1300)];
        foreach (var (step, note, cutoff) in bass) Put(a, 6, [step], (P.Note, note), (P.Cutoff, cutoff));
        Put(a, 7, [2], (P.Note, 57));
        Put(a, 7, [9], (P.Note, 64), (P.Cutoff, 2400), (P.Condition, Cond(TrigConditionKind.Ratio, 1, 2)));
        Put(a, 1, [10, 13, 15], (P.Condition, Cond(TrigConditionKind.Fill)));

        GroovePatternFile b = g.Patterns[1] = a.Clone();
        b.Lanes[0].Steps[12].Clear();
        Put(b, 1, [12], (P.RetrigRate, 5), (P.RetrigCount, 8), (P.RetrigFade, 0.8f));
        Put(b, 7, [2], (P.Note, 60));
        Put(b, 7, [9], (P.Note, 69), (P.Condition, 0));
        return g;
    }

    private static void Put(GroovePatternFile pattern, int track, int[] steps, params (P Param, float Value)[] locks)
    {
        foreach (int i in steps)
        {
            GrooveStep s = pattern.Lanes[track].Steps[i];
            s.On = true;
            foreach (var (p, v) in locks) s.Locks[p] = v;
        }
    }
}
