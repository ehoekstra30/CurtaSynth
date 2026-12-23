using System.Diagnostics;
using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Engine;

// Measures how much of one CPU core each synthesis model needs with every voice playing.
// Run on target hardware: dotnet run -c Release --project tests/CurtaSynth.Bench
const int Rate = 48000;
const int Block = 256;
const double Seconds = 5;

Console.WriteLine($"{Environment.ProcessorCount} cores, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");

var startup = Stopwatch.StartNew();
ContentLibrary content = ContentLibrary.BuiltInOnly();
Console.WriteLine($"Built-in content generated in {startup.ElapsedMilliseconds} ms");

foreach (bool full in new[] { false, true })
foreach (OscModel model in Enum.GetValues<OscModel>())
{
    var engine = new SynthEngine(Rate, content);
    if (full)
    {
        // A realistic patch: resonant filter, four active mod routings, all three effects.
        engine.Send(EngineCommand.Set(ParamId.FilterCutoff, 1200f));
        engine.Send(EngineCommand.Set(ParamId.FilterResonance, 0.5f));
        engine.Send(EngineCommand.Set(ParamId.FilterType, (int)FilterType.LowPass24));
        for (int s = 0; s < 4; s++) engine.Send(EngineCommand.Set(ModMatrix.AmountParam(s), 0.3f));
        engine.Send(EngineCommand.Set(ParamId.ChorusMix, 0.5f));
        engine.Send(EngineCommand.Set(ParamId.DelayMix, 0.4f));
        engine.Send(EngineCommand.Set(ParamId.ReverbMix, 0.4f));
        engine.Send(EngineCommand.Set(ParamId.Spread, 1f));
    }
    engine.Send(EngineCommand.Set(ParamId.OscModel, (int)model));
    engine.Send(EngineCommand.Set(ParamId.WtPosition, 0.5f));
    engine.Send(EngineCommand.Set(ParamId.FmAlgorithm, 0)); // all four operators chained
    for (int op = 0; op < 4; op++) engine.Send(EngineCommand.Set(ParamId.FmLevel1 + op, 0.6f));
    engine.Send(EngineCommand.Set(ParamId.GrDensity, 60f));  // dense cloud: ~7 overlapping grains per voice
    engine.Send(EngineCommand.Set(ParamId.GrSize, 0.12f));
    for (int n = 0; n < SynthEngine.VoiceCount; n++) engine.Send(EngineCommand.NoteOn(48 + n * 3)); // all voices busy: worst case

    var buffer = new float[Block * 2];
    int blocks = (int)(Seconds * Rate / Block);
    for (int i = 0; i < blocks / 10; i++) engine.Render(buffer, 2); // warm up / tier-up JIT

    var sw = Stopwatch.StartNew();
    for (int i = 0; i < blocks; i++) engine.Render(buffer, 2);
    sw.Stop();

    double load = sw.Elapsed.TotalSeconds / (blocks * (double)Block / Rate);
    Console.WriteLine($"{model,-10} {(full ? "+filter/mod/fx" : "dry"),-15} {engine.ActiveVoices,2} voices: {load * 100,6:0.00}% of one core  (realtime x{1 / load:0})");
}

// Worst case: all 16 voices, three oscillators + noise each, unison, drift, filter and effects.
{
    var engine = new SynthEngine(Rate, content);
    (ParamId, float)[] heavy =
    [
        (ParamId.Polyphony, 8), (ParamId.Unison, 2), (ParamId.Osc2Level, 0.7f), (ParamId.Osc3Level, 0.5f),
        (ParamId.Osc2Mod, (int)OscMod.Sync), (ParamId.NoiseLevel, 0.2f), (ParamId.Drift, 0.5f), (ParamId.Spread, 1f),
        (ParamId.FilterType, (int)FilterType.LowPass24), (ParamId.FilterCutoff, 1200f), (ParamId.FilterResonance, 0.5f),
        (ParamId.ChorusMix, 0.5f), (ParamId.DelayMix, 0.4f), (ParamId.ReverbMix, 0.4f),
    ];
    foreach (var (id, v) in heavy) engine.Send(EngineCommand.Set(id, v));
    for (int n = 0; n < 8; n++) engine.Send(EngineCommand.NoteOn(48 + n * 3));
    var buffer = new float[Block * 2];
    int blocks = (int)(Seconds * Rate / Block);
    for (int i = 0; i < blocks / 10; i++) engine.Render(buffer, 2);
    var sw = Stopwatch.StartNew();
    for (int i = 0; i < blocks; i++) engine.Render(buffer, 2);
    double load = sw.Elapsed.TotalSeconds / (blocks * (double)Block / Rate);
    Console.WriteLine($"Analog 3osc+noise, unison 2, 8 notes ({engine.ActiveVoices} voices) +filter/fx: {load * 100:0.00}% of one core");
}

// The effects alone: one quiet voice through all nine effects (PHASER at 12 stages), then each
// effect on its own over a dry baseline, so a slow one stands out on the Pi.
{
    (ParamId Mix, string Name)[] effects =
    [
        (ParamId.ChorusMix, "CHORUS"), (ParamId.DelayMix, "DELAY"), (ParamId.ReverbMix, "REVERB"), (ParamId.TremoloMix, "TREMOLO"),
        (ParamId.DriveMix, "DRIVE"), (ParamId.PhaserMix, "PHASER"), (ParamId.FlangerMix, "FLANGER"), (ParamId.CrushMix, "CRUSH"),
        (ParamId.EqMix, "EQ"),
    ];
    (ParamId, float)[] extras = []; // more settings for the next Measure
    double Measure(params ParamId[] on)
    {
        var engine = new SynthEngine(Rate, content);
        engine.Send(EngineCommand.Set(ParamId.PhaserStages, 12));
        engine.Send(EngineCommand.Set(ParamId.EqLow, 3f));
        foreach (ParamId mix in on) engine.Send(EngineCommand.Set(mix, 0.5f));
        foreach (var (id, v) in extras) engine.Send(EngineCommand.Set(id, v));
        engine.Send(EngineCommand.NoteOn(60));
        var buffer = new float[Block * 2];
        int blocks = (int)(Seconds * Rate / Block);
        for (int i = 0; i < blocks / 10; i++) engine.Render(buffer, 2);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < blocks; i++) engine.Render(buffer, 2);
        return sw.Elapsed.TotalSeconds / (blocks * (double)Block / Rate);
    }
    double dry = Measure();
    Console.WriteLine($"All nine effects, 1 voice: {Measure([.. effects.Select(e => e.Mix)]) * 100:0.00}% of one core (dry voice {dry * 100:0.00}%)");
    Console.WriteLine("  each effect alone, over dry: " +
        string.Join("  ", effects.Select(e => $"{e.Name} {(Measure(e.Mix) - dry) * 100:+0.00;-0.00}%")));

    // REVERB and DELAY with every optional stage running (shimmer, early reflections, all lines moving, ...).
    extras =
    [
        (ParamId.ReverbShimmer, 0.5f), (ParamId.ReverbEarly, 0.5f), (ParamId.ReverbMod, 1f), (ParamId.ReverbBass, 1.5f), (ParamId.ReverbDuck, 0.5f),
        (ParamId.ReverbLowCut, 200f), (ParamId.ReverbHighCut, 5000f), (ParamId.ReverbWidth, 1.3f),
        (ParamId.DelayDiffusion, 0.5f), (ParamId.DelayDrive, 0.5f), (ParamId.DelayMod, 0.5f), (ParamId.DelayDuck, 0.5f), (ParamId.DelayLowCut, 200f),
        (ParamId.DelayWidth, 0.5f),
    ];
    Console.WriteLine($"  with every option on: DELAY {(Measure(ParamId.DelayMix) - dry) * 100:+0.00;-0.00}%  REVERB {(Measure(ParamId.ReverbMix) - dry) * 100:+0.00;-0.00}%");
}

// CREATE scene: 4 sample layers (beds with movers, scatter) and 4 synth layers (sequenced chords, drones),
// through the SPACE and ECHO buses. Measures the project player alone (no live synth).
{
    var host = new CurtaSynth.Engine.Create.ProjectHost(Rate, content);
    var noise = new float[Rate * 4];
    var rng = new Random(1);
    for (int i = 0; i < noise.Length; i++) noise[i] = (float)(rng.NextDouble() - 0.5);
    var clip = new PreviewClip(noise, noise, Rate);
    var p = new ProjectSnapshot();
    for (int l = 0; l < 4; l++)
    {
        var layer = new LayerSnapshot
        {
            Type = LayerType.Sample, Sample = clip, SampleMode = l == 3 ? SampleMode.Scatter : SampleMode.Bed, Density = 60,
            Focus = 0.6f, Space = 0.4f, Echo = 0.2f,
        };
        layer.Mover[0] = new MoverSnapshot { Target = MotionTarget.Focus, Shape = MotionShape.Drift, Period = 20, Depth = 0.4f };
        layer.Mover[1] = new MoverSnapshot { Target = MotionTarget.Pan, Shape = MotionShape.Sine, Period = 7, Depth = 0.5f };
        p.Layer[l] = layer;
    }
    for (int l = 4; l < 8; l++)
    {
        var layer = new LayerSnapshot { Type = LayerType.Synth, Patch = [], SynthMode = l < 6 ? SynthMode.Sequence : SynthMode.Drone, Space = 0.3f, Length = 4 };
        for (int s = 0; s < 4; s++) layer.Steps[s] = new StepSnapshot { On = true, Note = 57 + s * 3, Chord = ChordType.Minor7, Probability = 1, Velocity = 0.8f };
        p.Layer[l] = layer;
    }
    host.Publish(p);
    host.Play();
    var l2 = new float[Block];
    var r2 = new float[Block];
    int blocks = (int)(Seconds * Rate / Block);
    for (int i = 0; i < blocks / 10; i++) host.MixIn.MixInto(l2, r2);
    var sw = Stopwatch.StartNew();
    for (int i = 0; i < blocks; i++) host.MixIn.MixInto(l2, r2);
    double load = sw.Elapsed.TotalSeconds / (blocks * (double)Block / Rate);
    Console.WriteLine($"CREATE scene, 4 sample + 4 synth layers (INIT patches), buses: {load * 100:0.00}% of one core");
}

// GROOVE: all eight tracks busy (six drum machines, a sample, an INIT patch) with filters, crush, LFOs, sends, duck and comp.
{
    var host = new CurtaSynth.Engine.Groove.GrooveHost(Rate, content);
    var noise = new float[Rate];
    var rng = new Random(1);
    for (int i = 0; i < noise.Length; i++) noise[i] = (float)(rng.NextDouble() - 0.5);
    var g = new GrooveSnapshot { Duck = 0.5f, Compress = 0.4f };
    for (int t = 0; t < GrooveSnapshot.Tracks; t++)
    {
        var machine = (GrooveMachine)t;
        float[] p = GrooveMachines.Defaults(machine);
        p[(int)GrooveParam.Cutoff] = 4000;
        p[(int)GrooveParam.LfoDepth] = p[(int)GrooveParam.Echo] = p[(int)GrooveParam.Space] = p[(int)GrooveParam.Drive] = 0.3f;
        p[(int)GrooveParam.Bits] = 12;
        g.Track[t].Machine = machine;
        g.Track[t].Params = p;
        if (machine == GrooveMachine.Sample) g.Track[t].Sample = new PreviewClip(noise, noise, Rate);
        if (machine == GrooveMachine.Patch) g.Track[t].Patch = [];
        for (int s = 0; s < 16; s++) g.Pattern[0].Lanes[t].Steps[s] = new GrooveStepSnapshot(true, [new GrooveLock(GrooveParam.Tune, s % 5)]);
    }
    host.Publish(g);
    host.Play();
    var l3 = new float[Block];
    var r3 = new float[Block];
    int blocks = (int)(Seconds * Rate / Block);
    for (int i = 0; i < blocks / 10; i++) host.MixIn.MixInto(l3, r3);
    var sw = Stopwatch.StartNew();
    for (int i = 0; i < blocks; i++) host.MixIn.MixInto(l3, r3);
    double load = sw.Elapsed.TotalSeconds / (blocks * (double)Block / Rate);
    Console.WriteLine($"GROOVE, 8 busy tracks with every effect: {load * 100:0.00}% of one core");
}
