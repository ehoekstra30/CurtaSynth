using CurtaSynth.Core;
using CurtaSynth.Hal;

namespace CurtaSynth.Ui;

/// <summary>
/// Turns note keys into engine notes: applies the octave shift and remembers what each held
/// key actually started (and where it was sent), so changing octave or the target while
/// holding a key can't leave a stuck note.
/// </summary>
public sealed class NoteInput(IEngineLink engine)
{
    private readonly Action<EngineCommand> _live = c => engine.Send(c);
    private readonly Dictionary<int, Action<EngineCommand>> _target = [];

    /// <summary>Where new notes go, or null for the live synth (e.g. a CREATE layer's synth).</summary>
    public Func<Action<EngineCommand>?>? Route { get; set; }

    public const int MinOctave = -4;
    public const int MaxOctave = 4;

    private readonly Dictionary<int, int> _held = []; // key note -> sounding note

    /// <summary>Octave shift in octaves; 0 means the A key plays A4 (440 Hz).</summary>
    public int Octave { get; private set; }

    /// <summary>Most recently started note, for displays. Null until something has been played.</summary>
    public int? LastNote { get; private set; }

    public int HeldCount => _held.Count;

    /// <summary>Lowest note held on this input, or null when none is.</summary>
    public int? LowestHeld
    {
        get
        {
            int? lowest = null;
            foreach (int note in _held.Values)
                if (lowest is not int l || note < l) lowest = note;
            return lowest;
        }
    }

    public void Handle(in ControlEvent e)
    {
        if (e.Kind != ControlKind.Note) return;
        if (e.Pressed)
        {
            if (_held.ContainsKey(e.Index)) return;
            int note = Math.Clamp(e.Index + Octave * 12, 0, 127);
            Action<EngineCommand> send = Route?.Invoke() ?? _live;
            _held[e.Index] = note;
            _target[e.Index] = send;
            LastNote = note;
            send(EngineCommand.NoteOn(note, e.Value));
        }
        else if (_held.Remove(e.Index, out int note))
        {
            _target.Remove(e.Index, out var send);
            (send ?? _live)(EngineCommand.NoteOff(note));
        }
    }

    public void ShiftOctave(int delta) => Octave = Math.Clamp(Octave + delta, MinOctave, MaxOctave);

    /// <summary>A note played elsewhere (MIDI goes straight to the engine): just remember it for displays.</summary>
    public void Observe(int note) => LastNote = note;
}
