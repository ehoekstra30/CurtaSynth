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
}

public enum PanelButton
{
    Shift,
    OctaveDown,
    OctaveUp,
    /// <summary>Back to the main menu from anywhere.</summary>
    Menu,
    /// <summary>Project transport: start / stop the CREATE project.</summary>
    Play,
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
}

public static class IPanelFeedbackExtensions
{
    /// <summary>Ring position meaning "no parameter on this encoder": all LEDs off.</summary>
    public const float Unassigned = -1f;
}
