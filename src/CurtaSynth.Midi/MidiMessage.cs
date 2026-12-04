namespace CurtaSynth.Midi;

/// <summary>A channel-voice MIDI message (the only kind a synth acts on).</summary>
public readonly record struct MidiMessage(byte Status, byte Data1, byte Data2)
{
    public int Kind => Status & 0xF0;        // 0x80 note off, 0x90 note on, 0xB0 CC, 0xD0 pressure, 0xE0 bend...
    public int Channel => (Status & 0x0F) + 1; // 1..16

    public const int NoteOff = 0x80, NoteOn = 0x90, PolyPressure = 0xA0, ControlChange = 0xB0,
        ProgramChange = 0xC0, ChannelPressure = 0xD0, PitchBend = 0xE0;

    /// <summary>Pitch bend as −1..1 (centre 8192 → 0).</summary>
    public float BendValue => ((Data2 << 7 | Data1) - 8192) / 8192f;
}

/// <summary>
/// Turns a MIDI byte stream into messages. Handles running status, real-time bytes
/// (clock, active sensing…) arriving mid-message, and skips SysEx.
/// </summary>
public sealed class MidiParser
{
    private byte _status;      // running status
    private byte _first;
    private int _have;         // data bytes collected for the current message
    private bool _inSysEx;

    public void Feed(ReadOnlySpan<byte> bytes, Action<MidiMessage> received)
    {
        foreach (byte b in bytes)
        {
            if (b >= 0xF8) continue;                    // real-time: may appear anywhere; nothing for us
            if (b == 0xF0) { _inSysEx = true; continue; }
            if (b == 0xF7) { _inSysEx = false; continue; }
            if (b >= 0x80)
            {
                _inSysEx = false;
                if (b >= 0xF0) { _status = 0; continue; } // system common: cancels running status
                _status = b;
                _have = 0;
                continue;
            }
            if (_inSysEx || _status == 0) continue;     // stray data byte

            int needed = (_status & 0xF0) is MidiMessage.ProgramChange or MidiMessage.ChannelPressure ? 1 : 2;
            if (_have == 0 && needed == 2) { _first = b; _have = 1; continue; }

            received(needed == 1 ? new MidiMessage(_status, b, 0) : new MidiMessage(_status, _first, b));
            _have = 0; // running status: the next data byte starts a new message with the same status
        }
    }
}
