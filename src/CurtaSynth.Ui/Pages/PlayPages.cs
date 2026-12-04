using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui.Params;

namespace CurtaSynth.Ui.Pages;

/// <summary>
/// How notes are played (the VOICE page's second bank): GLIDE time, LEGATO (with POLY 1:
/// overlapping notes don't retrigger, and only they glide), VELO sensitivity and pitch-BEND
/// range. Each is drawn as a small picture above its knob.
/// </summary>
internal static class PlayViews
{
    public static void Draw(Framebuffer fb, VoiceControls voice, int areaTop, int areaHeight)
    {
        fb.FillRect(0, areaTop, fb.Width, areaHeight, 0);
        const int cellW = 80;
        int top = areaTop + 16, bottom = areaTop + areaHeight - 16;
        for (int c = 1; c < 4; c++)
            for (int y = top; y < bottom; y += 3) fb.Plot(c * cellW, y, 3);

        // GLIDE: pitch over time from one note to the next.
        float glide = voice.Glide.Value;
        DrawCurve(fb, 0, top, bottom, t =>
        {
            float x = t * 2f;                    // the next note arrives at x = 0.5 (of 2 s shown)
            if (x < 0.5f) return 0.2f;
            if (glide <= 0) return 0.8f;
            return 0.2f + 0.6f * (1 - MathF.Exp(-3f * (x - 0.5f) / glide));
        });
        DotFont.DrawCentered(fb, cellW / 2, areaTop + 6, "PITCH", 6);

        // LEGATO: two overlapping notes, and whether the envelope restarts.
        bool legato = voice.Legato.Value > 0.5f;
        DrawCurve(fb, 1, top, bottom, t =>
        {
            float env(float x) => x < 0.05f ? 0.7f * x / 0.05f : 0.7f;
            return t < 0.5f || legato ? env(t) : env(t - 0.5f);
        });
        DotFont.DrawCentered(fb, cellW + cellW / 2, areaTop + 6, legato ? "NO RESTART" : "RESTART", 6);

        // VELO: output level against played velocity.
        float sens = voice.VelocitySens.Value;
        DrawCurve(fb, 2, top, bottom, v => 1f - sens * (1f - v));
        DotFont.DrawCentered(fb, 2 * cellW + cellW / 2, areaTop + 6, "LEVEL/VEL", 6);

        // BEND: the range around the played note.
        int bend = (int)voice.BendRange.Value;
        int cx = 3 * cellW + cellW / 2, mid = (top + bottom) / 2, h = (int)((bottom - top) / 2f * Math.Min(1f, bend / 12f));
        fb.VLine(cx, mid - h, 2 * h + 1, Framebuffer.Max);
        fb.HLine(cx - 6, mid - h, 13, Framebuffer.Max);
        fb.HLine(cx - 6, mid + h, 13, Framebuffer.Max);
        fb.HLine(cx - 10, mid, 21, 8);
        DotFont.DrawCentered(fb, cx, areaTop + 6, $"+/-{bend} ST", 6);

        DotFont.DrawCentered(fb, fb.Width / 2, areaTop + areaHeight - 9,
            legato ? "LEGATO NEEDS POLY 1 - GLIDES ONLY WHEN NOTES OVERLAP" : "PLAY: GLIDE, LEGATO, VELOCITY, BEND", 5);
    }

    private static void DrawCurve(Framebuffer fb, int cell, int top, int bottom, Func<float, float> f)
    {
        int left = cell * 80 + 8, width = 64, prev = 0;
        for (int i = 0; i <= width; i++)
        {
            float v = Math.Clamp(f(i / (float)width), 0f, 1f);
            int y = bottom - (int)(v * (bottom - top));
            if (i > 0) fb.Line(left + i - 1, prev, left + i, y, 12);
            prev = y;
        }
        fb.HLine(left, bottom + 1, width, 4);
    }
}

/// <summary>
/// The instrument itself, not the patch: MIDI channel (saved in settings.json), connected MIDI
/// devices with an activity light, and the live wheel / bend / sustain state. Knobs 2–4 switch
/// the panel's effects: VHS (screen noise), WIPE (between pages) and CLICKS (knob and button
/// sounds); turn or click to toggle. The second bank holds the tuning: the A4 reference pitch.
/// All of these are machine settings, saved in settings.json.
/// </summary>
public sealed class SystemPage : ParamPage
{
    private readonly IMidiStatus? _midi;
    private readonly SystemSettings _settings;
    private readonly string? _root;
    private readonly ParamControl _channel, _a4, _noise, _wipe, _clicks, _colour;
    private long _seenActivity;
    private double _blink;

    private readonly string _build;
    private readonly string? _audioProblem;

    private SystemPage(IEngineLink engine, IMidiStatus? midi, SystemSettings settings, string? root, ParamControl channel, ParamControl a4,
        ParamControl noise, ParamControl wipe, ParamControl clicks, ParamControl colour, string? build, string? audioProblem)
        : base(engine, channel, noise, wipe, clicks, a4, colour, null, null)
    {
        _colour = colour;
        _noise = noise;
        _wipe = wipe;
        _clicks = clicks;
        _a4 = a4;
        _audioProblem = audioProblem;
        _build = build is { Length: > 32 } ? build[..32] : build ?? "DEV";
        _midi = midi;
        _settings = settings;
        _root = root;
        _channel = channel;
    }

    public static SystemPage Create(IEngineLink engine, IMidiStatus? midi, SystemSettings settings, string? root, string? build = null,
        string? audioProblem = null)
    {
        var channel = ParamControl.Choice("MIDI CH", null, 17, Math.Clamp(settings.MidiChannel, 0, 16),
            i => i == 0 ? ("OMNI", "ALL CHANNELS") : ($"{i}", "CHANNEL"));
        if (midi is not null) midi.Channel = (int)channel.Value;
        // UI-only: it isn't part of patches; it sets the shared reference directly.
        var a4 = ParamControl.Linear("A4", null, 430, 450, 200, 10, settings.A4Reference, v => ($"{v:0.0}", "HZ"));
        Tuning.A4Hz = a4.Value;
        return new SystemPage(engine, midi, settings, root, channel, a4,
            Switch("VHS", "SCREEN", settings.ScreenNoise), Switch("WIPE", "PAGES", settings.ScreenWipe), Switch("CLICKS", "KNOBS", settings.PanelClicks),
            ParamControl.Choice("COLOUR", null, ScreenThemes.All.Count, ScreenThemes.IndexOf(ScreenThemes.Find(settings.ScreenTheme)),
                i => (ScreenThemes.All[i].Name, ScreenThemes.All[i].Note)),
            build, audioProblem);
    }

    private static ParamControl Switch(string label, string unit, bool on) =>
        ParamControl.Choice(label, null, 2, on ? 1 : 0, i => (i == 1 ? "ON" : "OFF", unit));

    private bool IsSwitch(int encoder) => ControlAt(encoder) is { } c && (c == _noise || c == _wipe || c == _clicks || c == _colour);

    protected override bool HasClickAction(int encoder) => IsSwitch(encoder) || base.HasClickAction(encoder);

    /// <summary>Clicking a switch flips it, and clicking COLOUR steps to the next scheme (turning works too).</summary>
    protected override void OnEncoderClick(int encoder)
    {
        if (!IsSwitch(encoder))
        {
            base.OnEncoderClick(encoder);
            return;
        }
        ParamControl c = ControlAt(encoder)!;
        c.SetIndex(c == _colour ? (c.Index + 1) % ScreenThemes.All.Count : c.Index == 0 ? 1 : 0);
        Apply(encoder, c);
    }

    public override string Title => PageKeys.System;

    protected override void OnParamChanged(ParamControl control)
    {
        if (control == _channel)
        {
            if (_midi is not null) _midi.Channel = (int)_channel.Value;
            _settings.MidiChannel = (int)_channel.Value;
        }
        else if (control == _a4)
        {
            Tuning.A4Hz = _a4.Value;
            _settings.A4Reference = _a4.Value;
        }
        else if (control == _noise) _settings.ScreenNoise = _noise.Index == 1;
        else if (control == _wipe) _settings.ScreenWipe = _wipe.Index == 1;
        else if (control == _clicks) _settings.PanelClicks = _clicks.Index == 1;
        else if (control == _colour) _settings.ScreenTheme = ScreenThemes.All[_colour.Index].Name;
        else return;
        _settings.Save(_root);
    }

    /// <summary>Tuning: the reference and a few notes' frequencies.</summary>
    protected override void RenderSideBody(Framebuffer fb)
    {
        int top = SideBodyTop;
        fb.FillRect(0, top, fb.Width, SideBodyHeight, 0);
        DotFont.Draw(fb, 4, top + 3, "TUNING", 9);
        DotFont.DrawCentered(fb, fb.Width / 2, top + 14, $"A4 = {_a4.Value:0.0} HZ", Framebuffer.Max, 2);
        DotFont.DrawCentered(fb, fb.Width / 2, top + 34, _a4.Value == 440f ? "CONCERT PITCH" : "HOLD + TURN FOR 0.1 HZ", 7);
        int y = top + 50;
        foreach (int note in new[] { 48, 60, 69, 72 })
        {
            int x = (note == 48 || note == 69) ? 16 : fb.Width / 2 + 8;
            DotFont.Draw(fb, x, y, Tuning.NoteName(note), 9);
            DotFont.DrawRight(fb, x + fb.Width / 2 - 32, y, $"{Tuning.NoteToHz(note):0.00} HZ", 9);
            if (note == 60) y += 14;
        }
    }

    public override void Update(double dt)
    {
        long activity = _midi?.Activity ?? 0;
        if (activity != _seenActivity)
        {
            _seenActivity = activity;
            _blink = 0.12;
        }
        _blink = Math.Max(0, _blink - dt);
    }

    protected override void RenderBody(Framebuffer fb)
    {
        fb.FillRect(0, BodyTop, fb.Width, BodyHeight, 0);
        DotFont.DrawRight(fb, fb.Width - 6, BodyTop + BodyHeight - 10, $"BUILD {_build.ToUpperInvariant()}", 5);
        if (_audioProblem is not null) DotFont.Draw(fb, 6, BodyTop + BodyHeight - 10, _audioProblem, Framebuffer.Max);
        DotFont.Draw(fb, 6, BodyTop + 6, "MIDI IN", Framebuffer.Max, 2);
        if (_midi is null)
        {
            DotFont.Draw(fb, 6, BodyTop + 34, "NOT AVAILABLE ON THIS PLATFORM YET", 8);
            return;
        }

        // Activity light.
        fb.FillRect(fb.Width - 20, BodyTop + 8, 10, 10, (byte)(_blink > 0 ? Framebuffer.Max : 3));
        fb.Rect(fb.Width - 22, BodyTop + 6, 14, 14, 6);

        IReadOnlyList<string> devices = _midi.Devices;
        int y = BodyTop + 30;
        if (devices.Count == 0) DotFont.Draw(fb, 6, y, "NO DEVICES - PLUG ONE IN", 7);
        for (int i = 0; i < Math.Min(devices.Count, 4); i++, y += 11)
            DotFont.Draw(fb, 6, y, $"> {devices[i].ToUpperInvariant()}", 10);

        int barY = BodyTop + 92;
        Bar(fb, 6, barY, "WHEEL", _midi.ModWheel, bipolar: false);
        Bar(fb, 6, barY + 16, "BEND", _midi.PitchBend, bipolar: true);
        DotFont.Draw(fb, 6, barY + 32, "SUSTAIN", 8);
        fb.FillRect(70, barY + 32, 8, 8, (byte)(_midi.Sustain ? Framebuffer.Max : 3));
        if (_midi.LastNote is int note) DotFont.DrawRight(fb, fb.Width - 8, barY + 32, $"LAST NOTE {Tuning.NoteName(note)}", 9);
    }

    private static void Bar(Framebuffer fb, int x, int y, string label, float value, bool bipolar)
    {
        DotFont.Draw(fb, x, y, label, 8);
        int left = 70, width = fb.Width - left - 12;
        fb.Rect(left, y - 1, width, 9, 5);
        if (bipolar)
        {
            int mid = left + width / 2, w = (int)(value * (width / 2 - 2));
            fb.FillRect(w >= 0 ? mid : mid + w, y + 1, Math.Abs(w), 5, 12);
            fb.VLine(mid, y - 2, 11, 9);
        }
        else
        {
            fb.FillRect(left + 2, y + 1, (int)(value * (width - 4)), 5, 12);
        }
    }
}
