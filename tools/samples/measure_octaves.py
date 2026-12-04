#!/usr/bin/env python3
"""
Checks that stock instrument files sound at the note in their name ("PIANO C4.wav" = MIDI 60).

    python3 tools/samples/measure_octaves.py "content/Samples/Stock/Instruments/MBIRA" ...

For each file it estimates the fundamental of a stretch after the attack two ways, a harmonic
product spectrum (HPS) and autocorrelation (ACF), and prints the named note and the difference
in semitones for each. They fail differently: HPS can lock onto overtones of bright or
inharmonic sounds (bowed psaltery, balafon), ACF loses resolution on very high notes. Trust an
instrument-wide offset both agree on.
A whole instrument reading +12 or -12 means its VCSL octave numbering is off: set its "octave"
in prepare_instruments.py and rebuild. Needs only Python 3 and numpy.
"""
import os, re, sys
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from prepare_instruments import read_wav, midi  # noqa: E402

NAME = re.compile(r" ([A-G]#?\d)\.wav$")


def fundamental(x, rate):
    start = min(len(x) // 4, int(0.15 * rate))
    seg = x[start:start + min(len(x) - start, int(0.8 * rate))]
    seg = seg * np.hanning(len(seg))
    n = 1 << 17
    spec = np.abs(np.fft.rfft(seg, n))
    hps = spec.copy()
    for k in (2, 3, 4):
        hps[: len(spec) // k] *= spec[::k][: len(spec) // k]
    lo, hi = int(30 * n / rate), int(4200 * n / rate)
    peak = lo + int(np.argmax(hps[lo:hi]))
    return peak * rate / n


def autocorrelation(x, rate):
    start = int(0.1 * rate)
    seg = x[start:start + int(0.3 * rate)]
    seg = seg - seg.mean()
    n = len(seg)
    ac = np.fft.irfft(np.abs(np.fft.rfft(seg, 2 * n)) ** 2)[:n]
    lo, hi = int(rate / 2000), int(rate / 40)
    best = ac[lo + int(np.argmax(ac[lo:hi]))]
    for lag in range(lo + 1, hi - 1):  # the shortest lag that's nearly as strong: not a subharmonic
        if ac[lag] > 0.85 * best and ac[lag] >= ac[lag - 1] and ac[lag] >= ac[lag + 1]:
            return rate / lag
    return rate / (lo + int(np.argmax(ac[lo:hi])))


def main():
    for folder in sys.argv[1:]:
        diffs = []
        for f in sorted(os.listdir(folder)):
            m = NAME.search(f)
            if not m:
                continue
            x, rate = read_wav(os.path.join(folder, f))
            named = midi(m.group(1))
            hps = 69 + 12 * np.log2(fundamental(x, rate) / 440) - named
            acf = 69 + 12 * np.log2(autocorrelation(x, rate) / 440) - named
            diffs.append((hps, acf))
            print(f"{f:32s} named {named:3d}  HPS {hps:+6.1f}  ACF {acf:+6.1f}")
        if diffs:
            d = np.array(diffs)
            print(f"== {os.path.basename(folder)}: median HPS {np.median(d[:, 0]):+.1f}, ACF {np.median(d[:, 1]):+.1f} semitones\n")


if __name__ == "__main__":
    main()
