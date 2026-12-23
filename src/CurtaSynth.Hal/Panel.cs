namespace CurtaSynth.Hal;

/// <summary>The fixed physical layout every host must provide.</summary>
public static class Panel
{
    public const int ScreenWidth = 320;
    public const int ScreenHeight = 240;

    /// <summary>Grey levels per pixel (0 = off). 4 bits: enough for phosphor-style decay.</summary>
    public const int Levels = 16;

    /// <summary>
    /// Displays, side by side: the main screen (left) and the second screen (right), each
    /// <see cref="ScreenWidth"/> × <see cref="ScreenHeight"/>. The second screen keeps a scope
    /// band at the top; the rest of it extends the current page.
    /// </summary>
    public const int ScreenCount = 2;

    /// <summary>Encoders in the bank under each screen.</summary>
    public const int EncodersPerScreen = 4;

    /// <summary>
    /// Parameter encoders, left to right: 0–3 under the main screen, 4–7 under the second.
    /// One per on-screen parameter cell.
    /// </summary>
    public const int ParamEncoderCount = EncodersPerScreen * ScreenCount;

    /// <summary>The rightmost encoder: selects pages unless the current page claims it.</summary>
    public const int PageEncoder = ParamEncoderCount;

    /// <summary>All endless encoders, parameter encoders first.</summary>
    public const int EncoderCount = ParamEncoderCount + 1;

    /// <summary>
    /// Trig pads, two rows of 8. The desktop shows them in place of the piano while the UI wants
    /// them; hardware has the keypad matrix. Optional: whatever they do has a way on the encoders.
    /// </summary>
    public const int PadCount = 16;
}

public enum PanelButton
{
    Shift,
    OctaveDown,
    OctaveUp,
    /// <summary>Back to the main menu from anywhere.</summary>
    Menu,
    /// <summary>Transport: start / stop the CREATE project, or the groove while in GROOVE.</summary>
    Play,
    /// <summary>GROOVE: the pads edit the steps (grid recording). With Shift: record playing live.</summary>
    Record,
    /// <summary>GROOVE: the next pad picks a track (1–8) or mutes one (9–16).</summary>
    Track,
    /// <summary>GROOVE: the next pad picks a pattern. With Shift: adds it to the chain.</summary>
    Pattern,
    /// <summary>GROOVE: swaps the pads for the piano, which plays the selected track.</summary>
    Keys,
}

/// <summary>
/// Output side of the panel: things the UI lights up besides the screen.
/// Desktop draws these, hardware drives LEDs / mini LCDs.
/// </summary>
public interface IPanelFeedback
{
    /// <summary>LED ring around an encoder. <paramref name="position"/> 0..1, or negative for unassigned (all off).</summary>
    void SetEncoderRing(int encoder, float position);

    /// <summary>Short label for an encoder (future per-control mini LCDs).</summary>
    void SetEncoderLabel(int encoder, string label);

    /// <summary>Whether the pads are in use (the desktop then shows them instead of the piano).</summary>
    void SetPadsActive(bool active);

    /// <summary>A pad's light, 0..<see cref="Panel.Levels"/>-1, and what it does.</summary>
    void SetPad(int pad, byte level, string label);

    /// <summary>A button's light and label. An empty label means it does nothing here.</summary>
    void SetButton(PanelButton button, bool lit, string label);
}

public static class IPanelFeedbackExtensions
{
    /// <summary>Ring position meaning "no parameter on this encoder": all LEDs off.</summary>
    public const float Unassigned = -1f;
}
