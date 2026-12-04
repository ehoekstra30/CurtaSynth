using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Create;

/// <summary>
/// Base for CREATE pages. Knobs are UI-only controls bound to the project (getter/setter);
/// turning one writes the project and republishes it. Knobs re-read the project whenever the
/// selected layer or the whole project changes.
/// </summary>
public abstract class ProjectPage : ParamPage
{
    private readonly List<(ParamControl Control, Func<float> Get, Action<float> Set)> _bindings = [];
    private int _version = -1;

    protected ProjectPage(IEngineLink engine, ProjectSession project, params ParamControl?[] controls) : base(engine, controls)
    {
        Project = project;
    }

    protected ProjectSession Project { get; }
    protected LayerFile Layer => Project.Layer;

    protected void Bind(ParamControl control, Func<float> get, Action<float> set) => _bindings.Add((control, get, set));

    public override void Enter(IPanelFeedback panel)
    {
        Sync();
        base.Enter(panel);
    }

    /// <summary>Re-reads every knob from the project (and lets pages resize their choice lists first).</summary>
    protected void Sync()
    {
        _version = Project.Version;
        BeforeSync();
        foreach (var (control, get, _) in _bindings) control.SetValue(get());
        for (int i = 0; i < Panel.ParamEncoderCount; i++) RefreshEncoder(i);
    }

    protected virtual void BeforeSync() { }

    public override void Update(double dt)
    {
        if (_version != Project.Version) Sync();
    }

    protected override void OnParamChanged(ParamControl control)
    {
        foreach (var (c, _, set) in _bindings)
        {
            if (c != control) continue;
            set(c.Value);
            Project.Changed();
        }
        AfterChange(control);
        Sync(); // one knob may change what others show (TYPE → SOURCE list)
    }

    protected virtual void AfterChange(ParamControl control) { }

    /// <summary>Three-letter code for a synth layer's mode (TRACK lanes).</summary>
    protected static string ModeCode(SynthMode mode) => mode switch
    {
        SynthMode.Drone => "DRN",
        SynthMode.Wander => "WND",
        SynthMode.Live => "LIV",
        _ => "SEQ",
    };

    protected static string Trim(string s, int n = 12) => s.Length > n ? s[..n] : s;

    /// <summary>"L3 SYNTH  PAD" line at the top of layer pages.</summary>
    protected void DrawLayerLine(Framebuffer fb, int y)
    {
        DotFont.Draw(fb, 6, y, $"L{Project.Selected + 1}", Framebuffer.Max, 2);
        string type = Layer.Type switch { LayerType.Sample => Layer.SampleMode == SampleMode.Bed ? "BED" : "SCATTER", LayerType.Synth => Layer.SynthMode switch { SynthMode.Drone => "DRONE", SynthMode.Wander => "WANDER", SynthMode.Live => "LIVE", _ => "SEQ" }, _ => "OFF" };
        DotFont.Draw(fb, 34, y, type, 7);
        DotFont.Draw(fb, 34, y + 8, Layer.Title, 11);
        if (Project.Notice is { } n) DotFont.DrawRight(fb, fb.Width - 4, y, n, Framebuffer.Max);
        else if (Project.IsLoading(Layer)) DotFont.DrawRight(fb, fb.Width - 4, y, "LOADING...", 9);
    }

    /// <summary>A layer's picture: its sample's shape with the playhead (beds), or its recent output.</summary>
    protected void DrawLayerWave(Framebuffer fb, int layer, int x, int y, int w, int h, bool bright)
    {
        LayerFile l = Project.Project.Layers[layer];
        int mid = y + h / 2, half = h / 2;
        byte level = (byte)(bright ? 11 : 6);
        if (l.Type == LayerType.Off)
        {
            for (int i = 0; i < w; i += 4) fb.Set(x + i, mid, 2);
            return;
        }
        LayerMonitor? monitor = Project.Monitor;
        if (l.Type == LayerType.Sample && l.SampleMode == SampleMode.Bed && Project.SampleOf(l) is { } sample)
        {
            float[] o = sample.Overview;
            float scale = 1f / MathF.Max(0.05f, o.Max());
            for (int i = 0; i < w; i++)
            {
                int hh = Math.Max(1, (int)(o[i * o.Length / w] * scale * half));
                fb.VLine(x + i, mid - hh, hh * 2, level);
            }
            if (Project.IsPlaying && monitor is not null)
                fb.VLine(x + (int)(Math.Clamp(monitor.Position(layer), 0f, 1f) * (w - 1)), y, h, Framebuffer.Max);
            return;
        }
        // Rolling history of the layer's output (newest at the right).
        Span<float> history = stackalloc float[LayerMonitor.History];
        if (monitor is not null) monitor.ReadHistory(layer, history);
        float peak = 0.05f;
        foreach (float v in history) peak = MathF.Max(peak, v);
        for (int i = 0; i < w; i++)
        {
            float v = history[i * LayerMonitor.History / w] / peak;
            int hh = Math.Max(0, (int)(v * half));
            if (hh == 0) fb.Set(x + i, mid, 3);
            else fb.VLine(x + i, mid - hh, hh * 2, level);
        }
    }
}
