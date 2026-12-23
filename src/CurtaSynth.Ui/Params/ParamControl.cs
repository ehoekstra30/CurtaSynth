using CurtaSynth.Core;

namespace CurtaSynth.Ui.Params;

/// <summary>
/// One engine parameter on an encoder: a stepped position (what the encoder moves), how a
/// step maps to an engine value, and how that value is shown on screen.
/// </summary>
public sealed class ParamControl
{
    private readonly Func<int, float> _toValue;
    private readonly Func<float, (string Value, string Unit)> _format;

    /// <param name="param">Engine parameter, or null for a UI-only control (e.g. a slot selector).</param>
    public ParamControl(string label, ParamId? param, int steps, int coarseStep, float initial,
        Func<int, float> toValue, Func<float, (string Value, string Unit)> format)
    {
        Label = label;
        Param = param;
        Steps = steps;
        CoarseStep = coarseStep;
        _toValue = toValue;
        _format = format;
        Index = DefaultIndex = NearestIndex(initial);
    }

    public string Label { get; }
    public ParamId? Param { get; }
    public int Steps { get; private set; }
    public int CoarseStep { get; }
    public int Index { get; private set; }
    /// <summary>The position the control started at (its INIT value).</summary>
    public int DefaultIndex { get; }

    /// <summary>
    /// What clicking this control's encoder does: the title of a page to jump to, decided at
    /// click time (so it can depend on the value, e.g. the selected model). Null = no action.
    /// </summary>
    public Func<string?>? ClickTarget { get; set; }

    public bool IsButton { get; private init; }

    /// <summary>The stored (edited, saved) value. Macros don't change it.</summary>
    public float Value => _toValue(Index);
    public float Position => Steps == 0 ? 0f : Index / (float)Steps;
    public (string Value, string Unit) Display => _format(Value);

    /// <summary>
    /// How far macros currently push this control, in steps. Working in steps means a macro
    /// follows the knob's own curve (exponential for times and frequencies, etc.).
    /// </summary>
    public float MacroOffset { get; set; }

    /// <summary>Stored position plus macro offset: what the engine actually gets.</summary>
    public int EffectiveIndex => Math.Clamp((int)MathF.Round(Index + MacroOffset), 0, Steps);
    public float EffectiveValue => _toValue(EffectiveIndex);

    /// <summary>The engine command for the effective value; null for UI-only controls.</summary>
    public EngineCommand? Command => Param is { } p ? EngineCommand.Set(p, EffectiveValue) : null;

    /// <returns>true if the value changed.</returns>
    public bool Turn(int delta, bool fine)
    {
        int next = Math.Clamp(Index + delta * (fine ? 1 : CoarseStep), 0, Steps);
        if (next == Index) return false;
        Index = next;
        return true;
    }

    /// <summary>The step whose value is closest to <paramref name="value"/> (patch loading). True if it changed.</summary>
    public bool SetValue(float value) => SetIndex(NearestIndex(value));

    /// <summary>Grows a choice list (e.g. a new sample appeared in the bank). Never shrinks.</summary>
    public void ExtendChoices(int count) => Steps = Math.Max(Steps, count - 1);

    /// <summary>Resizes a UI-only choice list (e.g. patches in the browsed bank), keeping the index in range.</summary>
    public void SetChoiceCount(int count)
    {
        Steps = Math.Max(0, count - 1);
        Index = Math.Min(Index, Steps);
    }

    /// <summary>Sets the position directly (e.g. a page editing a value by other means). True if it changed.</summary>
    public bool SetIndex(int index)
    {
        int next = Math.Clamp(index, 0, Steps);
        if (next == Index) return false;
        Index = next;
        return true;
    }

    public int NearestIndex(float value)
    {
        int best = 0;
        for (int i = 1; i <= Steps; i++)
            if (MathF.Abs(_toValue(i) - value) < MathF.Abs(_toValue(best) - value)) best = i;
        return best;
    }

    // ---- factories -------------------------------------------------------------------------

    public static ParamControl Choice(string label, ParamId? param, string[] names, int initial) =>
        new(label, param, names.Length - 1, 1, initial, i => i, v => (names[(int)v], ""));

    /// <summary>Pick one of <paramref name="count"/> items; <paramref name="format"/> turns an index into (value, unit) text.</summary>
    public static ParamControl Choice(string label, ParamId? param, int count, int initial, Func<int, (string, string)> format) =>
        new(label, param, Math.Max(0, count - 1), 1, initial, i => i, v => format((int)v));

    /// <summary>
    /// A click-only control (SAVE, GO…): turning does nothing, it has no position, and the
    /// strip shows just its label and <paramref name="display"/> text.
    /// </summary>
    public static ParamControl Button(string label, Func<(string, string)> display) =>
        new(label, null, 0, 0, 0, _ => 0, _ => display()) { IsButton = true };

    /// <summary>Pick from a list of values (e.g. FM ratios); the engine receives the value itself.</summary>
    public static ParamControl Values(string label, ParamId param, float[] values, float initial, Func<float, (string, string)> format) =>
        new(label, param, values.Length - 1, 1, initial, i => values[i], format);

    public static ParamControl Linear(string label, ParamId? param, float min, float max, int steps, int coarseStep,
        float initial, Func<float, (string, string)> format) =>
        new(label, param, steps, coarseStep, initial, i => min + (max - min) * i / steps, format);

    /// <summary>Exponential sweep, for times and frequencies. With <paramref name="zeroAtStart"/> step 0 means exactly 0 (off).</summary>
    public static ParamControl Exponential(string label, ParamId? param, float min, float max, int steps, int coarseStep,
        float initial, Func<float, (string, string)> format, bool zeroAtStart = false)
    {
        float ratio = max / min;
        Func<int, float> map = zeroAtStart
            ? i => i == 0 ? 0f : min * MathF.Pow(ratio, (i - 1) / (float)(steps - 1))
            : i => min * MathF.Pow(ratio, i / (float)steps);
        return new(label, param, steps, coarseStep, initial, map, format);
    }
}

/// <summary>Display formatting shared by pages: (big value, small unit line).</summary>
public static class Formats
{
    public static (string, string) Time(float seconds) => seconds switch
    {
        <= 0f => ("OFF", ""),
        < 0.01f => ($"{seconds * 1000:0.0}", "MS"),
        < 1f => ($"{seconds * 1000:0}", "MS"),
        < 10f => ($"{seconds:0.00}", "S"),
        _ => ($"{seconds:0.0}", "S"),
    };

    public static (string, string) Percent(float unit) => ($"{MathF.Round(unit * 100):0}", "%");

    public static (string, string) Hertz(float hz) => hz < 1000 ? ($"{hz:0}", "HZ") : ($"{hz / 1000:0.0#}", "KHZ");

    /// <summary>A low-pass that is out of the way at the top of its range.</summary>
    public static (string, string) HighCut(float hz) => hz >= 19500f ? ("OFF", "") : Hertz(hz);

    /// <summary>LFO rate: Hz when fast, seconds per cycle when slow (an ambient "period").</summary>
    public static (string, string) LfoRate(float hz) => hz switch
    {
        >= 10 => ($"{hz:0.0}", "HZ"),
        >= 1 => ($"{hz:0.00}", "HZ"),
        _ => (1 / hz >= 10 ? $"{1 / hz:0}" : $"{1 / hz:0.0}", "S CYCLE"),
    };

    public static (string, string) Pan(float pan)
    {
        int p = (int)MathF.Round(pan * 100);
        return p == 0 ? ("C", "CENTER") : p < 0 ? ($"L{-p}", "LEFT") : ($"R{p}", "RIGHT");
    }

    public static (string, string) Division(float index) => (NoteDivisions.Names[(int)index], "SYNC");

    public static (string, string) Degrees(float unit) => ($"{MathF.Round(unit * 360):0}", "DEG");

    /// <summary>Numbered item from a list: big number, name underneath (trimmed to fit a cell).</summary>
    public static (string, string) Indexed(int index, string name) =>
        ($"{index + 1:00}", name.Length > 12 ? name[..12] : name);

    /// <summary>Pitch offset in cents, shown in semitones ("+7", or "+7.05" when detuned).</summary>
    public static (string, string) Semitones(float cents)
    {
        int c = (int)MathF.Round(cents);
        if (c % 100 == 0) return (c > 0 ? $"+{c / 100}" : $"{c / 100}", "SEMI");
        return ($"{c / 100f:+0.00;-0.00}", "SEMI");
    }

    public static (string, string) Ratio(float ratio) => (ratio < 1 || ratio % 1 != 0 ? $"{ratio:0.##}" : $"{ratio:0}", "RATIO");

    public static (string, string) PerSecond(float rate) => (rate < 10 ? $"{rate:0.0}" : $"{rate:0}", "/ SEC");

    /// <summary>Signed percentage, e.g. scan speed.</summary>
    public static (string, string) SignedPercent(float unit)
    {
        int p = (int)MathF.Round(unit * 100);
        return (p > 0 ? $"+{p}" : $"{p}", "%");
    }

    public static (string, string) Decibels(float db) => (MathF.Round(db * 2) / 2 is var r && r > 0 ? $"+{r:0.#}" : $"{r:0.#}", "DB");

    public static (string, string) Milliseconds(float ms) => (ms < 10 ? $"{ms:0.0}" : $"{ms:0}", "MS");

    public static (string, string) Bits(float bits) => ($"{bits:0.#}", "BITS");

    public static (string, string) Cents(float cents) => (cents > 0 ? $"+{cents:0}" : $"{cents:0}", "CENT");

    /// <summary>Envelope curve -1..+1.</summary>
    public static (string, string) Curve(float curve)
    {
        int c = (int)MathF.Round(curve * 100);
        return c switch
        {
            0 => ("0", "LINEAR"),
            > 0 => ($"+{c}", "FAST"),
            _ => ($"{c}", "SLOW"),
        };
    }
}
