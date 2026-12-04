using SDL;

namespace CurtaSynth.Desktop;

/// <summary>
/// Computer-keyboard piano, tracker style. Top letter row = white keys, number row = black
/// keys (the number keys sit between the letters, like black keys between white ones):
///
///      2 3   5 6 7   9 0   =
///     Q W E R T Y U I O P [ ]
///     C D E F G A B C D E F G     Q = C4 (middle C), Y = A4 = 440 Hz, ] = G5
///
/// 1, 4, 8 and - are skipped where a piano has no black key (E–F, B–C).
/// Uses scancodes (physical positions), so it works the same on non-QWERTY layouts.
/// </summary>
internal static class PianoLayout
{
    public const int BaseNote = 60; // C4

    public static readonly (SDL_Scancode Key, string Label, bool Black)[] Keys =
    [
        (SDL_Scancode.SDL_SCANCODE_Q, "Q", false),            // C4
        (SDL_Scancode.SDL_SCANCODE_2, "2", true),             // C#
        (SDL_Scancode.SDL_SCANCODE_W, "W", false),            // D
        (SDL_Scancode.SDL_SCANCODE_3, "3", true),             // D#
        (SDL_Scancode.SDL_SCANCODE_E, "E", false),            // E
        (SDL_Scancode.SDL_SCANCODE_R, "R", false),            // F
        (SDL_Scancode.SDL_SCANCODE_5, "5", true),             // F#
        (SDL_Scancode.SDL_SCANCODE_T, "T", false),            // G
        (SDL_Scancode.SDL_SCANCODE_6, "6", true),             // G#
        (SDL_Scancode.SDL_SCANCODE_Y, "Y", false),            // A4 = 440 Hz
        (SDL_Scancode.SDL_SCANCODE_7, "7", true),             // A#
        (SDL_Scancode.SDL_SCANCODE_U, "U", false),            // B
        (SDL_Scancode.SDL_SCANCODE_I, "I", false),            // C5
        (SDL_Scancode.SDL_SCANCODE_9, "9", true),             // C#
        (SDL_Scancode.SDL_SCANCODE_O, "O", false),            // D
        (SDL_Scancode.SDL_SCANCODE_0, "0", true),             // D#
        (SDL_Scancode.SDL_SCANCODE_P, "P", false),            // E
        (SDL_Scancode.SDL_SCANCODE_LEFTBRACKET, "[", false),  // F
        (SDL_Scancode.SDL_SCANCODE_EQUALS, "=", true),        // F#
        (SDL_Scancode.SDL_SCANCODE_RIGHTBRACKET, "]", false), // G5
    ];

    public static int WhiteKeyCount => Keys.Count(k => !k.Black);

    public static int IndexOf(SDL_Scancode key)
    {
        for (int i = 0; i < Keys.Length; i++)
            if (Keys[i].Key == key) return i;
        return -1;
    }
}
