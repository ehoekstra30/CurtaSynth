namespace CurtaSynth.Core;

/// <summary>What the UI is allowed to see of the engine: a command queue in, telemetry out.</summary>
public interface IEngineLink
{
    int SampleRate { get; }

    /// <summary>Queue a command for the audio thread (UI thread only). Returns false if the queue is full.</summary>
    bool Send(in EngineCommand command);

    /// <summary>
    /// Queue a command from the one real-time input thread (MIDI), on a second queue so it
    /// needn't wait for the UI frame. Only one thread may call this.
    /// </summary>
    bool SendRealtime(in EngineCommand command);

    /// <summary>Mono tap of the voice mix (before effects), for scopes.</summary>
    SampleRing Scope { get; }

    /// <summary>Amp envelope position of the most recently played voice, for envelope displays.</summary>
    EnvelopeMonitor AmpEnvelope { get; }

    /// <summary>Grains of the most recently played voice (granular model), for the grain display.</summary>
    GrainMonitor Grains { get; }

    /// <summary>Mod envelope position of the most recently played voice.</summary>
    EnvelopeMonitor ModEnvelope { get; }

    LfoMonitor Lfos { get; }

    /// <summary>Stereo output peaks, after effects.</summary>
    LevelMonitor Output { get; }

    ArpMonitor Arp { get; }

    /// <summary>
    /// Plays a clip on the library's preview player (after the patch's effects, so auditioning
    /// never changes the patch's sound); null stops it. Safe from the UI thread.
    /// </summary>
    void Preview(PreviewClip? clip);

    PlaybackMonitor PreviewPlayback { get; }

    /// <summary>
    /// Plays a panel sound (a knob detent, a push or a button), mixed in after everything else
    /// at a fixed quiet level. Safe from the UI thread.
    /// </summary>
    void Click(PanelSound sound);

    /// <summary>Where the newest voice is in the sampler's source.</summary>
    PlaybackMonitor SamplerPlayback { get; }
}

/// <summary>The panel's mechanical sounds, played by <see cref="IEngineLink.Click"/>.</summary>
public enum PanelSound
{
    /// <summary>An encoder detent: a tiny bright tick.</summary>
    Detent,
    /// <summary>A push switch or button going down: a firmer click.</summary>
    Press,
    /// <summary>A push switch or button coming back up: a lighter click.</summary>
    Release,
}
