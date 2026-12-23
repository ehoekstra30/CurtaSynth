namespace CurtaSynth.Core;

/// <summary>
/// What the UI can see of MIDI input (devices, channel, live controllers). Implemented by the
/// host's MIDI layer; null when the platform has no MIDI support.
/// </summary>
public interface IMidiStatus
{
    /// <summary>Connected input devices, by name.</summary>
    IReadOnlyList<string> Devices { get; }

    /// <summary>0 = omni (all channels), 1..16 = only that channel.</summary>
    int Channel { get; set; }

    /// <summary>Increments on every message received (for an activity light).</summary>
    long Activity { get; }

    /// <summary>Most recent MIDI note-on, or null.</summary>
    int? LastNote { get; }

    bool IsHeld(int note);
    float PitchBend { get; }
    float ModWheel { get; }
    bool Sustain { get; }

    /// <summary>
    /// Takes a note-on (and its note-off) instead of the live synth when it returns true. Called
    /// on the MIDI thread, so it must not touch UI state.
    /// </summary>
    Func<EngineCommand, bool>? NoteRoute { get; set; }
}
