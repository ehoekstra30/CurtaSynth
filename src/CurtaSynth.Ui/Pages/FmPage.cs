using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// FM model: the OSC 1 page (ALGO and FEEDBACK on the second bank) and two detail pages, FM OPS
/// (ratios on the main bank, levels on the second) and FM ENV (decays and sustains). All draw
/// the current algorithm (<see cref="FmDiagram"/>), annotated with the values the page edits.
/// </summary>
public sealed class FmOscPage(IEngineLink engine, OscControls osc)
    : OscModelPage(engine, osc, OscModel.Fm, null, osc.FmAlgorithm, osc.FmFeedback)
{
    protected override void RenderBody(Framebuffer fb)
    {
        FmDiagram.Draw(fb, Osc, [Osc.FmRatio]);
        DrawModelName(fb, $"ALGO {(int)Osc.FmAlgorithm.Value + 1}");
    }
}

/// <summary>FM OPS or FM ENV: eight per-operator values, two per operator.</summary>
public sealed class FmPage : ParamPage
{
    private readonly OscControls _osc;
    private readonly ParamControl[][] _annotation;

    private FmPage(string title, IEngineLink engine, OscControls osc, ParamControl[][] annotation, params ParamControl?[] controls)
        : base(engine, controls)
    {
        Title = title;
        _osc = osc;
        _annotation = annotation;
    }

    public static IEnumerable<FmPage> All(IEngineLink engine, OscControls osc)
    {
        yield return new(PageKeys.FmOps, engine, osc, [osc.FmRatio, osc.FmLevel], [.. osc.FmRatio, .. osc.FmLevel]);
        yield return new(PageKeys.FmEnv, engine, osc, [osc.FmDecay, osc.FmSustain], [.. osc.FmDecay, .. osc.FmSustain]);
    }

    public override string Title { get; }
    public override string? Parent => PageKeys.Osc;
    public override bool IsVisible => _osc.CurrentModel == OscModel.Fm;

    protected override void RenderBody(Framebuffer fb)
    {
        FmDiagram.Draw(fb, _osc, _annotation);
        DotFont.Draw(fb, 4, ParamPage.BodyTop + 3, $"ALGO {(int)_osc.FmAlgorithm.Value + 1}", 9);
    }
}

/// <summary>
/// The current FM algorithm as connected operator boxes (carriers on the bottom row feeding
/// OUT), each annotated with one or two per-operator values.
/// </summary>
internal static class FmDiagram
{
    private const int BoxW = 40, BoxH = 20, MaxRowPitch = 40, ColGap = 70;
    private const int BodyTop = ParamPage.BodyTop, BodyHeight = ParamPage.BodyHeight;

    public static void Draw(Framebuffer fb, OscControls osc, ParamControl[][] annotation)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        int algo = (int)osc.FmAlgorithm.Value;

        // Depth = steps from the output: carriers 0, their modulators 1, ...
        Span<int> depth = stackalloc int[FmAlgorithms.Operators];
        for (int op = 0; op < FmAlgorithms.Operators; op++) depth[op] = FmAlgorithms.IsCarrier(algo, op) ? 0 : -1;
        for (int pass = 0; pass < FmAlgorithms.Operators; pass++)
            for (int target = 0; target < FmAlgorithms.Operators; target++)
                for (int src = 0; src < FmAlgorithms.Operators; src++)
                    if (depth[target] >= 0 && (FmAlgorithms.Modulators(algo, target) & (1 << src)) != 0)
                        depth[src] = Math.Max(depth[src], depth[target] + 1);

        Span<int> bx = stackalloc int[FmAlgorithms.Operators];
        Span<int> by = stackalloc int[FmAlgorithms.Operators];
        int outY = BodyTop + BodyHeight - 12;
        int maxDepth = 0;
        foreach (int d in depth) maxDepth = Math.Max(maxDepth, d);
        int bottomRow = outY - 10 - BoxH, topLimit = BodyTop + 16; // keep clear of the ALGO label
        int rowPitch = maxDepth == 0 ? 0 : Math.Min(MaxRowPitch, (bottomRow - topLimit) / maxDepth);
        for (int d = 0; d < FmAlgorithms.Operators; d++)
        {
            int count = 0;
            for (int op = 0; op < FmAlgorithms.Operators; op++) if (depth[op] == d) count++;
            int i = 0;
            for (int op = 0; op < FmAlgorithms.Operators; op++)
            {
                if (depth[op] != d) continue;
                bx[op] = fb.Width / 2 - (count - 1) * ColGap / 2 + i * ColGap - BoxW / 2;
                by[op] = bottomRow - d * rowPitch;
                i++;
            }
        }

        // Output bus.
        int minX = int.MaxValue, maxX = int.MinValue;
        for (int op = 0; op < FmAlgorithms.Operators; op++)
        {
            if (!FmAlgorithms.IsCarrier(algo, op)) continue;
            int cx = bx[op] + BoxW / 2;
            fb.VLine(cx, by[op] + BoxH, outY - by[op] - BoxH, 8);
            minX = Math.Min(minX, cx); maxX = Math.Max(maxX, cx);
        }
        fb.HLine(minX, outY, maxX - minX + 1, 8);
        DotFont.Draw(fb, maxX + 6, outY - 3, "OUT", 8);

        // Modulation wires, then boxes on top.
        for (int target = 0; target < FmAlgorithms.Operators; target++)
            for (int src = 0; src < FmAlgorithms.Operators; src++)
                if ((FmAlgorithms.Modulators(algo, target) & (1 << src)) != 0)
                    fb.Line(bx[src] + BoxW / 2, by[src] + BoxH, bx[target] + BoxW / 2, by[target], 9);

        // Feedback: a loop on operator 4's left side (its right side carries the value label).
        float feedback = osc.FmFeedback.Value;
        if (feedback > 0)
        {
            byte fl = (byte)(5 + 10 * feedback);
            int x = bx[3], y = by[3], cx = x + BoxW / 2;
            fb.HLine(x - 8, y + BoxH / 2, 8, fl);
            fb.VLine(x - 8, y - 5, BoxH / 2 + 6, fl);
            fb.HLine(x - 8, y - 5, cx - x + 9, fl);
            fb.VLine(cx, y - 5, 5, fl);
        }

        for (int op = 0; op < FmAlgorithms.Operators; op++) DrawOperator(fb, osc, annotation, algo, op, bx[op], by[op]);
    }

    private static void DrawOperator(Framebuffer fb, OscControls osc, ParamControl[][] annotation, int algo, int op, int x, int y)
    {
        bool carrier = FmAlgorithms.IsCarrier(algo, op);
        float level = osc.FmLevel[op].Value;
        fb.FillRect(x, y, BoxW, BoxH, 0);
        fb.Rect(x, y, BoxW, BoxH, (byte)(carrier ? 14 : 10));
        // Level as a fill bar along the bottom of the box.
        fb.FillRect(x + 2, y + BoxH - 4, (int)MathF.Round((BoxW - 4) * level), 2, (byte)(level > 0 ? 12 : 0));
        DotFont.DrawCentered(fb, x + BoxW / 2, y + 4, $"{op + 1}", Framebuffer.Max);

        // One value per line beside the box: 1 line centred, 2 stacked (the second dimmer).
        for (int line = 0; line < annotation.Length; line++)
        {
            var (value, _) = annotation[line][op].Display;
            int ly = annotation.Length == 1 ? y + 7 : y + 1 + line * 10;
            DotFont.Draw(fb, x + BoxW + 3, ly, value, (byte)(line == 0 ? 8 : 6));
        }
    }
}
