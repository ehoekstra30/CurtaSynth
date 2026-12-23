namespace CurtaSynth.Hal;

public enum ControlKind
{
    /// <summary>Endless encoder turned: <see cref="ControlEvent.Delta"/> steps (+ = clockwise).</summary>
    EncoderTurn,
    /// <summary>Encoder push-switch: <see cref="ControlEvent.Pressed"/>.</summary>
    EncoderPush,
    /// <summary>Panel button: <see cref="ControlEvent.Pressed"/>.</summary>
    Button,
    /// <summary>Fader with fixed travel: <see cref="ControlEvent.Value"/> in 0..1.</summary>
    Fader,
    /// <summary>
    /// Note key: <see cref="ControlEvent.Index"/> is the MIDI note before octave shift,
    /// <see cref="ControlEvent.Value"/> velocity 0..1. The UI applies the current octave.
    /// </summary>
    Note,
    /// <summary>
    /// A typed character for text-entry pages, from a keyboard if the host has one.
    /// <see cref="ControlEvent.Index"/> is the character; see <see cref="TextKeys"/> for editing keys.
    /// </summary>
    Text,
    /// <summary>
    /// Trig pad (0..<see cref="Panel.PadCount"/>-1): <see cref="ControlEvent.Pressed"/>. Only while
    /// the UI shows pads (<see cref="IPanelFeedback.SetPadsActive"/>).
    /// </summary>
    Pad,
}

/// <summary>Editing "characters" carried by <see cref="ControlKind.Text"/> events.</summary>
public static class TextKeys
{
    public const char Backspace = '\b';
    public const char Delete = '\x7f';
    public const char Enter = '\r';
    public const char Cancel = '\x1b';
    public const char Left = '\u2190';
    public const char Right = '\u2192';
}

[Flags]
public enum ControlModifiers
{
    None = 0,
    /// <summary>Fine adjustment (desktop: Shift held, hardware: encoder held down).</summary>
    Fine = 1,
    /// <summary>The same key, on pads and buttons: their second function.</summary>
    Shift = Fine,
}

/// <summary>
/// One input from any source (mouse, keyboard, GPIO, MIDI) in hardware terms.
/// The UI never knows which physical device produced it.
/// </summary>
public readonly record struct ControlEvent(
    ControlKind Kind,
    int Index,
    int Delta = 0,
    bool Pressed = false,
    float Value = 0f,
    ControlModifiers Modifiers = ControlModifiers.None)
{
    public static ControlEvent Turn(int encoder, int delta, ControlModifiers mods = ControlModifiers.None)
        => new(ControlKind.EncoderTurn, encoder, Delta: delta, Modifiers: mods);

    public static ControlEvent Push(int encoder, bool pressed) => new(ControlKind.EncoderPush, encoder, Pressed: pressed);
    public static ControlEvent ButtonEvent(PanelButton button, bool pressed, ControlModifiers mods = ControlModifiers.None)
        => new(ControlKind.Button, (int)button, Pressed: pressed, Modifiers: mods);
    public static ControlEvent PadEvent(int pad, bool pressed, ControlModifiers mods = ControlModifiers.None)
        => new(ControlKind.Pad, pad, Pressed: pressed, Modifiers: mods);
    public static ControlEvent FaderMove(int fader, float value) => new(ControlKind.Fader, fader, Value: value);
    public static ControlEvent NoteEvent(int note, bool on, float velocity = 1f) => new(ControlKind.Note, note, Pressed: on, Value: velocity);
    public static ControlEvent TextChar(char c) => new(ControlKind.Text, c);
}
