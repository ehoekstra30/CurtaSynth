using System.Diagnostics;
using CurtaSynth.Core;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Patches;

/// <summary>
/// The patch being played and edited:
/// - what it was loaded from;
/// - its saved state (for "modified" and A/B compare);
/// - undo and redo.
/// Edits are grouped: consecutive turns of the same control within a second form one undo step.
/// </summary>
public sealed class PatchSession
{
    private const int MaxUndo = 100;
    private const double GroupSeconds = 1.0;

    private readonly PatchRegistry _registry;
    private readonly IEngineLink _engine;
    private readonly Func<double> _clock;
    private readonly List<int[]> _undo = [], _redo = [];
    private int[] _saved;
    private int[]? _compareStash;
    private ParamControl? _lastControl;
    private double _lastChange = double.NegativeInfinity;

    public PatchSession(PatchRegistry registry, PatchLibrary library, IEngineLink engine, Func<double>? clock = null)
    {
        _registry = registry;
        Library = library;
        _engine = engine;
        var stopwatch = Stopwatch.StartNew();
        _clock = clock ?? (() => stopwatch.Elapsed.TotalSeconds);
        _saved = registry.Snapshot();
        Current = library.Entries[0]; // INIT: the controls start at their defaults
    }

    public PatchLibrary Library { get; }
    public PatchRegistry Registry => _registry;
    public PatchEntry Current { get; private set; }
    public string Name => Current.Name;

    /// <summary>Where SAVE puts the patch by default: its own bank if that's writable, else USER.</summary>
    public string DefaultSaveBank =>
        Library.Banks.FirstOrDefault(b => b.Name == Current.Bank) is { ReadOnly: false } ? Current.Bank : PatchLibrary.UserBank;
    public bool IsComparing => _compareStash is not null;
    public bool IsModified => !PatchRegistry.SameState(_registry.Snapshot(), _saved) || IsComparing;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public IReadOnlyList<string> LastWarnings { get; private set; } = [];

    /// <summary>Raised after the whole patch changed (load, undo, compare): the UI refreshes.</summary>
    public event Action? Applied;

    /// <summary>
    /// Lets something claim the next edited control instead of it changing (macro LEARN).
    /// Return true to consume the edit.
    /// </summary>
    public Func<ParamControl, bool>? Intercept { get; set; }

    /// <summary>Called by pages just before a control changes, to record undo. False = the edit was captured; don't apply it.</summary>
    public bool BeforeChange(ParamControl control)
    {
        if (Intercept?.Invoke(control) == true) return false;
        if (control.Param is null) return true; // UI-only controls aren't part of the patch
        if (IsComparing) _compareStash = null; // editing while comparing: the saved version becomes the working copy

        double now = _clock();
        if (control != _lastControl || now - _lastChange > GroupSeconds)
        {
            _undo.Add(_registry.Snapshot());
            if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
            _redo.Clear();
        }
        _lastControl = control;
        _lastChange = now;
        return true;
    }

    public bool Undo() => Step(_undo, _redo);
    public bool Redo() => Step(_redo, _undo);

    private bool Step(List<int[]> from, List<int[]> to)
    {
        if (from.Count == 0) return false;
        _compareStash = null;
        to.Add(_registry.Snapshot());
        int[] state = from[^1];
        from.RemoveAt(from.Count - 1);
        _lastControl = null;
        Apply(state);
        return true;
    }

    /// <summary>A/B: flip between the edits and the last saved/loaded version.</summary>
    public void ToggleCompare()
    {
        if (_compareStash is null)
        {
            _compareStash = _registry.Snapshot();
            Apply(_saved);
        }
        else
        {
            int[] edits = _compareStash;
            _compareStash = null;
            Apply(edits);
        }
    }

    public void Load(PatchEntry entry)
    {
        LastWarnings = _registry.Apply(Library.Read(entry));
        Current = entry;
        _saved = _registry.Snapshot();
        _compareStash = null;
        _undo.Clear();
        _redo.Clear();
        _lastControl = null;
        SendAll();
    }

    public PatchEntry SaveAs(string name, string? bank = null)
    {
        if (_compareStash is not null) ToggleCompare(); // save the edits, not the comparison
        Current = Library.Save(bank ?? DefaultSaveBank, name, _registry.ToFile(name));
        _saved = _registry.Snapshot();
        return Current;
    }

    /// <summary>
    /// Deletes the current user patch from disk. The sound stays as it is, now an unsaved
    /// "UNTITLED" patch.
    /// </summary>
    public void DeleteCurrent()
    {
        string bank = Current.Bank;
        Library.Delete(Current);
        Current = new PatchEntry("UNTITLED", bank, PatchKind.Init, Builtin: _registry.ToFile("UNTITLED"));
        Applied?.Invoke();
    }

    private void Apply(int[] state)
    {
        _registry.Restore(state);
        SendAll();
    }

    private void SendAll()
    {
        foreach (EngineCommand c in _registry.Commands()) _engine.Send(c);
        Applied?.Invoke();
    }
}
