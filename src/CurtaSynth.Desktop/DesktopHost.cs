using System.Diagnostics;
using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;
using SDL;
using static SDL.SDL3;

namespace CurtaSynth.Desktop;

/// <summary>
/// Desktop implementation of the HAL: an SDL window showing the virtual panel.
/// Mouse and keyboard are translated into hardware-style <see cref="ControlEvent"/>s.
/// </summary>
internal sealed unsafe class DesktopHost : IDisposable
{
    private const float DragPixelsPerStep = 6f;
    private const float ClickSlop = 4f; // canvas pixels a click may wander before it counts as a drag

    // Encoder bindings on the home row, one left/right pair per knob in panel order
    // (the piano lives on the two rows above): (increase, decrease). The first four pairs are
    // knobs 1–4; with Ctrl held they turn knobs 5–8 (the second screen's bank).
    private static readonly (SDL_Scancode Up, SDL_Scancode Down)[] EncoderKeys =
    [
        (SDL_Scancode.SDL_SCANCODE_S, SDL_Scancode.SDL_SCANCODE_A),
        (SDL_Scancode.SDL_SCANCODE_F, SDL_Scancode.SDL_SCANCODE_D),
        (SDL_Scancode.SDL_SCANCODE_H, SDL_Scancode.SDL_SCANCODE_G),
        (SDL_Scancode.SDL_SCANCODE_K, SDL_Scancode.SDL_SCANCODE_J),
        (SDL_Scancode.SDL_SCANCODE_SEMICOLON, SDL_Scancode.SDL_SCANCODE_L), // page knob
    ];

    // Encoder push keys: the bottom-row key under each knob's left key (A→Z, D→C, G→B, J→M, L→.).
    // Ctrl moves the first four to knobs 5–8, like the turn keys.
    private static readonly SDL_Scancode[] PushKeys =
    [
        SDL_Scancode.SDL_SCANCODE_Z,
        SDL_Scancode.SDL_SCANCODE_C,
        SDL_Scancode.SDL_SCANCODE_B,
        SDL_Scancode.SDL_SCANCODE_M,
        SDL_Scancode.SDL_SCANCODE_PERIOD,
    ];
    private readonly int[] _pushEncoder = [-1, -1, -1, -1, -1]; // per push key: the encoder it pressed, -1 = up

    private readonly SDL_Window* _window;
    private readonly SDL_Renderer* _renderer;
    private readonly SDL_Texture* _texture;

    private readonly Canvas _canvas = new(PanelRenderer.CanvasWidth, PanelRenderer.CanvasHeight);
    private readonly PanelRenderer _panelRenderer = new();
    private readonly Framebuffer _framebuffer = new();
    private readonly Framebuffer _sideFramebuffer = new();
    private readonly float[] _wheelAccum = new float[Panel.EncoderCount];

    private readonly bool[] _keyHeld = new bool[PianoLayout.Keys.Length];   // computer keyboard
    private readonly bool[] _keysDown = new bool[PianoLayout.Keys.Length];  // keyboard or mouse, for drawing
    private int _mouseKey = -1;

    // Trig pads, while the UI shows them instead of the piano: two rows of 8 keys.
    private static readonly SDL_Scancode[] PadKeys =
    [
        SDL_Scancode.SDL_SCANCODE_1, SDL_Scancode.SDL_SCANCODE_2, SDL_Scancode.SDL_SCANCODE_3, SDL_Scancode.SDL_SCANCODE_4,
        SDL_Scancode.SDL_SCANCODE_5, SDL_Scancode.SDL_SCANCODE_6, SDL_Scancode.SDL_SCANCODE_7, SDL_Scancode.SDL_SCANCODE_8,
        SDL_Scancode.SDL_SCANCODE_Q, SDL_Scancode.SDL_SCANCODE_W, SDL_Scancode.SDL_SCANCODE_E, SDL_Scancode.SDL_SCANCODE_R,
        SDL_Scancode.SDL_SCANCODE_T, SDL_Scancode.SDL_SCANCODE_Y, SDL_Scancode.SDL_SCANCODE_U, SDL_Scancode.SDL_SCANCODE_I,
    ];
    private readonly bool[] _padHeld = new bool[Panel.PadCount];
    private int _mousePad = -1;
    private DesktopPanel? _panel;
    private bool PadsActive => _panel?.PadsActive ?? false;

    private int _dragKnob = -1;
    private float _dragTravel;
    private bool _dragTurned;
    private float _dragAccum;
    private bool _textMode;      // current page takes typed text: keys type instead of playing
    private bool _shiftHeld;     // keyboard Shift
    private bool _shiftLatched;  // on-screen SHIFT button (toggle, for mouse/touch users)

    public DesktopHost()
    {
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
            throw new InvalidOperationException($"SDL_Init failed: {SDL_GetError()}");

        // Open as large as fits on the desktop (the two-screen panel is wide), at most 3/4 scale.
        float fit = 0.75f;
        SDL_Rect usable;
        if (SDL_GetDisplayUsableBounds(SDL_GetPrimaryDisplay(), &usable))
            fit = MathF.Min(fit, 0.95f * MathF.Min(usable.w / (float)PanelRenderer.CanvasWidth, usable.h / (float)PanelRenderer.CanvasHeight));
        _window = SDL_CreateWindow("CurtaSynth", (int)(PanelRenderer.CanvasWidth * fit), (int)(PanelRenderer.CanvasHeight * fit),
            SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY);
        if (_window == null) throw new InvalidOperationException($"SDL_CreateWindow failed: {SDL_GetError()}");
        SDL_SetWindowMinimumSize(_window, PanelRenderer.CanvasWidth / 3, PanelRenderer.CanvasHeight / 3);

        _renderer = SDL_CreateRenderer(_window, (byte*)null);
        if (_renderer == null) throw new InvalidOperationException($"SDL_CreateRenderer failed: {SDL_GetError()}");
        SDL_SetRenderVSync(_renderer, 1);

        _texture = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888,
            SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, PanelRenderer.CanvasWidth, PanelRenderer.CanvasHeight);
        SDL_SetTextureScaleMode(_texture, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
    }

    private ControlModifiers Modifiers => _shiftHeld || _shiftLatched ? ControlModifiers.Fine : ControlModifiers.None;

    /// <param name="midi">Optional: notes held on a MIDI keyboard light the on-screen piano too.</param>
    public void Run(UiRoot ui, DesktopPanel panel, IMidiStatus? midi = null)
    {
        _panel = panel;
        var clock = Stopwatch.StartNew();
        double last = 0;
        while (true)
        {
            if (ui.AcceptsText != _textMode)
            {
                _textMode = ui.AcceptsText;
                if (_textMode) ReleaseAllNotes(ui); // keys are about to stop being piano keys
            }

            SDL_Event e;
            while (SDL_PollEvent(&e))
                if (!HandleEvent(e, ui)) return;

            double now = clock.Elapsed.TotalSeconds;
            ui.Update(now - last);
            last = now;

            ui.Render(_framebuffer, _sideFramebuffer);
            for (int i = 0; i < _keysDown.Length; i++)
                _keysDown[i] = _keyHeld[i] || _mouseKey == i || (midi?.IsHeld(PianoLayout.BaseNote + i) ?? false);
            _panelRenderer.Draw(_canvas, _framebuffer, _sideFramebuffer, panel, _shiftHeld || _shiftLatched, _keysDown);
            Present();
        }
    }

    /// <returns>false when the app should quit.</returns>
    private bool HandleEvent(in SDL_Event e, UiRoot ui)
    {
        switch ((SDL_EventType)e.type)
        {
            case SDL_EventType.SDL_EVENT_QUIT:
                return false;

            case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                ReleaseAllNotes(ui); // key-up events won't arrive while unfocused
                break;

            case SDL_EventType.SDL_EVENT_KEY_DOWN:
            case SDL_EventType.SDL_EVENT_KEY_UP:
                return HandleKey(e.key, ui);

            case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
            {
                var (x, y) = ToCanvas(e.wheel.mouse_x, e.wheel.mouse_y);
                int knob = PanelRenderer.HitKnob(x, y);
                if (knob < 0) break;
                float dy = e.wheel.direction == SDL_MouseWheelDirection.SDL_MOUSEWHEEL_FLIPPED ? -e.wheel.y : e.wheel.y;
                _wheelAccum[knob] += dy;
                int steps = (int)_wheelAccum[knob];
                if (steps != 0)
                {
                    _wheelAccum[knob] -= steps;
                    ui.HandleEvent(ControlEvent.Turn(knob, steps, Modifiers));
                }
                break;
            }

            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
            {
                var (x, y) = ToCanvas(e.button.x, e.button.y);
                if (PanelRenderer.HitButton(x, y) is { } button)
                {
                    if (button == PanelButton.Shift) _shiftLatched = !_shiftLatched;
                    ui.HandleEvent(ControlEvent.ButtonEvent(button, true, Modifiers));
                    break;
                }
                if (PadsActive)
                {
                    int pad = PanelRenderer.HitPad(x, y);
                    if (pad >= 0)
                    {
                        _mousePad = pad;
                        ui.HandleEvent(ControlEvent.PadEvent(pad, true, Modifiers));
                        break;
                    }
                }
                int pianoKey = PadsActive ? -1 : PanelRenderer.HitPianoKey(x, y);
                if (pianoKey >= 0)
                {
                    _mouseKey = pianoKey;
                    ui.HandleEvent(ControlEvent.NoteEvent(PianoLayout.BaseNote + pianoKey, true));
                    break;
                }
                // A knob press is a drag (turn) or, if released without moving, a click (push).
                _dragKnob = PanelRenderer.HitKnob(x, y);
                _dragAccum = 0;
                _dragTravel = 0;
                _dragTurned = false;
                break;
            }

            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                if (_mouseKey >= 0)
                {
                    ui.HandleEvent(ControlEvent.NoteEvent(PianoLayout.BaseNote + _mouseKey, false));
                    _mouseKey = -1;
                }
                if (_mousePad >= 0)
                {
                    ui.HandleEvent(ControlEvent.PadEvent(_mousePad, false));
                    _mousePad = -1;
                }
                if (_dragKnob >= 0 && !_dragTurned && _dragTravel < ClickSlop)
                {
                    ui.HandleEvent(ControlEvent.Push(_dragKnob, true));
                    ui.HandleEvent(ControlEvent.Push(_dragKnob, false));
                }
                _dragKnob = -1;
                break;

            case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
            {
                if (_dragKnob < 0) break;
                // Drag up = clockwise. Convert window delta to canvas units so feel is resolution-independent.
                var (_, scale) = Fit();
                _dragTravel += (MathF.Abs(e.motion.xrel) + MathF.Abs(e.motion.yrel)) / scale;
                _dragAccum += -e.motion.yrel / scale / DragPixelsPerStep;
                int steps = (int)_dragAccum;
                if (steps != 0)
                {
                    _dragAccum -= steps;
                    _dragTurned = true;
                    ui.HandleEvent(ControlEvent.Turn(_dragKnob, steps, Modifiers));
                }
                break;
            }
        }
        return true;
    }

    private bool HandleKey(in SDL_KeyboardEvent key, UiRoot ui)
    {
        bool down = key.down;
        SDL_Scancode sc = key.scancode;

        if (sc is SDL_Scancode.SDL_SCANCODE_LSHIFT or SDL_Scancode.SDL_SCANCODE_RSHIFT)
        {
            _shiftHeld = down;
            return true;
        }
        if (_textMode)
        {
            if (down && TypedChar(key) is char c) ui.HandleEvent(ControlEvent.TextChar(c));
            return true; // in text mode every key types (Esc cancels instead of quitting)
        }

        int pad = Array.IndexOf(PadKeys, sc);
        if (pad >= 0 && (_padHeld[pad] || (PadsActive && down && !key.repeat)))
        {
            // As for the piano: no auto-repeat, and a pad that went down comes up even if the piano is back.
            if (_padHeld[pad] != down)
            {
                _padHeld[pad] = down;
                ui.HandleEvent(ControlEvent.PadEvent(pad, down, Modifiers));
            }
            return true;
        }
        int pianoKey = PianoLayout.IndexOf(sc);
        if (pianoKey >= 0 && PadsActive && !_keyHeld[pianoKey]) return true;
        if (pianoKey >= 0)
        {
            // Ignore auto-repeat: a held key is one sustained note.
            if (_keyHeld[pianoKey] != down)
            {
                _keyHeld[pianoKey] = down;
                ui.HandleEvent(ControlEvent.NoteEvent(PianoLayout.BaseNote + pianoKey, down));
            }
            return true;
        }

        bool ctrl = (key.mod & SDL_Keymod.SDL_KMOD_CTRL) != 0;
        int push = Array.IndexOf(PushKeys, sc);
        if (push >= 0)
        {
            // Press and release map straight through: hold the key and turn for fine steps.
            // The release goes to the encoder the press went to, even if Ctrl changed in between.
            if (down && _pushEncoder[push] < 0)
            {
                _pushEncoder[push] = SecondBank(push, ctrl);
                ui.HandleEvent(ControlEvent.Push(_pushEncoder[push], true));
            }
            else if (!down && _pushEncoder[push] >= 0)
            {
                ui.HandleEvent(ControlEvent.Push(_pushEncoder[push], false));
                _pushEncoder[push] = -1;
            }
            return true;
        }

        if (!down) return true;
        if (sc == SDL_Scancode.SDL_SCANCODE_ESCAPE) return false;

        for (int i = 0; i < EncoderKeys.Length; i++)
        {
            if (sc == EncoderKeys[i].Up) ui.HandleEvent(ControlEvent.Turn(SecondBank(i, ctrl), +1, Modifiers));
            else if (sc == EncoderKeys[i].Down) ui.HandleEvent(ControlEvent.Turn(SecondBank(i, ctrl), -1, Modifiers));
        }

        if (key.repeat) return true;
        if (sc == SDL_Scancode.SDL_SCANCODE_TAB) ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Menu, true));
        if (sc == SDL_Scancode.SDL_SCANCODE_DOWN) ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.OctaveDown, true));
        if (sc == SDL_Scancode.SDL_SCANCODE_UP) ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.OctaveUp, true));
        // Groovebox buttons (the UI ignores them elsewhere)
        if (sc == SDL_Scancode.SDL_SCANCODE_RETURN) ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Record, true, Modifiers));
        if (sc == SDL_Scancode.SDL_SCANCODE_X) ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Track, true));
        if (sc == SDL_Scancode.SDL_SCANCODE_V) ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Pattern, true));
        if (sc == SDL_Scancode.SDL_SCANCODE_N) ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Keys, true));
        if (sc == SDL_Scancode.SDL_SCANCODE_SPACE) ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Play, true));
        return true;
    }

    /// <summary>Key slot <paramref name="i"/> (0–3 = knobs 1–4, 4 = page) is knob 5–8 with Ctrl held.</summary>
    private static int SecondBank(int i, bool ctrl) =>
        i == Panel.EncodersPerScreen ? Panel.PageEncoder : ctrl ? i + Panel.EncodersPerScreen : i;

    /// <summary>
    /// The character (or editing key) a key press means on a text page. Letters come from
    /// the keycode, so they follow the user's keyboard layout.
    /// </summary>
    private static char? TypedChar(in SDL_KeyboardEvent key)
    {
        switch (key.scancode)
        {
            case SDL_Scancode.SDL_SCANCODE_ESCAPE: return TextKeys.Cancel;
            case SDL_Scancode.SDL_SCANCODE_RETURN or SDL_Scancode.SDL_SCANCODE_KP_ENTER: return TextKeys.Enter;
            case SDL_Scancode.SDL_SCANCODE_BACKSPACE: return TextKeys.Backspace;
            case SDL_Scancode.SDL_SCANCODE_DELETE: return TextKeys.Delete;
            case SDL_Scancode.SDL_SCANCODE_LEFT: return TextKeys.Left;
            case SDL_Scancode.SDL_SCANCODE_RIGHT: return TextKeys.Right;
        }

        uint k = (uint)key.key;
        bool shift = (key.mod & SDL_Keymod.SDL_KMOD_SHIFT) != 0;
        return k switch
        {
            >= 'a' and <= 'z' => (char)k,
            '3' when shift => '#',
            >= '0' and <= '9' => (char)k,
            ' ' or '-' or '.' => (char)k,
            _ => null,
        };
    }

    private void ReleaseAllNotes(UiRoot ui)
    {
        for (int i = 0; i < _keyHeld.Length; i++)
        {
            if (!_keyHeld[i]) continue;
            _keyHeld[i] = false;
            ui.HandleEvent(ControlEvent.NoteEvent(PianoLayout.BaseNote + i, false));
        }
        if (_mouseKey >= 0) ui.HandleEvent(ControlEvent.NoteEvent(PianoLayout.BaseNote + _mouseKey, false));
        for (int i = 0; i < _padHeld.Length; i++)
        {
            if (_padHeld[i] || _mousePad == i) ui.HandleEvent(ControlEvent.PadEvent(i, false));
            _padHeld[i] = false;
        }
        _mousePad = -1;
        for (int i = 0; i < _pushEncoder.Length; i++)
        {
            if (_pushEncoder[i] < 0) continue;
            ui.HandleEvent(ControlEvent.Push(_pushEncoder[i], false));
            _pushEncoder[i] = -1;
        }
        _mouseKey = -1;
        _shiftHeld = false;
    }

    /// <summary>Where the canvas sits in the window (window coordinates) and its scale.</summary>
    private (SDL_FRect Rect, float Scale) Fit()
    {
        int w, h;
        SDL_GetWindowSize(_window, &w, &h);
        float scale = MathF.Min(w / (float)PanelRenderer.CanvasWidth, h / (float)PanelRenderer.CanvasHeight);
        float cw = PanelRenderer.CanvasWidth * scale, ch = PanelRenderer.CanvasHeight * scale;
        return (new SDL_FRect { x = (w - cw) / 2, y = (h - ch) / 2, w = cw, h = ch }, scale);
    }

    private (float X, float Y) ToCanvas(float wx, float wy)
    {
        var (r, scale) = Fit();
        return ((wx - r.x) / scale, (wy - r.y) / scale);
    }

    private void Present()
    {
        fixed (uint* p = _canvas.Pixels)
            SDL_UpdateTexture(_texture, null, (IntPtr)p, _canvas.Width * sizeof(uint));

        // Map the window-coordinate fit rect into renderer output pixels (differs on HiDPI).
        int ww, wh, ow, oh;
        SDL_GetWindowSize(_window, &ww, &wh);
        SDL_GetRenderOutputSize(_renderer, &ow, &oh);
        var (r, _) = Fit();
        float sx = ow / (float)Math.Max(1, ww), sy = oh / (float)Math.Max(1, wh);
        var dest = new SDL_FRect { x = r.x * sx, y = r.y * sy, w = r.w * sx, h = r.h * sy };

        SDL_SetRenderDrawColor(_renderer, 12, 12, 14, 255);
        SDL_RenderClear(_renderer);
        SDL_RenderTexture(_renderer, _texture, null, &dest);
        SDL_RenderPresent(_renderer);
    }

    public void Dispose()
    {
        SDL_DestroyTexture(_texture);
        SDL_DestroyRenderer(_renderer);
        SDL_DestroyWindow(_window);
        SDL_Quit();
    }
}
