#!/usr/bin/env python3
"""
Generates CurtaSynth's own ambient content (public domain, CC0, like the rest of Factory):

    content/Samples/Stock/Ambient/   seamless stereo beds (rain, wind, ocean, stream, night, ...)
    content/Samples/Stock/Hits/      one-shots for SCATTER layers (drops, birds, twigs, thunder, ...)
    content/Samples/Stock/Textures/  tuned, seamless pads and drones ("GLASS PAD A3"): grain sources
    content/Samples/Stock/Instruments/NYLON GUITAR/  a modelled (Karplus-Strong) guitar

    python3 tools/samples/generate_ambient.py

Everything is synthesised (no recordings), deterministic (fixed seeds) and needs only numpy.
Loops are periodic by construction: noise is shaped in the frequency domain of the whole loop,
envelopes complete whole cycles, events wrap around the end, and tuned partials sit exactly on
the loop's frequency bins, so the last sample flows into the first.
"""
import os, struct
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FACTORY = os.path.join(ROOT, "content", "Samples", "Stock")
BED_RATE, TEX_RATE, HIT_RATE, GTR_RATE = 24000, 32000, 32000, 44100
BED_SECONDS, TEX_SECONDS = 12, 8


def write(path, x, rate):
    """x: (n,) mono or (n, 2) stereo, peak-normalised to −3 dBFS, written as 16-bit PCM."""
    x = np.asarray(x, dtype=np.float64)
    x = x * (0.7 / max(1e-9, np.max(np.abs(x))))
    ch = 1 if x.ndim == 1 else x.shape[1]
    pcm = (np.clip(x, -1, 1) * 32767).round().astype("<i2").tobytes()
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(b"RIFF" + struct.pack("<I", 36 + len(pcm)) + b"WAVE")
        f.write(b"fmt " + struct.pack("<IHHIIHH", 16, 1, ch, rate, rate * 2 * ch, 2 * ch, 16))
        f.write(b"data" + struct.pack("<I", len(pcm)) + pcm)
    print(f"{path[len(ROOT) + 1:]}  {len(x) / rate:.1f} s")


# ---- building blocks ------------------------------------------------------------------------

def shaped(rng, n, rate, mag):
    """Periodic noise whose spectrum follows mag(freqs) (circular: loops seamlessly)."""
    f = np.fft.rfftfreq(n, 1 / rate)
    spec = (rng.standard_normal(len(f)) + 1j * rng.standard_normal(len(f))) * mag(np.maximum(f, 1e-3))
    spec[0] = 0
    x = np.fft.irfft(spec, n)
    return x / (np.std(x) + 1e-12)


def band(lo, hi, slope=0.0):
    """Magnitude: band-pass between lo and hi (smooth edges), tilted by f^slope."""
    return lambda f: (f ** slope) / np.sqrt(1 + (lo / f) ** 4) / np.sqrt(1 + (f / hi) ** 4)


def cyc(rng, n, cycles, depth=1.0):
    """A smooth periodic wobble (whole cycles over the loop), −depth..depth."""
    t = np.arange(n) / n
    w = sum(rng.uniform(0.5, 1) * np.sin(2 * np.pi * (c * t + rng.uniform())) for c in cycles)
    return depth * w / max(1e-9, np.max(np.abs(w)))


def place(out, event, pos, gains):
    """Adds a (mono) event at pos, wrapping past the end, panned by gains (gl, gr)."""
    n = len(out)
    idx = (pos + np.arange(len(event))) % n
    out[idx, 0] += event * gains[0]
    out[idx, 1] += event * gains[1]


def pan(p):
    a = (p + 1) * np.pi / 4
    return np.cos(a), np.sin(a)


def decay(rate, seconds, tau):
    return np.exp(-np.arange(int(seconds * rate)) / (tau * rate))


def lowpass(x, rate, cutoff):
    """Circular (loop-safe) low-pass, gentle 4th-order-like slope."""
    f = np.fft.rfftfreq(len(x), 1 / rate)
    return np.fft.irfft(np.fft.rfft(x, axis=0) * (1 / np.sqrt(1 + (f / cutoff) ** 8))[:, None] if x.ndim == 2
                        else np.fft.rfft(x) / np.sqrt(1 + (f / cutoff) ** 8), len(x), axis=0)


def stereo(rng, n, rate, mag, width=0.7):
    a, b = shaped(rng, n, rate, mag), shaped(rng, n, rate, mag)
    return np.stack([a, a * (1 - width) + b * width], axis=1)


# ---- beds -----------------------------------------------------------------------------------

def rain(rng):
    r, n = BED_RATE, BED_RATE * BED_SECONDS
    out = stereo(rng, n, r, band(400, 7000, -0.3), 0.9) * 0.25
    out *= (1 + 0.15 * cyc(rng, n, [1, 3]))[:, None]
    for _ in range(4500):  # patter: tiny filtered ticks
        m = int(0.004 * r)
        e = rng.standard_normal(m) * np.exp(-np.arange(m) / (0.0008 * r))
        place(out, e * rng.lognormal(-2.2, 0.6), rng.integers(n), pan(rng.uniform(-1, 1)))
    for _ in range(90):  # nearer drops: short pitched plinks
        f0 = rng.uniform(900, 2600)
        t = np.arange(int(0.05 * r)) / r
        e = np.sin(2 * np.pi * f0 * (1 + 3 * t) * t) * np.exp(-t / 0.008)
        place(out, e * rng.uniform(0.15, 0.5), rng.integers(n), pan(rng.uniform(-0.9, 0.9)))
    return out


def wind(rng):
    r, n = BED_RATE, BED_RATE * BED_SECONDS
    out = np.zeros((n, 2))
    for i, (lo, hi) in enumerate([(80, 300), (200, 700), (450, 1400), (900, 3000)]):
        layer = stereo(rng, n, r, band(lo, hi, -0.5), 0.8)
        env = np.clip(0.55 + 0.45 * cyc(rng, n, [1, 2, 3 + i]), 0, 1) ** 2
        out += layer * env[:, None] * (1.0 / (1 + i * 0.6))
    gust = 0.6 + 0.4 * cyc(rng, n, [1, 2])
    return out * gust[:, None]


def ocean(rng):
    r, n = BED_RATE, BED_RATE * 16
    out = np.zeros((n, 2))
    low = stereo(rng, n, r, band(60, 900, -0.8), 0.6)
    hiss = stereo(rng, n, r, band(600, 9000, -0.2), 0.9)
    t = np.arange(n) / r
    for start, side in [(0.5, -0.4), (6.0, 0.3), (11.2, -0.1)]:  # three waves per loop
        d = (t - start) % 16
        rise = np.clip(d / 2.2, 0, 1) ** 2
        wash = np.exp(-np.maximum(d - 2.2, 0) / 1.6)
        env = np.where(d < 2.2, rise, wash)
        crash = np.where(d < 2.2, rise ** 3, np.exp(-np.maximum(d - 2.2, 0) / 0.7))
        gl, gr = pan(side)
        out[:, 0] += (low[:, 0] * env + hiss[:, 0] * crash * 0.8) * gl
        out[:, 1] += (low[:, 1] * env + hiss[:, 1] * crash * 0.8) * gr
    return out + low * 0.08


def stream(rng):
    r, n = BED_RATE, BED_RATE * BED_SECONDS
    out = stereo(rng, n, r, band(250, 4000, -0.4), 0.8) * 0.3
    for _ in range(int(35 * BED_SECONDS)):  # bubbles: little rising sine blips
        f0 = rng.uniform(350, 1600)
        tau = rng.uniform(0.004, 0.02)
        t = np.arange(int(tau * 6 * r)) / r
        e = np.sin(2 * np.pi * f0 * (1 + 40 * tau * t / (tau * 6)) * t) * np.exp(-t / tau)
        place(out, e * rng.lognormal(-1.6, 0.5), rng.integers(n), pan(rng.uniform(-0.8, 0.8)))
    return out


def night(rng):
    r, n = BED_RATE, BED_RATE * BED_SECONDS
    out = stereo(rng, n, r, band(80, 1500, -0.9), 0.7) * 0.06  # night air
    for c in range(6):  # crickets: pulse trains at ~4–5 kHz
        f0 = rng.uniform(3900, 5200)
        dist = rng.uniform(0.25, 1.0)
        period = rng.uniform(0.45, 0.9)
        syll, gap, count = rng.uniform(0.012, 0.02), rng.uniform(0.01, 0.02), int(rng.integers(2, 5))
        t = np.arange(int((syll + gap) * count * r)) / r
        gate = ((t % (syll + gap)) < syll).astype(float)
        e = np.sin(2 * np.pi * f0 * t) * gate * np.sin(np.pi * np.clip(t / t[-1], 0, 1)) ** 0.3
        g = pan(rng.uniform(-1, 1))
        pos = rng.uniform(0, period)
        while pos < BED_SECONDS:
            place(out, e * dist * rng.uniform(0.8, 1.0), int(pos * r), g)
            pos += period * rng.uniform(0.95, 1.05)
    return out


def cicadas(rng):
    r, n = BED_RATE, BED_RATE * BED_SECONDS
    out = np.zeros((n, 2))
    t = np.arange(n) / r
    for g in range(3):
        buzz = shaped(rng, n, r, band(3500, 8000))
        rate = round(rng.uniform(180, 320) * BED_SECONDS) / BED_SECONDS  # whole cycles per loop
        am = (0.5 + 0.5 * np.sin(2 * np.pi * rate * t)) ** 3
        swell = np.clip(0.5 + 0.5 * cyc(rng, n, [1, 2]), 0.05, 1) ** 1.5
        gl, gr = pan([-0.6, 0.1, 0.7][g])
        v = buzz * am * swell * rng.uniform(0.6, 1)
        out[:, 0] += v * gl
        out[:, 1] += v * gr
    return out


def bird_call(rng, r, species):
    """A short call: a few FM chirps (each species its own shape)."""
    parts = []
    for k in range(int(rng.integers(2, 6))):
        dur = {0: 0.06, 1: 0.12, 2: 0.18}[species] * rng.uniform(0.7, 1.3)
        t = np.arange(int(dur * r)) / r
        f_start, f_end = {0: (3800, 5200), 1: (2600, 3800), 2: (2200, 1700)}[species]
        f = f_start + (f_end - f_start) * (t / dur) ** rng.uniform(0.5, 2)
        f = f * (1 + 0.04 * np.sin(2 * np.pi * rng.uniform(25, 60) * t))
        ph = 2 * np.pi * np.cumsum(f) / r
        env = np.sin(np.pi * t / dur) ** 2
        parts.append(np.sin(ph) * env)
        parts.append(np.zeros(int(rng.uniform(0.03, 0.12) * r)))
    return np.concatenate(parts)


def forest(rng):
    r, n = BED_RATE, BED_RATE * BED_SECONDS
    out = stereo(rng, n, r, band(100, 2500, -0.8), 0.8) * 0.08
    out *= (0.7 + 0.3 * cyc(rng, n, [1, 2]))[:, None]
    for _ in range(14):
        call = bird_call(rng, r, int(rng.integers(3)))
        far = rng.uniform(0.2, 1.0)
        place(out, call * far * 0.5, rng.integers(n), pan(rng.uniform(-1, 1)))
    return out


def fire(rng):
    r, n = BED_RATE, BED_RATE * BED_SECONDS
    rumble = stereo(rng, n, r, band(40, 350, -0.6), 0.5) * 0.5 * (0.7 + 0.3 * cyc(rng, n, [2, 5, 9]))[:, None]
    hiss = stereo(rng, n, r, band(1500, 9000), 0.9) * 0.05
    out = rumble + hiss
    for _ in range(int(25 * BED_SECONDS)):
        length = rng.uniform(0.001, 0.006)
        m = int(length * r) + 8
        e = shaped(rng, 256, r, band(800, 9000))[:m] * np.exp(-np.arange(m) / (length / 3 * r))
        place(out, e * rng.pareto(2.5) * 0.15, rng.integers(n), pan(rng.uniform(-0.7, 0.7)))
    return out


def rumble(rng):
    r, n = BED_RATE, BED_RATE * BED_SECONDS
    out = stereo(rng, n, r, band(25, 220, -1.0), 0.5)
    return out * (0.6 + 0.4 * cyc(rng, n, [1, 2, 3]))[:, None]


# ---- one-shots ------------------------------------------------------------------------------

def drop(rng):
    r = HIT_RATE
    t = np.arange(int(0.25 * r)) / r
    f0 = rng.uniform(600, 1300)
    x = np.sin(2 * np.pi * f0 * (1 + 2.5 * t) * t) * np.exp(-t / 0.03)
    return x + 0.3 * np.sin(2 * np.pi * 2.7 * f0 * t) * np.exp(-t / 0.008)


def twig(rng):
    r = HIT_RATE
    x = np.zeros(int(0.3 * r))
    for _ in range(int(rng.integers(2, 5))):
        start = int(rng.uniform(0, 0.08) * r)
        e = shaped(rng, 2048, r, band(500, 7000))[:600] * np.exp(-np.arange(600) / (0.003 * r))
        x[start:start + 600] += e * rng.uniform(0.5, 1)
    return x


def thunder(rng):
    r, n = HIT_RATE, HIT_RATE * 9
    x = shaped(rng, n, r, band(20, 400, -1.0))
    t = np.arange(n) / r
    env = np.zeros(n)
    for start, size in [(0.0, 1.0), (0.6, 0.7), (1.7, 0.8), (3.0, 0.4)]:
        d = np.maximum(t - start, 0)
        env += size * (1 - np.exp(-d / 0.15)) * np.exp(-d / 1.6) * (t >= start)
    crack = shaped(rng, n, r, band(300, 5000)) * np.exp(-t / 0.25) * 0.35
    return x * env + crack


def gust(rng):
    r, n = HIT_RATE, HIT_RATE * 5
    t = np.arange(n) / n
    x = shaped(rng, n, r, band(150, 1800, -0.5))
    return x * np.sin(np.pi * t) ** 2


def single_bird(rng, species):
    call = bird_call(rng, HIT_RATE, species)
    return np.concatenate([call, np.zeros(int(0.1 * HIT_RATE))])


def cricket_chirp(rng):
    r = HIT_RATE
    t = np.arange(int(0.12 * r)) / r
    gate = ((t % 0.03) < 0.016).astype(float)
    return np.sin(2 * np.pi * 4500 * t) * gate


# ---- tuned textures (partials exactly on the loop's FFT bins: perfectly periodic) -----------

def note_hz(name):
    names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"]
    return 440 * 2 ** ((names.index(name[:-1]) + (int(name[-1]) + 1) * 12 - 69) / 12)


def partials(rng, rate, seconds, items, spread_bins=0):
    """items: (freq, amplitude) pairs. Each partial lands on an exact bin; spread_bins adds
    neighbouring bins (slow beating, like an ensemble). Returns stereo (n, 2)."""
    n = rate * seconds
    out = []
    for ch in range(2):
        spec = np.zeros(n // 2 + 1, complex)
        for f, a in items:
            k = int(round(f * seconds))
            for d in range(-spread_bins, spread_bins + 1):
                if 0 < k + d < len(spec):
                    w = a * (1.0 if d == 0 else rng.uniform(0.2, 0.6))
                    spec[k + d] += w * np.exp(2j * np.pi * rng.uniform())
        out.append(np.fft.irfft(spec, n))
    return np.stack(out, axis=1)


def saw_partials(f0, cutoff, detunes):
    items = []
    for cents in detunes:
        f = f0 * 2 ** (cents / 1200)
        for h in range(1, int(min(cutoff * 2, 12000) / f)):
            items.append((f * h, (1 / h) / np.sqrt(1 + (f * h / cutoff) ** 4)))
    return items


def warm_pad(rng, note):
    x = partials(rng, TEX_RATE, TEX_SECONDS, saw_partials(note_hz(note), 1800, [-14, -6, 0, 5, 12]), 1)
    return x * (0.8 + 0.2 * cyc(rng, len(x), [1, 2]))[:, None]


def glass_pad(rng, note):
    f0 = note_hz(note)
    items = [(f0 * h, a) for h, a in [(1, 1), (2, 0.5), (3, 0.35), (4, 0.3), (5, 0.12), (6, 0.18), (8, 0.15), (10, 0.06), (12, 0.05)]]
    items += [(f0 * 2 ** (c / 1200), 0.6) for c in (-7, 7)]
    return partials(rng, TEX_RATE, TEX_SECONDS, items, 2)


def choir(rng, note):
    f0 = note_hz(note)
    formants = [(700, 1.0, 110), (1150, 0.5, 120), (2600, 0.25, 160), (3300, 0.15, 200)]  # "ah"
    def gain(f):
        return sum(a * np.exp(-((f - c) / w) ** 2) for c, a, w in formants) + 0.02
    items = []
    for cents in (-9, -3, 3, 10):
        f = f0 * 2 ** (cents / 1200)
        for h in range(1, int(5000 / f)):
            items.append((f * h, gain(f * h) / h ** 0.5))
    x = partials(rng, TEX_RATE, TEX_SECONDS, items, 2)
    breath = stereo(rng, len(x), TEX_RATE, lambda fr: np.sqrt(gain(fr)) * band(300, 6000)(fr), 0.9)
    return x / np.std(x) + breath * 0.08


def dark_drone(rng, note):
    f0 = note_hz(note)
    items = [(f0 * h, (1 / h) * (1.0 if h % 2 else 0.35)) for h in range(1, 40) if f0 * h < 3000]
    x = partials(rng, TEX_RATE, TEX_SECONDS, items, 1)
    noise = stereo(rng, len(x), TEX_RATE, band(40, 600, -0.8), 0.6)
    return x / np.std(x) + noise * 0.15


def shimmer(rng, note):
    f0 = note_hz(note)
    items = [(f0 * m, a) for m, a in [(1, 1), (1.5, 0.6), (2, 0.8), (3, 0.5), (4, 0.6), (6, 0.35), (8, 0.3)]]
    x = partials(rng, TEX_RATE, TEX_SECONDS, items, 3)
    return x * (0.75 + 0.25 * cyc(rng, len(x), [2, 3, 5]))[:, None]


def bowed_metal(rng, note):
    f0 = note_hz(note)
    items = [(f0 * m, a) for m, a in [(1, 1), (2.76, 0.6), (5.40, 0.4), (8.93, 0.25), (13.34, 0.12)]]
    x = partials(rng, TEX_RATE, TEX_SECONDS, items, 2)
    return x * (0.7 + 0.3 * cyc(rng, len(x), [1, 3]))[:, None]


# ---- modelled guitar ------------------------------------------------------------------------

def guitar(rng, note):
    """Extended Karplus-Strong: plucked noise burst (pick-position comb) in a tuned, damped loop, plus a little body."""
    r = GTR_RATE
    f0 = note_hz(note)
    n = int(4.0 * r)
    period = r / f0
    delay = int(period - 0.6)    # leave 0.1..1.1 samples for the all-pass, so it stays stable
    frac = period - 0.5 - delay  # the averaging filter adds half a sample
    c = (1 - frac) / (1 + frac)  # all-pass fractional tuning (|c| < 1)
    burst = rng.uniform(-1, 1, delay)
    pick = int(delay * 0.13)
    burst = burst - np.roll(burst, pick)  # pluck 13% from the bridge
    burst = np.convolve(burst, [0.25, 0.5, 0.25], "same")  # a soft (nylon) pluck
    buf = np.concatenate([burst, np.zeros(n)])
    damp = 0.9985 - 0.0004 * max(0, (f0 - 300) / 100)  # high strings ring a little shorter
    ap_x = ap_y = 0.0
    for i in range(delay, n + delay):
        avg = 0.5 * (buf[i - delay] + buf[i - delay - 1]) * damp if i - delay - 1 >= 0 else 0.0
        y = c * avg + ap_x - c * ap_y  # all-pass
        ap_x, ap_y = avg, y
        buf[i] += y
    x = buf[delay:delay + n]
    body = sum(np.sin(2 * np.pi * fb * np.arange(int(0.08 * r)) / r) * np.exp(-np.arange(int(0.08 * r)) / (0.012 * r)) * a
               for fb, a in [(98, 1.0), (205, 0.6), (390, 0.3)])
    x = x + 0.15 * np.convolve(x, body, "full")[:n] / np.max(np.abs(body))
    fade = int(0.3 * r)
    x[-fade:] *= np.cos(np.linspace(0, np.pi / 2, fade)) ** 2
    return x


def main():
    seed = iter(range(1000, 2000))
    rng = lambda: np.random.default_rng(next(seed))
    beds = {"RAIN": rain, "WIND": wind, "OCEAN": ocean, "STREAM": stream, "NIGHT CRICKETS": night,
            "CICADAS": cicadas, "FOREST BIRDS": forest, "CAMPFIRE": fire, "DEEP RUMBLE": rumble}
    for name, fn in beds.items():
        write(os.path.join(FACTORY, "Ambient", name + ".wav"), fn(rng()), BED_RATE)

    hits = {"WATER DROP 1": drop, "WATER DROP 2": drop, "WATER DROP 3": drop, "TWIG SNAP": twig,
            "THUNDER": thunder, "WIND GUST": gust, "CRICKET CHIRP": cricket_chirp,
            "BIRD TRILL": lambda g: single_bird(g, 0), "BIRD WHISTLE": lambda g: single_bird(g, 1),
            "BIRD CALL": lambda g: single_bird(g, 2)}
    for name, fn in hits.items():
        write(os.path.join(FACTORY, "Hits", name + ".wav"), fn(rng()), HIT_RATE)

    textures = [("WARM PAD", warm_pad, "C3"), ("GLASS PAD", glass_pad, "A3"), ("CHOIR AIR", choir, "A3"),
                ("DARK DRONE", dark_drone, "A1"), ("SHIMMER", shimmer, "E4"), ("BOWED METAL", bowed_metal, "D3")]
    for name, fn, note in textures:
        write(os.path.join(FACTORY, "Textures", f"{name} {note}.wav"), fn(rng(), note), TEX_RATE)

    for note in ["E2", "A2", "D3", "G3", "B3", "E4"]:
        write(os.path.join(FACTORY, "Instruments", "NYLON GUITAR", f"NYLON GUITAR {note}.wav"), guitar(rng(), note), GTR_RATE)


if __name__ == "__main__":
    main()
