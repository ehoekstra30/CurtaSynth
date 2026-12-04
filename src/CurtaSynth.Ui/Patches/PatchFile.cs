using System.Text.Json;
using System.Text.Json.Serialization;

namespace CurtaSynth.Ui.Patches;

/// <summary>
/// A patch on disk. Parameters are stored by <c>ParamId</c> name with their engine values
/// (Hz, seconds, 0..1…), so patches survive knob-range changes. Wavetables and granular
/// sources are stored by name in <see cref="Content"/>, so they survive new files being
/// added to the banks. Anything missing loads as the INIT value; unknown keys are ignored.
/// </summary>
public sealed class PatchFile
{
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;
    public string Name { get; set; } = "";
    public Dictionary<string, float> Params { get; set; } = [];
    public Dictionary<string, string> Content { get; set; } = [];

    public string ToJson() => JsonSerializer.Serialize(this, PatchJson.Default.PatchFile);

    public static PatchFile FromJson(string json)
    {
        PatchFile file = JsonSerializer.Deserialize(json, PatchJson.Default.PatchFile)
            ?? throw new InvalidDataException("Empty patch file.");
        if (file.Format > CurrentFormat)
            throw new InvalidDataException($"Patch format {file.Format} is newer than this CurtaSynth ({CurrentFormat}).");
        // Older formats would be migrated here.
        return file;
    }
}

/// <summary>Source-generated JSON (no reflection: NativeAOT-safe).</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PatchFile))]
internal sealed partial class PatchJson : JsonSerializerContext;
