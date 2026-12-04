namespace CurtaSynth.Hal;

/// <summary>An sRGB colour.</summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>
/// How a screen's 16 levels look on glass: level 0 is <see cref="Off"/> (an unlit dot), the top
/// level is <see cref="On"/>, and <see cref="Gap"/> is the space between dots. Pages only ever
/// draw levels; the host turns them into colour with the theme its framebuffer carries.
/// </summary>
/// <param name="Name">Short name, shown on the SETTINGS knob and stored in settings.json.</param>
/// <param name="Note">What it's modelled on, shown under the name.</param>
/// <param name="Curve">Level response (level/15)^Curve: above 1 keeps dim glow dim (phosphor); below 1
/// lifts faint levels, so dark ink on a light LCD stays readable.</param>
public sealed record ScreenTheme(string Name, string Note, Rgb Off, Rgb On, Rgb Gap, float Curve = 1.4f);

/// <summary>The screen colour schemes, after retro terminals and displays. The first is the default.</summary>
public static class ScreenThemes
{
    public static readonly ScreenTheme Amber = new("AMBER", "P3 PHOSPHOR", new(30, 20, 10), new(255, 176, 72), new(10, 7, 4));

    public static readonly IReadOnlyList<ScreenTheme> All =
    [
        Amber,
        new("GREEN", "P1 PHOSPHOR", new(10, 26, 14), new(80, 255, 120), new(3, 9, 5)),   // VT100 / Apple II monitors
        new("WHITE", "P4 PHOSPHOR", new(22, 24, 28), new(225, 235, 245), new(7, 8, 10)),  // paper-white terminals
        new("BLUE", "COOL CRT", new(8, 20, 32), new(110, 210, 255), new(2, 6, 10)),       // blue-white mainframe terminals
        new("PLASMA", "GAS PLASMA", new(34, 10, 6), new(255, 96, 40), new(12, 3, 2)),      // red-orange plasma portables
        new("LCD", "HANDHELD", new(150, 168, 98), new(24, 38, 20), new(160, 178, 108), 0.75f),   // dark dots on a green LCD
    ];

    /// <summary>The theme with this name, or the default for an unknown or missing one.</summary>
    public static ScreenTheme Find(string? name)
    {
        foreach (ScreenTheme t in All)
            if (string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) return t;
        return Amber;
    }

    public static int IndexOf(ScreenTheme theme)
    {
        for (int i = 0; i < All.Count; i++)
            if (All[i] == theme) return i;
        return 0;
    }
}
