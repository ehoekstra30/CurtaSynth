using System.Text.Json;
using System.Text.Json.Serialization;

namespace CurtaSynth.Ui;

/// <summary>
/// Machine settings that belong to this instrument, not to a patch (MIDI channel, tuning, screen and panel effects, ...).
/// Stored in &lt;content root&gt;/settings.json; missing or unreadable files just mean defaults.
/// </summary>
public sealed class SystemSettings
{
    public int MidiChannel { get; set; }
    public float A4Reference { get; set; } = 440f;
    public bool AutoPreview { get; set; } = true;

    /// <summary>VHS noise filter over both screens.</summary>
    public bool ScreenNoise { get; set; }

    /// <summary>Wipe between pages.</summary>
    public bool ScreenWipe { get; set; } = true;

    /// <summary>Knob detents and button clicks through the audio output.</summary>
    public bool PanelClicks { get; set; } = true;

    /// <summary>Screen colour scheme, by name (see <see cref="CurtaSynth.Hal.ScreenThemes"/>).</summary>
    public string ScreenTheme { get; set; } = CurtaSynth.Hal.ScreenThemes.Amber.Name;

    public static SystemSettings Load(string? root)
    {
        if (root is null) return new SystemSettings();
        try
        {
            string path = System.IO.Path.Combine(root, "settings.json");
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJson.Default.SystemSettings) ?? new SystemSettings()
                : new SystemSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new SystemSettings();
        }
    }

    public void Save(string? root)
    {
        if (root is null) return;
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(System.IO.Path.Combine(root, "settings.json"), JsonSerializer.Serialize(this, SettingsJson.Default.SystemSettings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not fatal: the setting still applies for this session.
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SystemSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
