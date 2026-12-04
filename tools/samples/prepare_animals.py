#!/usr/bin/env python3
"""
Builds the stock animal samples from BigSoundBank recordings (CC0 1.0, by Joseph Sardin).

    python3 tools/samples/prepare_animals.py --missing WORKDIR     # what's still to download, with links
    python3 tools/samples/prepare_animals.py WORKDIR               # build into content/Samples/Stock
    ... --out DIR                                                   # build somewhere else (a dry run)

BigSoundBank's downloads go through a check that's meant for people, so this script doesn't
download: save each WAV listed in bigsoundbank-animals.txt into WORKDIR by hand (from its
page's Download button, WAV format). A file is found by its 4-digit id or its title anywhere
in its name, so the site's own file names work. Rename one if it isn't found.

- HIT lines: one-shots for SCATTER layers, mono 48 kHz, in Hits/Animals/NAME/NAME n.wav.
  split=N cuts up to N separate calls out of one recording (the loudest, kept in order);
  gap=S (default 0.12) is the longest pause that still counts as inside one call.
- BED lines: seamless stereo loops for BED layers, 32 kHz, in Ambient/Animals/NAME.wav.

Rumble below 50 Hz is removed, each hit is trimmed, faded and peak-normalised to -3 dBFS, and
each bed is levelled to -20 dBFS RMS with its end crossfaded into its start (equal power).
Needs only Python 3 and numpy.
"""
import os, re, struct, sys
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
STOCK = os.path.join(ROOT, "content", "Samples", "Stock")
LIST = os.path.join(os.path.dirname(os.path.abspath(__file__)), "bigsoundbank-animals.txt")
SITE = "https://bigsoundbank.com/"
HIT_RATE, BED_RATE = 48000, 32000


def entries():
    for line in open(LIST, encoding="utf-8"):
        if not line.strip() or line.startswith("#"):
            continue
        kind, name, sid, page, title, opts = line.rstrip("\n").split("|")
        options = dict(o.split("=") for o in opts.split())
        yield dict(kind=kind, name=name, id=sid, url=SITE + page, title=title, opts={k: float(v) for k, v in options.items()})


def norm(s):
    return re.sub(r"[^a-z0-9]+", " ", s.lower()).strip()


def find(work, e):
    token = re.compile(rf"(?<!\d){e['id']}(?!\d)")
    title = norm(e["title"])
    for folder, _, files in os.walk(work):
        for f in files:
            if not f.lower().endswith(".wav"):
                continue
            stem = os.path.splitext(f)[0]
            if token.search(stem) or norm(stem) == title or norm(stem).endswith(" " + title):
                return os.path.join(folder, f)
    return None


def read_wav(path):
    """Any PCM (8/16/24/32-bit) or float WAV, any channel count: (frames x channels float64, rate)."""
    data = open(path, "rb").read()
    if data[:4] != b"RIFF" or data[8:12] != b"WAVE":
        raise ValueError(f"{path}: not a WAV file")
    pos, fmt, audio = 12, None, None
    while pos + 8 <= len(data):
        cid, size = data[pos:pos + 4], struct.unpack("<I", data[pos + 4:pos + 8])[0]
        if cid == b"fmt ":
            fmt = struct.unpack("<HHIIHH", data[pos + 8:pos + 24])
            if fmt[0] == 0xFFFE:
                fmt = (struct.unpack("<H", data[pos + 32:pos + 34])[0],) + fmt[1:]
        elif cid == b"data":
            audio = data[pos + 8:pos + 8 + size]
        pos += 8 + size + (size & 1)
    tag, channels, rate, _, _, bits = fmt
    if tag == 3:
        x = np.frombuffer(audio[:len(audio) // (bits // 8) * (bits // 8)], "<f4" if bits == 32 else "<f8").astype(np.float64)
    elif bits == 8:
        x = (np.frombuffer(audio, np.uint8).astype(np.float64) - 128) / 128
    elif bits == 16:
        x = np.frombuffer(audio[:len(audio) // 2 * 2], "<i2").astype(np.float64) / 32768
    elif bits == 24:
        b = np.frombuffer(audio[:len(audio) // 3 * 3], np.uint8).reshape(-1, 3).astype(np.int32)
        v = b[:, 0] | (b[:, 1] << 8) | (b[:, 2] << 16)
        x = np.where(v >= 1 << 23, v - (1 << 24), v).astype(np.float64) / (1 << 23)
    elif bits == 32:
        x = np.frombuffer(audio[:len(audio) // 4 * 4], "<i4").astype(np.float64) / 2 ** 31
    else:
        raise ValueError(f"{path}: unsupported {bits}-bit WAV")
    return x[: len(x) // channels * channels].reshape(-1, channels), rate


def write_wav16(path, x, rate):
    channels = 1 if x.ndim == 1 else x.shape[1]
    pcm = (np.clip(x, -1, 1) * 32767).round().astype("<i2").tobytes()
    with open(path, "wb") as f:
        f.write(b"RIFF" + struct.pack("<I", 36 + len(pcm)) + b"WAVE")
        f.write(b"fmt " + struct.pack("<IHHIIHH", 16, 1, channels, rate, rate * 2 * channels, 2 * channels, 16))
        f.write(b"data" + struct.pack("<I", len(pcm)) + pcm)


def resample_hp(x, rate, out_rate, cut=50.0):
    """Band-limited resample of each channel through the FFT, removing everything below `cut` Hz."""
    n = len(x)
    m = int(round(n * out_rate / rate))
    spec = np.fft.rfft(x, axis=0)
    f = np.fft.rfftfreq(n, 1 / rate)
    spec *= np.clip((f - cut * 0.5) / (cut * 0.5), 0, 1)[:, None]     # gentle ramp up to the cutoff
    keep = min(len(spec), m // 2 + 1)
    out = np.zeros((m // 2 + 1, x.shape[1]), complex)
    out[:keep] = spec[:keep]
    edge = int(keep * 0.95)                                            # soften the top so nothing rings
    out[edge:keep] *= np.linspace(1, 0, keep - edge)[:, None]
    return np.fft.irfft(out, m, axis=0) * (m / n)


def envelope(mono, rate, ms=10):
    w = max(1, int(rate * ms / 1000))
    return np.sqrt(np.convolve(mono ** 2, np.ones(w) / w, mode="same"))


def calls(mono, rate, count, gap=0.12):
    """The `count` loudest separate calls, as (start, end) samples in time order."""
    env = envelope(mono, rate)
    thr = env.max() * 0.12
    above = env > thr
    edges = np.flatnonzero(np.diff(above.astype(np.int8)))
    starts = list(edges[~above[edges]] + 1) if len(edges) else []
    ends = list(edges[above[edges]] + 1) if len(edges) else []
    if above[0]:
        starts.insert(0, 0)
    if above[-1]:
        ends.append(len(mono))
    runs = []
    for s, e in zip(starts, ends):
        if runs and s - runs[-1][1] < gap * rate:                # a short dip inside one call
            runs[-1][1] = e
        else:
            runs.append([s, e])
    found = []
    for s, e in runs:
        if e - s < 0.08 * rate:
            continue
        a = s
        while a > max(0, s - int(0.06 * rate)) and env[a] > thr * 0.25:
            a -= 1
        b = e
        while b < min(len(mono) - 1, e + int(0.6 * rate)) and env[b] > thr * 0.15:
            b += 1
        found.append((a, b, env[s:e].max()))
    found.sort(key=lambda r: -r[2])
    return sorted((a, b) for a, b, _ in found[:count])


def shape_hit(x, rate, seconds):
    x = x[: int(seconds * rate)].copy()
    fade_in, fade_out = int(0.003 * rate), min(len(x) // 3, int(0.12 * rate))
    x[:fade_in] *= np.linspace(0, 1, fade_in)
    x[-fade_out:] *= np.cos(np.linspace(0, np.pi / 2, fade_out)) ** 2
    return x * (0.7 / max(1e-9, np.abs(x).max()))


def build_hits(name, items):
    folder = os.path.join(STOCK, "Hits", "Animals", name)
    os.makedirs(folder, exist_ok=True)
    for f in os.listdir(folder):
        if re.fullmatch(re.escape(name) + r" \d+\.wav", f):
            os.remove(os.path.join(folder, f))
    n = 0
    for path, e in items:
        x, rate = read_wav(path)
        # Clean first (rumble would hold the envelope up and hide the gaps between calls), then cut.
        mono = resample_hp(x.mean(axis=1)[:, None], rate, HIT_RATE)[:, 0]
        seconds = e["opts"].get("seconds", 4.0)
        if "split" in e["opts"]:
            pieces = calls(mono, HIT_RATE, int(e["opts"]["split"]), e["opts"].get("gap", 0.12))
        else:
            s, _ = (calls(mono, HIT_RATE, 1) or [(0, 0)])[0]
            pieces = [(s, len(mono))]
        for a, b in pieces:
            y = shape_hit(mono[a:b], HIT_RATE, seconds)
            n += 1
            out = os.path.join(folder, f"{name} {n}.wav")
            write_wav16(out, y, HIT_RATE)
            print(f"{os.path.relpath(out, ROOT)}  {len(y) / HIT_RATE:.1f} s  (from {e['id']} {e['title']})")


def build_bed(path, e):
    x, rate = read_wav(path)
    if x.shape[1] == 1:
        x = np.repeat(x, 2, axis=1)
    x = x[:, :2]
    start, seconds, xf = e["opts"].get("start", 0.0), e["opts"].get("seconds", 16.0), 1.5
    total = seconds + xf
    if len(x) / rate < start + total:                              # a short recording: start earlier
        start = max(0.0, len(x) / rate - total)
    seg = x[int(start * rate): int((start + total) * rate)]
    seg = resample_hp(seg, rate, BED_RATE)
    n, f = int(seconds * BED_RATE), int(xf * BED_RATE)
    if len(seg) < n + f:
        raise ValueError(f"{e['title']}: only {len(seg) / BED_RATE:.1f} s, need {seconds + xf:.1f} s")
    t = np.linspace(0, 1, f)[:, None]
    loop = seg[:n].copy()
    loop[:f] = seg[:f] * np.sqrt(t) + seg[n:n + f] * np.sqrt(1 - t)  # the end flows into the start
    loop *= 0.1 / max(1e-9, np.sqrt(np.mean(loop ** 2)))                # -20 dBFS RMS
    loop *= min(1.0, 0.9 / np.abs(loop).max())
    folder = os.path.join(STOCK, "Ambient", "Animals")
    os.makedirs(folder, exist_ok=True)
    out = os.path.join(folder, f"{e['name']}.wav")
    write_wav16(out, loop, BED_RATE)
    print(f"{os.path.relpath(out, ROOT)}  {seconds:.0f} s stereo  (from {e['id']} {e['title']})")


def main():
    args = sys.argv[1:]
    missing_only = "--missing" in args
    args = [a for a in args if a != "--missing"]
    global STOCK
    if "--out" in args:
        i = args.index("--out")
        STOCK = args[i + 1]
        del args[i:i + 2]
    if len(args) != 1:
        sys.exit(__doc__)
    work = args[0]
    all_entries = list(entries())
    found = [(find(work, e), e) for e in all_entries]
    missing = [e for p, e in found if p is None]
    for e in missing:
        print(f"missing {e['id']}  {e['title']:34s} {e['url']}")
    if missing_only or missing:
        print(f"{len(all_entries) - len(missing)} of {len(all_entries)} files found in {work}")
        sys.exit(1 if missing else 0)
    hits = {}
    for path, e in found:
        if e["kind"] == "HIT":
            hits.setdefault(e["name"], []).append((path, e))
        else:
            build_bed(path, e)
    for name, items in hits.items():
        build_hits(name, items)


if __name__ == "__main__":
    main()
