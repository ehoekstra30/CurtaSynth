using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// Sampler model (an OSC 1 page; SOURCE is knob 4, START / END / LOOP the second bank): plays a sample across the keyboard, pitched from its root note (read from the
/// file name, e.g. renders named "PATCH D3"). START / END pick the region (END before START plays
/// backwards); LOOP repeats it. Hold + turn for fine START / END.
/// </summary>
public sealed class SamplerPage : OscModelPage
{
    private const int SourceKnob = 3;
    private readonly OscControls osc;
    private readonly BankSourceKnob _source; // SOURCE browses folders; sets osc.SmpSource

    public SamplerPage(IEngineLink engine, OscControls osc) : this(engine, osc, new BankSourceKnob(osc.Content, osc.SmpSource)) { }

    private SamplerPage(IEngineLink engine, OscControls osc, BankSourceKnob source)
        : base(engine, osc, OscModel.Sampler, source.Knob, osc.SmpStart, osc.SmpEnd, osc.SmpLoop)
    {
        this.osc = osc;
        _source = source;
    }

    public override void Enter(IPanelFeedback panel)
    {
        _source.Open();
        base.Enter(panel);
        osc.Content.Samples.Request((int)osc.SmpSource.Value);
    }

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _source.Knob && _source.Turned() is int index && index != (int)osc.SmpSource.Value)
        {
            if (Session?.BeforeChange(osc.SmpSource) == false) return; // undoable, like any patch edit
            osc.SmpSource.SetIndex(index);
            Apply(-1, osc.SmpSource);
        }
        if (control == osc.SmpSource) osc.Content.Samples.Request((int)control.Value);
    }

    protected override bool HasClickAction(int encoder) => encoder == SourceKnob ? _source.OnFolder : base.HasClickAction(encoder);

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder == SourceKnob && _source.Clicked()) SourceOpened();
        else base.OnEncoderClick(encoder);
    }

    /// <summary>Opening a folder lands on its first sample: select it too, so the old one stops playing.</summary>
    private void SourceOpened()
    {
        OnParamChanged(_source.Knob);
        RefreshEncoder(SourceKnob);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        if (_source.Browsing)
        {
            _source.Draw(fb, BodyTop + 3, BodyHeight - 4);
            return;
        }
        int index = (int)osc.SmpSource.Value;
        SampleSource? src = osc.Content.Samples.Get(index);
        DrawModelName(fb, osc.Content.Samples.Name(index));
        if (src is null)
        {
            DotFont.DrawCentered(fb, fb.Width / 2, BodyTop + 80, osc.Content.Samples.Error(index) is { } err ? $"ERROR: {err}" : "LOADING...", 8);
            return;
        }
        DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 14,
            $"ROOT {Tuning.NoteName(src.Root)}  {src.Seconds:0.00} S  {(src.IsStereo ? "ST" : "MONO")}", 7);

        int left = 8, width = fb.Width - 16, mid = BodyTop + BodyHeight / 2 + 6, half = 58;
        float start = osc.SmpStart.Value, end = osc.SmpEnd.Value;
        float lo = Math.Min(start, end), hi = Math.Max(start, end);
        float scale = 1f / MathF.Max(0.05f, src.Overview.Max()); // shape, not loudness: fill the height
        for (int x = 0; x < width; x++)
        {
            float t = x / (float)width;
            float peak = src.Overview[(int)(t * (src.Overview.Length - 1))] * scale;
            int h = Math.Max(1, (int)(peak * half));
            byte level = (byte)(t >= lo && t <= hi ? 8 : 3);
            for (int y = mid - h; y <= mid + h; y += 2) fb.Plot(left + x, y, level);
        }

        int sx = left + (int)(start * width), ex = left + (int)(end * width);
        fb.VLine(sx, mid - half - 6, 2 * half + 12, Framebuffer.Max);
        fb.VLine(ex, mid - half - 6, 2 * half + 12, 11);
        DotFont.Draw(fb, sx + 2, mid - half - 6, "S", Framebuffer.Max);
        DotFont.Draw(fb, ex + 2, mid - half - 6, "E", 11);
        DotFont.DrawCentered(fb, (sx + ex) / 2, mid + half + 2, end < start ? "< REVERSE" : osc.SmpLoop.Value > 0.5f ? "LOOP" : "ONE SHOT >", 7);

        if (Engine.SamplerPlayback.Position is float p)
            fb.VLine(left + (int)(p * width), mid - half, 2 * half, Framebuffer.Max);
    }
}
