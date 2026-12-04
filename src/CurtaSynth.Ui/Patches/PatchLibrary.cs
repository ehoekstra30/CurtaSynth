namespace CurtaSynth.Ui.Patches;

/// <summary>One loadable patch: INIT, a factory preset, or a user file.</summary>
public sealed record PatchEntry(string Name, string Bank, PatchKind Kind, string? Path = null, PatchFile? Builtin = null);

public enum PatchKind { Init, Factory, User }

/// <summary>A folder of patches. FACTORY is built in and read-only; the rest are folders on disk.</summary>
public sealed record PatchBank(string Name, bool ReadOnly, string? Directory, IReadOnlyList<PatchEntry> Patches);

/// <summary>
/// Patches organised in banks (one level of folders, which suits encoders and a small screen):
///   FACTORY   INIT + built-in synth presets (read-only), then the other read-only factory
///             banks (KEYS+WINDS, STRINGS, TUNED PERC, PADS, GRAINS, NATURE: see FactoryPatches.Banks)
///   USER      loose files in &lt;content root&gt;/Patches/
///   &lt;NAME&gt;    each subfolder &lt;content root&gt;/Patches/&lt;NAME&gt;/
/// </summary>
public sealed class PatchLibrary
{
    public const int MaxNameLength = 16;
    public const string FactoryBank = "STOCK"; // the built-in bank (INIT + synth presets); short enough for a knob cell
    public const string UserBank = "USER";

    private readonly IReadOnlyList<PatchFile> _factory;
    private readonly Func<PatchFile, string> _bankOf;
    private readonly IReadOnlyList<string> _bankOrder;
    private readonly List<PatchBank> _banks = [];

    /// <param name="bankOf">Which read-only bank each factory preset goes in (default: FACTORY).</param>
    /// <param name="bankOrder">Order of the read-only banks (others follow in order of appearance).</param>
    public PatchLibrary(string? contentRoot, IReadOnlyList<PatchFile> factory, Func<PatchFile, string>? bankOf = null,
        IReadOnlyList<string>? bankOrder = null)
    {
        _bankOrder = bankOrder ?? [];
        Directory = contentRoot is null ? null : System.IO.Path.Combine(contentRoot, "Patches");
        _factory = factory;
        _bankOf = bankOf ?? (_ => FactoryBank);
        Refresh();
    }

    /// <summary>Names of the built-in (read-only) banks; user folders can't take these names.</summary>
    public IReadOnlyList<string> ReadOnlyBanks => [.. _banks.Where(b => b.ReadOnly).Select(b => b.Name)];

    /// <summary>Root of the user banks; null when there's no content folder (nothing can be saved).</summary>
    public string? Directory { get; }

    public IReadOnlyList<PatchBank> Banks => _banks;

    /// <summary>Banks you can save into (everything except FACTORY).</summary>
    public IEnumerable<PatchBank> WritableBanks => _banks.Where(b => !b.ReadOnly);

    /// <summary>Every patch in every bank, in browsing order.</summary>
    public IReadOnlyList<PatchEntry> Entries => _banks.SelectMany(b => b.Patches).ToList();

    public void Refresh()
    {
        _banks.Clear();
        _banks.Add(new PatchBank(FactoryBank, true, null,
        [
            new PatchEntry("INIT", FactoryBank, PatchKind.Init, Builtin: new PatchFile { Name = "INIT" }),
            .. _factory.Where(f => _bankOf(f) == FactoryBank).Select(f => new PatchEntry(f.Name, FactoryBank, PatchKind.Factory, Builtin: f)),
        ]));
        foreach (string bank in _factory.Select(_bankOf).Where(b => b != FactoryBank).Distinct()
                     .OrderBy(b => _bankOrder.Contains(b) ? _bankOrder.ToList().IndexOf(b) : int.MaxValue))
            _banks.Add(new PatchBank(bank, true, null,
                [.. _factory.Where(f => _bankOf(f) == bank).Select(f => new PatchEntry(f.Name, bank, PatchKind.Factory, Builtin: f))]));
        if (Directory is null) return;

        _banks.Add(new PatchBank(UserBank, false, Directory, Files(Directory, UserBank)));
        if (!System.IO.Directory.Exists(Directory)) return;
        foreach (string dir in System.IO.Directory.EnumerateDirectories(Directory).Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = System.IO.Path.GetFileName(dir).ToUpperInvariant();
            if (name is UserBank || _banks.Any(b => b.ReadOnly && b.Name == name)) continue; // reserved: would be confused with the built-in banks
            _banks.Add(new PatchBank(name, false, dir, Files(dir, name)));
        }
    }

    private static List<PatchEntry> Files(string dir, string bank) =>
        System.IO.Directory.Exists(dir)
            ? System.IO.Directory.EnumerateFiles(dir, "*.json").Order(StringComparer.OrdinalIgnoreCase)
                .Select(p => new PatchEntry(System.IO.Path.GetFileNameWithoutExtension(p), bank, PatchKind.User, p)).ToList()
            : [];

    public int BankIndex(string bank) => _banks.FindIndex(b => b.Name == bank);

    /// <summary>Where an entry is: (bank index, index within the bank), or (-1, -1).</summary>
    public (int Bank, int Patch) Locate(PatchEntry entry)
    {
        int b = BankIndex(entry.Bank);
        if (b < 0) return (-1, -1);
        int p = _banks[b].Patches.ToList().FindIndex(e => e.Kind == entry.Kind && e.Name == entry.Name);
        return (b, p);
    }

    public PatchFile Read(PatchEntry entry) =>
        entry.Builtin ?? PatchFile.FromJson(File.ReadAllText(entry.Path!));

    /// <summary>Writes a user patch into a bank (overwriting one with the same name) and returns its entry.</summary>
    public PatchEntry Save(string bank, string name, PatchFile file)
    {
        string dir = BankDirectory(bank);
        name = CleanName(name);
        file.Name = name;
        System.IO.Directory.CreateDirectory(dir);
        File.WriteAllText(System.IO.Path.Combine(dir, name + ".json"), file.ToJson());
        Refresh();
        string bankName = bank == UserBank ? UserBank : CleanName(bank);
        return Entries.First(e => e.Kind == PatchKind.User && e.Bank == bankName && e.Name == name);
    }

    /// <summary>Creates an empty bank folder and returns its (cleaned) name.</summary>
    public string CreateBank(string name)
    {
        string clean = CleanName(name);
        if (clean is UserBank || ReadOnlyBanks.Contains(clean)) clean += " 2";
        System.IO.Directory.CreateDirectory(BankDirectory(clean));
        Refresh();
        return clean;
    }

    /// <summary>Deletes a user patch file. Factory presets and INIT can't be deleted.</summary>
    public void Delete(PatchEntry entry)
    {
        if (entry.Kind != PatchKind.User || entry.Path is null) throw new InvalidOperationException("Only user patches can be deleted.");
        File.Delete(entry.Path);
        Refresh();
    }

    private string BankDirectory(string bank)
    {
        if (Directory is null) throw new InvalidOperationException("No content folder to save patches in.");
        if (ReadOnlyBanks.Contains(bank)) throw new InvalidOperationException($"The {bank} bank is read-only.");
        return bank == UserBank ? Directory : System.IO.Path.Combine(Directory, CleanName(bank));
    }

    /// <summary>Upper-case, trimmed, limited to characters that are safe in file names and on the display.</summary>
    public static string CleanName(string name)
    {
        string clean = new string(name.ToUpperInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '#' or '.').ToArray()).Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Trim('.').Length == 0 ? "PATCH" : clean;
    }
}
