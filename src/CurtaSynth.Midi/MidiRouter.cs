using CurtaSynth.Core;

namespace CurtaSynth.Midi;

/// <summary>
/// Plays MIDI into the engine and keeps the state the UI shows. Messages arrive on device
/// threads; they're serialised here (a lock that only MIDI threads ever take) because the
/// engine's real-time queue allows a single producer.
/// </summary>
public sealed class MidiRouter(IEngineLink engine) : IMidiStatus
{
    private readonly object _gate = new();
    private readonly bool[] _held = new bool[128];
    private int _channel;
    private long _activity;
    private int _lastNote = -1;
    private float _bend, _wheel;
    private bool _sustain;

    /// <summary>Device names, kept up to date by the input layer.</summary>
    public IReadOnlyList<string> Devices { get; set; } = [];

    public int Channel
    {
        get => Volatile.Read(ref _channel);
        set => Volatile.Write(ref _channel, Math.Clamp(value, 0, 16));
    }

    public long Activity => Interlocked.Read(ref _activity);
    public int? LastNote => Volatile.Read(ref _lastNote) is >= 0 and var n ? n : null;
    public bool IsHeld(int note) => (uint)note < 128 && Volatile.Read(ref _held[note]);
    public float PitchBend => Volatile.Read(ref _bend);
    public float ModWheel => Volatile.Read(ref _wheel);
    public bool Sustain => Volatile.Read(ref _sustain);

    public void Handle(MidiMessage m)
    {
        int channel = Channel;
        if (channel != 0 && m.Channel != channel) return;

        lock (_gate)
        {
            Interlocked.Increment(ref _activity);
            switch (m.Kind)
            {
                case MidiMessage.NoteOn when m.Data2 > 0:
                    Volatile.Write(ref _held[m.Data1], true);
                    Volatile.Write(ref _lastNote, m.Data1);
                    engine.SendRealtime(EngineCommand.NoteOn(m.Data1, m.Data2 / 127f));
                    break;
                case MidiMessage.NoteOn:                       // velocity 0 = note off
                case MidiMessage.NoteOff:
                    Volatile.Write(ref _held[m.Data1], false);
                    engine.SendRealtime(EngineCommand.NoteOff(m.Data1));
                    break;
                case MidiMessage.PitchBend:
                    Volatile.Write(ref _bend, m.BendValue);
                    engine.SendRealtime(EngineCommand.Controller(EngineCommandType.PitchBend, m.BendValue));
                    break;
                case MidiMessage.ChannelPressure:
                    engine.SendRealtime(EngineCommand.Controller(EngineCommandType.Aftertouch, m.Data1 / 127f));
                    break;
                case MidiMessage.ControlChange:
                    ControlChange(m.Data1, m.Data2);
                    break;
            }
        }
    }

    private void ControlChange(int cc, int value)
    {
        switch (cc)
        {
            case 1:
                Volatile.Write(ref _wheel, value / 127f);
                engine.SendRealtime(EngineCommand.Controller(EngineCommandType.ModWheel, value / 127f));
                break;
            case 64:
                Volatile.Write(ref _sustain, value >= 64);
                engine.SendRealtime(EngineCommand.Controller(EngineCommandType.Sustain, value >= 64 ? 1f : 0f));
                break;
            case 120 or 123: // all sound off / all notes off
                Array.Clear(_held);
                engine.SendRealtime(EngineCommand.AllNotesOff());
                break;
        }
    }
}
