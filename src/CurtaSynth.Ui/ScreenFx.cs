using CurtaSynth.Hal;

namespace CurtaSynth.Ui;

/// <summary>
/// The look between the drawn pages and the glass: a VHS fast-forward burst on page changes and
/// a VHS noise filter. Pages draw into <see cref="UiRoot"/>'s own buffers (they keep phosphor
/// trails from frame to frame, so they must stay clean); this copies them to the hosts'
/// framebuffers and dirties the copies.
///
/// - **Fast forward** (page changes): thick bars of static scroll fast through both screens, the
///   lines under them tear sideways and the whole picture wavers. The old page shows through
///   for the first moments, then the new one, and the distortion settles. A new page change
///   cuts a running one short and starts again from the clean picture of the page being left,
///   so quick page turns never pile noise on noise.
/// - **VHS** (always): a gentle grain of short horizontal streaks over the whole screen, a faint
///   ghost and the odd line jittering by a dot. No bands: those belong to page changes only.
///
/// Random but deterministic (its own xorshift), so headless renders repeat exactly.
/// </summary>
public sealed class ScreenFx
{
    /// <summary>How long a page change fast-forwards.</summary>
    public const double WipeSeconds = 0.4;
    private const double CutAt = 0.3;          // of the way through: the old picture gives way to the new
    private const int BarCount = 3;

    private Framebuffer? _fromMain, _fromSide;
    private double _wipe = 1; // progress 0..1; 1 = no fast forward running
    private double _time;
    private uint _rng = 0x2545F491u;
    private readonly (int Center, int Half)[] _bars = new (int, int)[BarCount];

    /// <summary>VHS noise filter on or off (SETTINGS).</summary>
    public bool Noise { get; set; }

    /// <summary>Fast-forward between pages on or off (SETTINGS WIPE).</summary>
    public bool Wipe { get; set; }

    public bool IsWiping => _wipe < 1;

    /// <summary>
    /// The page changed: fast-forward from the page being left to the new one. Call it with the
    /// drawings still holding the old page (before they're cleared). Restarts a running one.
    /// </summary>
    public void StartWipe(Framebuffer main, Framebuffer? side)
    {
        if (!Wipe) return;
        Capture(main, ref _fromMain);
        if (side is not null) Capture(side, ref _fromSide);
        _wipe = 0;
    }

    public void Update(double dt)
    {
        _time += dt;
        if (!Wipe) _wipe = 1;
        else _wipe = Math.Min(1, _wipe + dt / WipeSeconds);
    }

    /// <summary>Copies the drawn screens to the hosts' framebuffers, through the fast forward and the noise.</summary>
    /// <param name="side">The second screen's drawing, or null when the host has one screen.</param>
    public void Present(Framebuffer main, Framebuffer mainOut, Framebuffer? side, Framebuffer? sideOut)
    {
        bool ff = _wipe < 1;
        bool showOld = ff && _wipe < CutAt;
        Copy(showOld && _fromMain is not null ? _fromMain : main, mainOut);
        if (side is not null && sideOut is not null) Copy(showOld && _fromSide is not null ? _fromSide : side, sideOut);

        if (ff)
        {
            // Strongest at the start, settling to nothing; the bars are on the same tape for both screens.
            float strength = (float)Math.Pow(1 - _wipe, 1.5);
            PlaceBars(mainOut.Height, strength);
            FastForward(mainOut, strength);
            if (sideOut is not null) FastForward(sideOut, strength);
        }

        if (!Noise) return;
        uint frameSeed = _rng;
        Dirty(mainOut);
        if (sideOut is not null)
        {
            _rng = frameSeed ^ 0xA5A5A5A5u; // the same tape, but not the same dots
            Dirty(sideOut);
        }
    }

    private static void Capture(Framebuffer drawing, ref Framebuffer? copy)
    {
        if (copy is null || copy.Width != drawing.Width || copy.Height != drawing.Height) copy = new Framebuffer(drawing.Width, drawing.Height);
        drawing.Pixels.CopyTo(copy.Pixels, 0);
    }

    private static void Copy(Framebuffer src, Framebuffer dst)
    {
        int n = Math.Min(src.Pixels.Length, dst.Pixels.Length);
        src.Pixels.AsSpan(0, n).CopyTo(dst.Pixels);
    }

    /// <summary>The fast-forward noise bars: each scrolls quickly through the picture at its own speed.</summary>
    private void PlaceBars(int height, float strength)
    {
        for (int i = 0; i < BarCount; i++)
        {
            double speed = (i % 2 == 0 ? 1 : -1) * (520 + 230 * i);  // rows per second
            double travel = height + 80;
            double pos = (i * travel / BarCount + _time * speed) % travel;
            if (pos < 0) pos += travel;
            int half = (int)((6 + 5 * i) * (0.4f + 0.6f * strength)) + (int)(Next01() * 3);
            _bars[i] = ((int)pos - 40, half);
        }
    }

    private void FastForward(Framebuffer fb, float strength)
    {
        int w = fb.Width, h = fb.Height;
        double waver = _time * 37;
        for (int y = 0; y < h; y++)
        {
            Span<byte> row = fb.Pixels.AsSpan(y * w, w);
            // Distance below the nearest bar (tearing trails under it), or inside one.
            bool inBar = false;
            int below = int.MaxValue;
            foreach (var (center, half) in _bars)
            {
                int d = y - center;
                if (Math.Abs(d) <= half) inBar = true;
                else if (d > half) below = Math.Min(below, d - half);
            }

            float shift = strength * 4f * MathF.Sin((float)(y * 0.09 + waver));     // the whole picture wavers
            if (below < 18) shift += strength * (18 - below) * 1.6f;                 // lines tear after a bar passes
            if (inBar) shift += (float)((Next01() - 0.5) * 30 * strength);
            ShiftRow(row, (int)shift);

            if (inBar) Streaks(row, 0.75, 3, 12);
            else Streaks(row, 0.08 * strength, 2, 6);
        }
    }

    private void Dirty(Framebuffer fb)
    {
        int w = fb.Width, h = fb.Height;
        for (int y = 0; y < h; y++)
        {
            Span<byte> row = fb.Pixels.AsSpan(y * w, w);
            if (Next01() < 0.008) ShiftRow(row, Next01() < 0.5 ? -1 : 1); // the odd line slips a dot
            // Ghost: a faint copy of the picture two dots to the right (right to left, so it reads the clean pixels).
            for (int x = w - 1; x >= 2; x--)
            {
                int ghost = row[x - 2] >> 2;
                if (ghost > row[x]) row[x] = (byte)ghost;
            }
            Streaks(row, 0.16, 2, 3); // even grain, top to bottom
        }
    }

    /// <summary>Moves a row sideways by <paramref name="shift"/> dots (+ = right), blanking what's uncovered.</summary>
    private static void ShiftRow(Span<byte> row, int shift)
    {
        int w = row.Length;
        shift = Math.Clamp(shift, -w / 2, w / 2);
        if (shift > 0)
        {
            row[..(w - shift)].CopyTo(row[shift..]);
            row[..shift].Clear();
        }
        else if (shift < 0)
        {
            row[-shift..].CopyTo(row);
            row[(w + shift)..].Clear();
        }
    }

    /// <summary>
    /// Tape noise: short horizontal dashes (1–8 dots), each lit with chance <paramref name="density"/>
    /// at a level from <paramref name="min"/> to <paramref name="max"/>. Brighten-only.
    /// </summary>
    private void Streaks(Span<byte> row, double density, int min, int max)
    {
        for (int x = 0; x < row.Length;)
        {
            int run = 1 + (int)(Next01() * 8);
            if (Next01() < density)
            {
                byte level = (byte)(min + (int)(Next01() * (max - min + 1)));
                for (int i = x; i < Math.Min(row.Length, x + run); i++)
                    if (level > row[i]) row[i] = level;
            }
            x += run;
        }
    }

    private double Next01()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return (_rng >> 8) / (double)(1 << 24);
    }
}
