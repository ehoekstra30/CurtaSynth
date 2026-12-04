using CurtaSynth.Content;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// The granular model's OSC 1 page: SOURCE on knob 4 (browses folders), POSITION, SIZE, DENSITY
/// and SPRAY on the second bank. Clicking one of those opens GRAIN MOTION (scan, pitch
/// randomness, grain shape). Both draw <see cref="GrainView"/>.
/// </summary>
public sealed class GrainPage : OscModelPage
{
    private const int SourceKnob = 3;
    private readonly OscControls _osc;
    private readonly GrainView _view;
    private readonly BankSourceKnob _source; // sets osc.GrSource

    private GrainPage(IEngineLink engine, OscControls osc, BankSourceKnob source, GrainView view)
        : base(engine, osc, OscModel.Granular, source.Knob, osc.GrPosition, osc.GrSize, osc.GrDensity, osc.GrSpray)
    {
        _osc = osc;
        _source = source;
        _view = view;
    }

    public static IEnumerable<ParamPage> All(IEngineLink engine, OscControls osc)
    {
        var view = new GrainView(engine, osc);
        yield return new GrainPage(engine, osc, new BankSourceKnob(osc.Content, osc.GrSource), view);
        yield return new GrainMotionPage(engine, osc, view);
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

    public override void Enter(IPanelFeedback panel)
    {
        _source.Open();
        base.Enter(panel);
        _osc.Content.Samples.Request((int)_osc.GrSource.Value);
    }

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _source.Knob && _source.Turned() is int index && index != (int)_osc.GrSource.Value)
        {
            if (Session?.BeforeChange(_osc.GrSource) == false) return; // undoable, like any patch edit
            _osc.GrSource.SetIndex(index);
            Apply(-1, _osc.GrSource);
        }
        if (control == _osc.GrSource) _osc.Content.Samples.Request((int)control.Value);
    }

    public override void Update(double dt) => _view.Update(dt);

    protected override void RenderBody(Framebuffer fb) => _view.Render(fb, _source);
}

/// <summary>GRAIN MOTION (under OSC 1): SCAN, PITCH RND, SHAPE.</summary>
public sealed class GrainMotionPage(IEngineLink engine, OscControls osc, GrainView view)
    : ParamPage(engine, osc.GrScan, osc.GrPitchRandom, osc.GrShape, null)
{
    public override string Title => PageKeys.GrainMotion;
    public override string? Parent => PageKeys.Osc;
    public override bool IsVisible => osc.CurrentModel == OscModel.Granular;

    public override void Update(double dt) => view.Update(dt);

    protected override void RenderBody(Framebuffer fb) => view.Render(fb, null);
}

/// <summary>
/// The granular body: the source's waveform, the play window, and every live grain as a bright
/// line whose height follows its envelope (with phosphor trails).
/// </summary>
public sealed class GrainView(IEngineLink engine, OscControls osc)
{
    private const double FadeLevelsPerSecond = 60;
    private const int BodyTop = ParamPage.BodyTop, BodyHeight = ParamPage.BodyHeight;
    private readonly IEngineLink _engine = engine;
    private readonly OscControls _osc = osc;
    private readonly float[] _positions = new float[GrainMonitor.MaxGrains];
    private readonly float[] _amplitudes = new float[GrainMonitor.MaxGrains];
    private double _fadeDebt;

    public void Update(double dt) => _fadeDebt += dt * FadeLevelsPerSecond;

    /// <param name="knob">The SOURCE knob while it may be browsing (its folder list replaces the picture), else null.</param>
    public void Render(Framebuffer fb, BankSourceKnob? knob)
    {
        int fade = (int)_fadeDebt;
        _fadeDebt -= fade;
        if (knob is { Browsing: true })
        {
            fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
            knob.Draw(fb, BodyTop + 3, BodyHeight - 4);
            return;
        }
        fb.Fade(0, BodyTop, fb.Width, BodyHeight, fade);

        int index = (int)_osc.GrSource.Value;
        SampleBank bank = _osc.Content.Samples;
        SampleSource? source = bank.Get(index);
        int left = 8, width = fb.Width - 16;
        int mid = BodyTop + BodyHeight / 2 + 6, half = 58;

        fb.FillRect(0, BodyTop, fb.Width, 12, 0);
        DotFont.Draw(fb, 4, BodyTop + 3, "GRANULAR", 12);
        DotFont.Draw(fb, 66, BodyTop + 3, bank.Name(index), 8);
        if (source is null)
        {
            fb.FillRect(0, BodyTop + 12, fb.Width, BodyHeight - 12, 0);
            DotFont.DrawCentered(fb, fb.Width / 2, mid - 3, bank.Error(index) is { } err ? $"ERROR: {err}" : "LOADING...", 8);
            return;
        }
        DotFont.DrawRight(fb, fb.Width - 4, BodyTop + 3, $"{source.Seconds:0.0} S", 7);

        // Play window: position .. position + grain size.
        float pos = _osc.GrPosition.Value;
        float span = (float)Math.Min(1.0, _osc.GrSize.Value / Math.Max(0.001, source.Seconds));
        int wx = left + (int)(pos * width), ww = Math.Max(1, (int)(span * width));

        // Waveform: mirrored peaks, brighter inside the play window.
        float[] overview = source.Overview;
        for (int x = 0; x < width; x++)
        {
            float peak = overview[x * overview.Length / width];
            int h = Math.Max(1, (int)(peak * half));
            bool inside = (x + left >= wx && x + left < wx + ww) || (wx + ww > left + width && x + left < wx + ww - width);
            byte level = (byte)(inside ? 6 : 3);
            for (int y = mid - h; y <= mid + h; y += 2) fb.Plot(left + x, y, level);
        }
        for (int y = mid - half - 4; y <= mid + half + 4; y += 3) fb.Plot(wx, y, 10);

        // Live grains.
        int n = _engine.Grains.Read(_positions, _amplitudes);
        for (int g = 0; g < n; g++)
        {
            int x = left + (int)(_positions[g] * width);
            int h = (int)(_amplitudes[g] * half);
            fb.VLine(x, mid - h, 2 * h + 1, Framebuffer.Max);
            fb.Plot(x - 1, mid, 9);
            fb.Plot(x + 1, mid, 9);
        }
    }
}
