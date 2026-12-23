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

    private readonly Func<EngineCommand, bool>?[] _takenBy = new Func<EngineCommand, bool>?[128];
    private Func<EngineCommand, bool>? _noteRoute;
    public Func<EngineCommand, bool>? NoteRoute { get => Volatile.Read(ref _noteRoute); set => Volatile.Write(ref _noteRoute, value); }

    private void PlayNote(int note, float velocity)
    {
        EngineCommand on = EngineCommand.NoteOn(note, velocity);
        Func<EngineCommand, bool>? route = NoteRoute;
        if (route is null || !route(on))
        {
            route = null;
            engine.SendRealtime(on);
        }
        _takenBy[note] = route;
    }

    /// <summary>The note ends where it started, wherever notes go by now.</summary>
    private void EndNote(int note)
    {
        EngineCommand off = EngineCommand.NoteOff(note);
        if (_takenBy[note] is { } route) route(off);
        else engine.SendRealtime(off);
        _takenBy[note] = null;
    }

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
                    PlayNote(m.Data1, m.Data2 / 127f);
                    break;
                case MidiMessage.NoteOn:                       // velocity 0 = note off
                case MidiMessage.NoteOff:
                    Volatile.Write(ref _held[m.Data1], false);
                    EndNote(m.Data1);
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
                for (int n = 0; n < _takenBy.Length; n++) if (_takenBy[n] is not null) EndNote(n);
                engine.SendRealtime(EngineCommand.AllNotesOff());
                break;
        }
    }
}
