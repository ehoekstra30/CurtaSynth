using CurtaSynth.Core;
using CurtaSynth.Engine.Dsp;

namespace CurtaSynth.Engine.Tests;

public class EnvelopeTests
{
    private const int Rate = 48000;

    private static EnvelopeSettings Settings(float a = 0.01f, float h = 0f, float d = 0.02f, float s = 0.5f, float r = 0.01f,
        float ac = 0f, float dc = 0f, float rc = 0f) =>
        new() { SampleRate = Rate, Attack = a, Hold = h, Decay = d, Sustain = s, Release = r, AttackCurve = ac, DecayCurve = dc, ReleaseCurve = rc };

    /// <summary>Runs the envelope for <paramref name="seconds"/>, calling Prepare every 256 samples like the engine.</summary>
    private static float Run(ref Envelope env, in EnvelopeSettings s, float seconds)
    {
        int n = (int)MathF.Round(seconds * Rate);
        float v = env.Value;
        for (int i = 0; i < n; i++)
        {
            if (i % 256 == 0) env.Prepare(s);
            v = env.Next(s);
        }
        return v;
    }

    [Fact]
    public void Adsr_HitsEachStageOnTime()
    {
        var s = Settings();
        var env = new Envelope();
        env.NoteOn(s);

        Assert.Equal(1f, Run(ref env, s, 0.01f), 2);                 // end of attack
        Assert.Equal(0.5f, Run(ref env, s, 0.02f), 2);               // end of decay
        Run(ref env, s, 0.001f);
        Assert.Equal(EnvelopeStage.Sustain, env.Stage);
        Assert.Equal(0.5f, Run(ref env, s, 0.5f), 3);                // holds sustain

        env.NoteOff(s);
        Assert.Equal(EnvelopeStage.Release, env.Stage);
        Assert.Equal(0f, Run(ref env, s, 0.0105f), 3);               // release lands exactly on zero
        Assert.False(env.IsActive);
    }

    [Fact]
    public void Hold_KeepsPeakBeforeDecay()
    {
        var s = Settings(a: 0.005f, h: 0.05f);
        var env = new Envelope();
        env.NoteOn(s);
        Run(ref env, s, 0.006f);
        Assert.Equal(EnvelopeStage.Hold, env.Stage);
        Assert.Equal(1f, Run(ref env, s, 0.04f), 4);
        Run(ref env, s, 0.012f);
        Assert.Equal(EnvelopeStage.Decay, env.Stage);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.6f)]
    [InlineData(-0.6f)]
    [InlineData(1f)]
    public void Attack_FollowsTheSameCurveTheUiDraws(float curve)
    {
        var s = Settings(a: 0.1f, ac: curve);
        foreach (float p in new[] { 0.25f, 0.5f, 0.75f })
        {
            var fresh = new Envelope();
            fresh.NoteOn(s);
            float v = Run(ref fresh, s, 0.1f * p);
            Assert.Equal(EnvelopeCurve.Shape(p, curve), v, 2);
        }
    }

    [Fact]
    public void CurveSign_PositiveIsFastStart()
    {
        Assert.True(EnvelopeCurve.Shape(0.5f, 0.6f) > 0.5f);
        Assert.Equal(0.5f, EnvelopeCurve.Shape(0.5f, 0f), 5);
        Assert.True(EnvelopeCurve.Shape(0.5f, -0.6f) < 0.5f);
    }

    [Fact]
    public void ReleaseMidAttack_StartsFromCurrentLevel()
    {
        var s = Settings(a: 0.1f, r: 0.1f);
        var env = new Envelope();
        env.NoteOn(s);
        float before = Run(ref env, s, 0.05f);
        env.NoteOff(s);
        float after = env.Next(s);
        Assert.InRange(before, 0.45f, 0.55f);
        Assert.InRange(after, before - 0.01f, before);
    }

    [Fact]
    public void RetriggerDuringRelease_DoesNotJumpToZero()
    {
        var s = Settings(r: 0.5f);
        var env = new Envelope();
        env.NoteOn(s);
        Run(ref env, s, 0.1f);
        env.NoteOff(s);
        float before = Run(ref env, s, 0.05f);
        env.NoteOn(s);
        float after = env.Next(s);
        Assert.True(before > 0.1f);
        Assert.True(after >= before, $"retrigger dropped from {before} to {after}");
    }

    [Fact]
    public void EditingDecayMidSegment_AppliesToThePlayingNote()
    {
        var s = Settings(a: 0.001f, d: 10f, s: 0f);
        var env = new Envelope();
        env.NoteOn(s);
        Run(ref env, s, 0.1f);
        s.Decay = 0.05f; // much shorter: should finish almost immediately
        Run(ref env, s, 0.06f);
        Assert.Equal(EnvelopeStage.Sustain, env.Stage);
    }
}
