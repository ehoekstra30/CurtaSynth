using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Patches;

/// <summary>
/// Every engine parameter control in the UI, in a fixed order: the complete state of a patch.
/// Snapshots are just the controls' step indices, cheap enough to take on every edit (undo).
/// </summary>
public sealed class PatchRegistry
{
    private readonly ParamControl[] _controls;
    private readonly ContentLibrary _content;
    private readonly int[] _defaults;

    /// <summary>Choice parameters stored by name rather than number (e.g. macro targets), so patches survive list changes.</summary>
    private readonly Dictionary<ParamId, (Func<int, string> ToName, Func<string, int> FromName)> _named = [];

    public void StoreByName(ParamId param, Func<int, string> toName, Func<string, int> fromName) => _named[param] = (toName, fromName);

    public PatchRegistry(IEnumerable<ParamControl> controls, ContentLibrary content)
    {
        _controls = controls.Where(c => c.Param is not null).ToArray();
        _content = content;
        _defaults = Snapshot();

        var duplicate = _controls.GroupBy(c => c.Param).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new InvalidOperationException($"Parameter {duplicate.Key} registered twice.");
    }

    public IReadOnlyList<ParamControl> Controls => _controls;

    public int[] Snapshot() => _controls.Select(c => c.Index).ToArray();

    public void Restore(int[] snapshot)
    {
        for (int i = 0; i < _controls.Length && i < snapshot.Length; i++) _controls[i].SetIndex(snapshot[i]);
    }

    public static bool SameState(int[] a, int[] b) => a.AsSpan().SequenceEqual(b);

    /// <summary>The whole patch as engine commands (for the live engine or an offline render).</summary>
    public IReadOnlyList<EngineCommand> Commands() => _controls.Select(c => c.Command!.Value).ToArray();

    /// <summary>A patch file (null = INIT) as engine commands, leaving the live patch as it is.</summary>
    public EngineCommand[] CommandsOf(PatchFile? patch)
    {
        int[] live = Snapshot(); // borrow the controls to translate the file, then put the live patch back
        try
        {
            Apply(patch ?? new PatchFile());
            return [.. Commands()];
        }
        finally
        {
            Restore(live);
        }
    }

    public PatchFile ToFile(string name)
    {
        var file = new PatchFile { Name = name };
        foreach (ParamControl c in _controls)
        {
            ParamId id = c.Param!.Value;
            if (_named.TryGetValue(id, out var named))
            {
                string storedName = named.ToName(c.Index);
                if (storedName.Length > 0) file.Content[id.ToString()] = storedName;
                continue;
            }
            switch (id)
            {
                case ParamId.WtTable: file.Content[id.ToString()] = _content.Wavetables.Name((int)c.Value); break;
                case ParamId.GrSource or ParamId.SmpSource: file.Content[id.ToString()] = _content.Samples.Name((int)c.Value); break;
                default: file.Params[id.ToString()] = c.Value; break;
            }
        }
        return file;
    }

    /// <summary>Old parameter names still found in saved patches → their current names.</summary>
    private static readonly Dictionary<string, string> LegacyNames = new()
    {
        ["Osc1Fine"] = nameof(ParamId.Osc1Pitch), // FINE (±50 cents) became PITCH (±24 semitones, same units)
    };

    /// <summary>Resets to INIT, then applies the file. Returns problems worth showing (e.g. a missing sample).</summary>
    public List<string> Apply(PatchFile file)
    {
        var warnings = new List<string>();
        foreach (var (old, current) in LegacyNames)
            if (file.Params.Remove(old, out float v)) file.Params.TryAdd(current, v);
        // The three-effect FX ORDER (a permutation index) became the nine-effect chain, stored by name.
        if (file.Params.Remove("FxOrder", out float order))
            file.Content.TryAdd(nameof(ParamId.FxChain), FxChain.Describe(FxChain.FromLegacyOrder((int)order)));
        Restore(_defaults);
        foreach (ParamControl c in _controls)
        {
            ParamId id = c.Param!.Value;
            string key = id.ToString();
            if (file.Params.TryGetValue(key, out float value))
            {
                c.SetValue(value);
            }
            else if (file.Content.TryGetValue(key, out string? stored) && _named.TryGetValue(id, out var named))
            {
                int index = named.FromName(stored);
                if (index >= 0) c.SetIndex(index);
                else warnings.Add($"UNKNOWN {stored}");
            }
            else if (file.Content.TryGetValue(key, out string? name))
            {
                int index = id == ParamId.WtTable ? _content.Wavetables.IndexOf(name) : _content.Samples.IndexOf(name);
                if (index >= 0) c.SetIndex(index);
                else warnings.Add($"MISSING {name}");
            }
        }
        return warnings;
    }
}
