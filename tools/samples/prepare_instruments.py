#!/usr/bin/env python3
"""
Builds content/Samples/Stock/Instruments from the Versilian Community Sample Library (VCSL),
which is public domain (CC0 1.0): https://github.com/sgossner/VCSL

    python3 tools/samples/prepare_instruments.py --download WORKDIR   # fetch the originals, then build
    python3 tools/samples/prepare_instruments.py WORKDIR              # build from an earlier download
    ... --only "GONG,MBIRA"                                            # just these instruments / hit sets

vcsl-instruments.txt lists the files: INSTRUMENT|VCSL folder|file names. Each output file is
named "INSTRUMENT NOTE.wav", so the sampler knows its root note and treats an instrument's
files as one multisample set. vcsl-hits.txt lists untuned one-shots the same way (NAME|folder|
files); they become Hits/NAME/NAME 1.wav, 2, ... for SCATTER layers. Processing: mono, leading silence trimmed, length capped, tail
faded, peak normalised, 16-bit. Sustained instruments (organ, recorder) skip their attack and are
made into seamless loops (the amp envelope supplies the attack), so patches can loop them.
Needs only Python 3 and numpy.
"""
import re, sys, os, struct, urllib.parse, urllib.request
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "content", "Samples", "Stock", "Instruments")
HITS_OUT = os.path.join(ROOT, "content", "Samples", "Stock", "Hits")
LIST = os.path.join(os.path.dirname(os.path.abspath(__file__)), "vcsl-instruments.txt")
HITS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "vcsl-hits.txt")
RAW_URL = "https://raw.githubusercontent.com/sgossner/VCSL/master/"

# seconds kept per instrument; loop = sustained, made loopable.
# octave: VCSL's note names don't all use the same octave numbering. Measured against the audio
# (spectral energy at the named fundamental), most of these sound an octave above their name;
# output files are named by the pitch you actually hear (C4 = middle C = MIDI 60).
SETTINGS = {
    "PIANO": dict(seconds=6.0, octave=1), "HARP": dict(seconds=5.0, octave=0), "MARIMBA": dict(seconds=3.0, octave=1),
    "KALIMBA": dict(seconds=4.0, octave=1), "STRUMSTICK": dict(seconds=4.0, octave=1), "GLOCKENSPIEL": dict(seconds=3.5, octave=1),
    "TUBULAR BELLS": dict(seconds=7.0, octave=1), "HAND CHIMES": dict(seconds=6.0, octave=1),
    "ORGAN": dict(seconds=2.5, loop=True, octave=1), "RECORDER": dict(seconds=2.0, loop=True, octave=1),
    # Added 2026-12-03; octaves measured the same way (see measure_octaves.py).
    "BOWED PSALTERY": dict(seconds=4.5, octave=1), "WINE GLASSES": dict(seconds=3.0, loop=True, octave=1),
    "DAN TRANH": dict(seconds=5.0, octave=1), "OCARINA": dict(seconds=2.0, loop=True, octave=1),
    "RENAISSANCE ORGAN": dict(seconds=2.5, loop=True, octave=1), "BALAFON": dict(seconds=2.5, octave=1),
    "MBIRA": dict(seconds=4.0, octave=1), "FM PIANO": dict(seconds=4.0, octave=0),  # the TX81Z is named as heard
}
# Cents to shift single recordings that were played out of tune (measured on the built file).
RETUNE = {("DAN TRANH", "C#4"): -38}
# Seconds kept per hit set (untuned one-shots).
HIT_SECONDS = {"GONG": 9.0, "FRAME DRUM": 2.0, "SLIT DRUM": 2.0, "FINGER CYMBALS": 5.0, "OCEAN DRUM": 8.0}
NOTE = re.compile(r"(?:^|_)([A-G]#?\d)(?=[_.])")
NOTE_INDEX = {n: i for i, n in enumerate(["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"])}


def read_wav(path):
    data = open(path, "rb").read()
    if data[:4] != b"RIFF" or data[8:12] != b"WAVE":
        raise ValueError(f"{path}: not a WAV file")
    pos, fmt, audio = 12, None, None
    while pos + 8 <= len(data):
        cid, size = data[pos:pos + 4], struct.unpack("<I", data[pos + 4:pos + 8])[0]
        body = data[pos + 8:pos + 8 + size]
        if cid == b"fmt ":
            fmt = struct.unpack("<HHIIHH", body[:16])
        elif cid == b"data":
            audio = body
        pos += 8 + size + (size & 1)
    tag, channels, rate, _, _, bits = fmt
    if tag not in (1, 0xFFFE):
        raise ValueError(f"{path}: unsupported WAV format {tag}")
    if bits == 16:
        x = np.frombuffer(audio[:len(audio) // 2 * 2], "<i2").astype(np.float64) / 32768
    elif bits == 24:
        b = np.frombuffer(audio[:len(audio) // 3 * 3], np.uint8).reshape(-1, 3).astype(np.int32)
        v = b[:, 0] | (b[:, 1] << 8) | (b[:, 2] << 16)
        x = np.where(v >= 1 << 23, v - (1 << 24), v).astype(np.float64) / (1 << 23)
    else:
        raise ValueError(f"{path}: unsupported {bits}-bit WAV")
    x = x[: len(x) // channels * channels].reshape(-1, channels)
    return x.mean(axis=1), rate


def write_wav16(path, x, rate):
    x = np.clip(x, -1, 1)
    pcm = (x * 32767).round().astype("<i2").tobytes()
    with open(path, "wb") as f:
        f.write(b"RIFF" + struct.pack("<I", 36 + len(pcm)) + b"WAVE")
        f.write(b"fmt " + struct.pack("<IHHIIHH", 16, 1, 1, rate, rate * 2, 2, 16))
        f.write(b"data" + struct.pack("<I", len(pcm)) + pcm)


def midi(note):
    return NOTE_INDEX[note[:-1]] + (int(note[-1]) + 1) * 12


def process(x, rate, note, seconds, loop=False, octave=0):
    x = x - x.mean()
    peak = np.max(np.abs(x))
    onset = int(np.argmax(np.abs(x) > peak * 0.02))
    x = x[max(0, onset - int(0.003 * rate)):]
    if loop:
        # Skip the attack, then cut a whole number of periods and crossfade its end into its start.
        x = x[int(0.35 * rate):]
        period = rate / (440.0 * 2 ** ((midi(note) - 69) / 12))
        n = int(round(int(seconds * rate / period) * period))
        xf = int(round(int(0.25 * rate / period) * period))
        seg = x[: n + xf].copy()
        t = np.arange(xf) / xf
        seg[:xf] = seg[:xf] * t + seg[n:n + xf] * (1 - t)
        x = seg[:n]
    else:
        x = x[: int(seconds * rate)]
        fade = min(len(x) // 3, int(0.25 * rate))
        x[-fade:] *= np.cos(np.linspace(0, np.pi / 2, fade)) ** 2
        x[: int(0.002 * rate)] *= np.linspace(0, 1, int(0.002 * rate))
    return x * (0.7 / max(1e-9, np.max(np.abs(x))))  # −3 dBFS


def retune(x, cents):
    """Shifts the pitch by resampling (windowed sinc, 64 points). For small corrections: no anti-alias filter."""
    half = 32
    pos = np.arange(0, len(x) - 1, 2 ** (cents / 1200))
    base = np.floor(pos).astype(int)
    padded = np.pad(x, half)
    y = np.zeros(len(pos))
    for k in range(-half + 1, half + 1):
        d = pos - (base + k)
        y += padded[base + k + half] * np.sinc(d) * np.i0(8 * np.sqrt(np.maximum(0, 1 - (d / half) ** 2))) / np.i0(8)
    return y


def main():
    args = sys.argv[1:]
    download = "--download" in args
    args = [a for a in args if a != "--download"]
    only = None
    if "--only" in args:
        i = args.index("--only")
        only = set(args[i + 1].split(","))
        del args[i:i + 2]
    if len(args) != 1:
        sys.exit(__doc__)
    work = args[0]
    build_hits(work, download, only)
    for line in open(LIST, encoding="utf-8"):
        if not line.strip():
            continue
        inst, folder, files = line.rstrip("\n").split("|")
        if only is not None and inst not in only:
            continue
        os.makedirs(os.path.join(OUT, inst), exist_ok=True)
        for name in files.split():
            src = fetch(work, inst, folder, name, download)
            named = NOTE.search(name).group(1)
            note = named[:-1] + str(int(named[-1]) + SETTINGS[inst]["octave"])  # the pitch you hear
            x, rate = read_wav(src)
            y = process(x, rate, note, **SETTINGS[inst])
            if (inst, note) in RETUNE:
                y = retune(y, RETUNE[inst, note])
            out = os.path.join(OUT, inst, f"{inst} {note}.wav")
            write_wav16(out, y, rate)
            print(f"{out[len(ROOT) + 1:]}  {len(y) / rate:.1f} s")


def fetch(work, inst, folder, name, download):
    src = os.path.join(work, inst, name)
    if download and not os.path.exists(src):
        os.makedirs(os.path.dirname(src), exist_ok=True)
        urllib.request.urlretrieve(RAW_URL + urllib.parse.quote(f"{folder}/{name}"), src)
    return src


def build_hits(work, download, only=None):
    """Untuned one-shots: mono, trimmed, capped, faded, normalised, numbered in list order."""
    for line in open(HITS, encoding="utf-8"):
        if not line.strip():
            continue
        name, folder, files = line.rstrip("\n").split("|")
        if only is not None and name not in only:
            continue
        os.makedirs(os.path.join(HITS_OUT, name), exist_ok=True)
        for i, file in enumerate(files.split(), 1):
            x, rate = read_wav(fetch(work, name, folder, file, download))
            y = process(x, rate, None, HIT_SECONDS[name])
            out = os.path.join(HITS_OUT, name, f"{name} {i}.wav")
            write_wav16(out, y, rate)
            print(f"{out[len(ROOT) + 1:]}  {len(y) / rate:.1f} s")


if __name__ == "__main__":
    main()
