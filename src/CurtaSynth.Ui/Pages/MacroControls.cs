using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Four macro knobs, each pushing up to four parameters by its own depth (±100% of the target
/// knob's travel). Macros never change stored values: they add an offset (see
/// <see cref="ParamControl.MacroOffset"/>), so a macro back at 0 leaves everything as edited.
/// </summary>
public sealed class MacroControls
{
    public const int Count = 4, Slots = 4;

    private readonly IReadOnlyList<ParamControl> _targets;
    private readonly float[] _applied;

    /// <param name="targets">Everything a macro may push (every engine parameter except the macros themselves).</param>
    public MacroControls(IReadOnlyList<ParamControl> targets)
    {
        _targets = targets;
        _applied = new float[targets.Count];
        for (int m = 0; m < Count; m++)
        {
            int macro = m;
            Values[m] = ParamControl.Linear($"MACRO {m + 1}", ParamId.Macro1 + m, 0, 1, 100, 2, 0, Formats.Percent);
            Values[m].ClickTarget = () => PageKeys.MacroEdit(macro);
            for (int k = 0; k < Slots; k++)
            {
                int stride = ParamId.Macro2Target1 - ParamId.Macro1Target1;
                Targets[m, k] = ParamControl.Choice("TARGET", ParamId.Macro1Target1 + stride * m + k, targets.Count + 1, 0, Describe);
                Depths[m, k] = ParamControl.Linear("DEPTH", ParamId.Macro1Depth1 + stride * m + k, -1, 1, 200, 2, 0.5f, Formats.SignedPercent);
            }
        }
    }

    public ParamControl[] Values { get; } = new ParamControl[Count];
    public ParamControl[,] Targets { get; } = new ParamControl[Count, Slots];
    public ParamControl[,] Depths { get; } = new ParamControl[Count, Slots];

    public IEnumerable<ParamControl> All
    {
        get
        {
            foreach (ParamControl v in Values) yield return v;
            for (int m = 0; m < Count; m++)
                for (int k = 0; k < Slots; k++)
                {
                    yield return Targets[m, k];
                    yield return Depths[m, k];
                }
        }
    }

    /// <summary>The control a slot points at, or null.</summary>
    public ParamControl? TargetOf(int macro, int slot) =>
        Targets[macro, slot].Index is > 0 and var i && i <= _targets.Count ? _targets[i - 1] : null;

    private (string, string) Describe(int index)
    {
        if (index == 0 || index > _targets.Count) return ("NONE", "LEARN OR TURN");
        ParamControl c = _targets[index - 1];
        string id = c.Param?.ToString().ToUpperInvariant() ?? "";
        return (c.Label.Length > 6 ? c.Label[..6] : c.Label, id.Length > 12 ? id[..12] : id);
    }

    /// <summary>Target list position ↔ ParamId name, for saving macro targets by name in patches.</summary>
    public string TargetName(int index) => index > 0 && index <= _targets.Count ? _targets[index - 1].Param!.Value.ToString() : "";

    public int TargetIndex(string name)
    {
        for (int i = 0; i < _targets.Count; i++)
            if (_targets[i].Param?.ToString() == name) return i + 1;
        return -1;
    }

    /// <summary>
    /// Recomputes every target's offset from the macro values and assignments, and sends the
    /// targets whose effective value changed. Call after any macro change or patch load.
    /// </summary>
    public void Apply(IEngineLink engine)
    {
        Span<float> offsets = _applied.Length <= 512 ? stackalloc float[_applied.Length] : new float[_applied.Length];
        offsets.Clear();
        for (int m = 0; m < Count; m++)
        {
            float v = Values[m].Value;
            for (int k = 0; k < Slots; k++)
            {
                int t = Targets[m, k].Index - 1;
                if (t < 0 || t >= _targets.Count) continue;
                offsets[t] += Depths[m, k].Value * v * _targets[t].Steps;
            }
        }
        for (int t = 0; t < _targets.Count; t++)
        {
            if (offsets[t] == _applied[t]) continue;
            int before = _targets[t].EffectiveIndex;
            _targets[t].MacroOffset = _applied[t] = offsets[t];
            if (_targets[t].EffectiveIndex != before && _targets[t].Command is { } cmd) engine.Send(cmd);
        }
    }

    // ---- LEARN: the next control turned anywhere becomes this slot's target ---------------

    public (int Macro, int Slot)? Learning { get; private set; }

    /// <summary>Raised with the macro index when LEARN captured a control.</summary>
    public event Action<int>? Learned;

    public void BeginLearn(int macro, int slot) => Learning = (macro, slot);

    public void CancelLearn() => Learning = null;

    /// <summary>For <c>PatchSession.Intercept</c>: claims the control if LEARN is waiting for one.</summary>
    public bool TryLearn(ParamControl control)
    {
        if (Learning is not var (macro, slot)) return false;
        int index = -1;
        for (int i = 0; i < _targets.Count; i++)
            if (_targets[i] == control) index = i;
        if (index < 0) return false; // not assignable (e.g. a macro itself): let it turn normally
        Targets[macro, slot].SetIndex(index + 1);
        Learning = null;
        Learned?.Invoke(macro);
        return true;
    }
}
