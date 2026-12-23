using System.Security.Cryptography;
using System.Text.Json;

namespace CurtaSynth.Content;

/// <summary>
/// The factory samples (instruments, ambient beds, hits, textures) ship next to the app in
/// <c>content/Samples/Stock</c> and are copied into the user's <c>Samples/Stock</c>, where
/// they behave like any other sample (browse, tag, use in patches and CREATE).
///
/// Copying happens once per factory <see cref="Version"/>: files the user already has are never
/// overwritten, and a file the user deleted only comes back with a newer factory set. The one
/// exception is a corrected factory file (<see cref="Superseded"/>), and only if the user never changed it.
/// </summary>
public static class FactoryContent
{
    /// <summary>Bump when files are added to or changed in content/Samples/Stock.</summary>
    public const string Version = "6";
    public const string Folder = "Stock";

    /// <summary>
    /// SHA-256 of old factory files that were since corrected, by path inside the stock folder
    /// (with '/'). An installed copy that still matches is replaced by the corrected file.
    /// </summary>
    private static readonly Dictionary<string, string> Superseded = new()
    {
        // Version 6: the recording was 38 cents sharp.
        ["Instruments/DAN TRANH/DAN TRANH C#4.wav"] = "D2EF1EFC114BBBC791DD16DF824AE652359763CA145A419248C4DD3262D6A5B2",
    };

    private const string OldFolder = "Factory"; // name before 2026-11-30
    private const string Marker = ".factory-version";

    /// <summary>Where the app's own copy lives (next to the executable).</summary>
    public static string ShippedDirectory => Path.Combine(AppContext.BaseDirectory, "content", "Samples", Folder);

    /// <summary>Copies missing factory files into <paramref name="root"/>/Samples/Stock. Returns how many were copied.</summary>
    public static int Install(string root, string? shipped = null)
    {
        shipped ??= ShippedDirectory;
        if (!Directory.Exists(shipped)) return 0;
        string target = Path.Combine(root, "Samples", Folder);
        string marker = Path.Combine(target, Marker);
        try
        {
            // Installed under the old name: move it (keeps the user's tags and edits, no duplicate set).
            string old = Path.Combine(root, "Samples", OldFolder);
            if (!Directory.Exists(target) && File.Exists(Path.Combine(old, Marker))) Directory.Move(old, target);

            // SpritePilot was previously installed beneath Ambient. Keep the user's samples and
            // library paths together by moving that folder to the new Stock root on upgrade.
            string oldSpritePilot = Path.Combine(target, "Ambient", "SPRITEPILOT");
            string newSpritePilot = Path.Combine(target, "SPRITEPILOT");
            if (Directory.Exists(oldSpritePilot) && !Directory.Exists(newSpritePilot))
            {
                Directory.Move(oldSpritePilot, newSpritePilot);
                RelocateSpritePilotIndex(root);
            }

            if (File.Exists(marker) && File.ReadAllText(marker).Trim() == Version) return 0;
            int copied = 0;
            foreach (string file in Directory.EnumerateFiles(shipped, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(shipped, file);
                string dest = Path.Combine(target, relative);
                if (File.Exists(dest) && !IsSuperseded(relative, dest)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, overwrite: true);
                copied++;
            }
            Directory.CreateDirectory(target);
            File.WriteAllText(marker, Version);
            return copied;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0; // read-only or full disk: the app still runs, just without the factory set
        }
    }

    private static bool IsSuperseded(string relative, string installed)
    {
        if (!Superseded.TryGetValue(relative.Replace('\\', '/'), out string? oldHash)) return false;
        using FileStream stream = File.OpenRead(installed);
        return Convert.ToHexString(SHA256.HashData(stream)) == oldHash;
    }

    private static void RelocateSpritePilotIndex(string root)
    {
        string indexPath = Path.Combine(root, "Samples", SampleLibrary.IndexFileName);
        if (!File.Exists(indexPath)) return;

        var index = JsonSerializer.Deserialize(File.ReadAllText(indexPath), LibraryJson.Default.LibraryIndexFile);
        if (index is null) return;

        const string oldPrefix = "Stock/Ambient/SPRITEPILOT/";
        const string newPrefix = "Stock/SPRITEPILOT/";
        var moved = index.Samples.Where(p => p.Key.StartsWith(oldPrefix, StringComparison.Ordinal)).ToArray();
        foreach (var (oldPath, record) in moved)
        {
            string newPath = newPrefix + oldPath[oldPrefix.Length..];
            if (index.Samples.TryGetValue(newPath, out var existing))
            {
                existing.Tags = existing.Tags.Concat(record.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (!existing.HasDetails && record.HasDetails)
                {
                    existing.Seconds = record.Seconds;
                    existing.SampleRate = record.SampleRate;
                    existing.Channels = record.Channels;
                    existing.Size = record.Size;
                    existing.Modified = record.Modified;
                    existing.Overview = record.Overview;
                }
            }
            else
            {
                index.Samples[newPath] = record;
            }
            index.Samples.Remove(oldPath);
        }

        if (moved.Length > 0)
            File.WriteAllText(indexPath, JsonSerializer.Serialize(index, LibraryJson.Default.LibraryIndexFile));
    }
}
