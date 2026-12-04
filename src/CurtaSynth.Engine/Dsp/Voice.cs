namespace CurtaSynth.Engine.Dsp;

/// <summary>
/// One playing note. Holds state for every oscillator model, so switching models while a
/// note sounds just changes which state is advanced.
/// </summary>
internal struct Voice
{
    public Envelope Amp;
    public Envelope ModEnv;   // stepped at control rate
    public Lfo3 Lfos;         // used by LFOs in retrigger mode
    public VoiceFilter Filter;
    public int Note;
    public float Velocity;
    public float Random;      // −1..1, fixed per note (RANDOM source)
    public float SpreadPan;   // −1..1, fixed per note (SPREAD placement)
    public long StartedAt;    // for oldest-voice stealing

    // Values at the end of the previous control block, ramped from to avoid zipper noise.
    public float LastGain, LastPanL, LastPanR;

    // Oscillator section (beyond OSC 1's model)
    public Oscillator Osc2, Osc3;
    public double MasterPhase;   // OSC 1's cycle, tracked for hard sync whatever OSC 1's model is
    public float NoiseState;     // one-pole low-pass for noise colour
    public Rng NoiseRng;
    public Lfo3 Drift;           // independent pitch wander for OSC 1/2/3
    public float DriftRate;      // Hz, a little different per voice
    public float UnisonCents;    // this copy's detune within its unison stack
    public float UnisonGain;     // 1/√(unison count): stacks stay as loud as one voice
    public float GlideNote;      // the pitch actually sounding (fractional note), gliding toward Note
    public float VelocityGain;   // level from velocity and VELO sensitivity
    public bool Sustained;       // key released while the sustain pedal was down

    public Oscillator Analog;
    public double WavetablePhase;
    public FmVoice Fm;
    public GrainCloud Grains; // allocated once at engine start
    public int SampleIndex;   // sampler: which sample of the multisample set this note plays
    public double SamplePos;  // sampler read position (source samples); NaN = start on next render
}
