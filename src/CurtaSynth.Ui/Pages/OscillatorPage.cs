using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// OSC 1, one page per synthesis model; only the selected model's page is visible, and turning
/// MODEL swaps it in place (pages with the same title stand in for each other, see
/// <see cref="UiRoot"/>). Every model page has MODEL, PITCH and LEVEL on knobs 1–3, an optional
/// fourth main-bank control, and the model's own controls on the second bank. The body is a
/// picture of the model (the live scope is pinned on the second screen).
/// </summary>
public abstract class OscModelPage : ParamPage
{
    private readonly OscModel _model;

    protected OscModelPage(IEngineLink engine, OscControls osc, OscModel model, ParamControl? fourth, params ParamControl?[] second)
        : base(engine, [osc.Model, osc.Pitch, osc.Osc1Mix, fourth, .. second, .. new ParamControl?[Panel.EncodersPerScreen - second.Length]])
    {
        Osc = osc;
        _model = model;
        OverrideLabel(2, "LEVEL");
    }

    protected OscControls Osc { get; }

    public sealed override string Title => PageKeys.Osc;
    public override bool IsVisible => Osc.CurrentModel == _model;

    // The level is shared with the MIXER (where clicking it leads here); from here it leads to the mixer.
    protected override bool HasClickAction(int encoder) => encoder == 2 || base.HasClickAction(encoder);

    protected override void OnEncoderClick(int encoder)
    {
        if (encoder == 2) Navigator?.GoTo(PageKeys.Mixer);
        else base.OnEncoderClick(encoder);
    }

    /// <summary>"ANALOG" etc. in the body's top-left corner.</summary>
    protected void DrawModelName(Framebuffer fb, string detail = "")
    {
        DotFont.Draw(fb, 4, BodyTop + 3, Osc.Model.Display.Unit, 12);
        if (detail.Length > 0) DotFont.Draw(fb, 4 + DotFont.Measure(Osc.Model.Display.Unit) + 10, BodyTop + 3, detail, 8);
    }
}

/// <summary>Analog (virtual-analog) model: WAVE and PW on the second bank. The body draws two cycles of the wave.</summary>
public sealed class AnalogPage(IEngineLink engine, OscControls osc)
    : OscModelPage(engine, osc, OscModel.Analog, null, osc.Wave, osc.PulseWidth)
{
    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DrawModelName(fb, $"{Osc.Wave.Display.Value}  PW {Osc.PulseWidth.Display.Value}%");
        int left = 10, width = fb.Width - 20, mid = BodyTop + BodyHeight / 2 + 6, amp = 56;
        var wave = (Waveform)(int)Osc.Wave.Value;
        float pw = Osc.PulseWidth.Value;
        for (int x = left; x < left + width; x += 4) fb.Plot(x, mid, 3);
        int prev = 0;
        for (int i = 0; i < width; i++)
        {
            float p = 2f * i / width % 1f;
            float v = wave switch
            {
                Waveform.Sine => MathF.Sin(2 * MathF.PI * p),
                Waveform.Triangle => 1 - 4 * MathF.Abs(p - 0.5f),
                Waveform.Saw => 2 * p - 1,
                _ => p < pw ? 1 : -1,
            };
            int y = mid - (int)(v * amp);
            if (i > 0) fb.Line(left + i - 1, prev, left + i, y, Framebuffer.Max);
            fb.Plot(left + i, y - 1, 6);
            fb.Plot(left + i, y + 1, 6);
            prev = y;
        }
    }
}
