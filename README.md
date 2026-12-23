# CurtaSynth

A free and open-source synth, sequencer and ambient soundscape workstation, written in .NET 10.
It looks and plays like a piece of hardware, with two dot-matrix screens, encoders and buttons.

![CurtaSynth main menu](docs/screencaps/splash.png)

## What it does

- **Synths and a sampler.** Play built-in synth voices, or play the bundled multisampled
  instruments: piano, harp, mallets, organs, world instruments and more.
- **Ambient beds.** Layer looping soundscapes such as rain, wind, ocean, crickets and campfire,
  and scatter one-shot hits over them (drops, birds, animal calls, hand percussion).
- **Sequencer.** Build patterns over several bars and play them back.
- **Groovebox.** Eight tracks of drum machines, samples and synth patches on 16 trig pads, with a
  different value for any knob on any step, conditional trigs, retrigs, fills and pattern chains.
- **Effects.** Nine effects in any order, from reverb and delay to drive and EQ, each with its own page
  of fine tuning. The reverb can shimmer, duck under your playing, or freeze its tail.

## Two versions

- **PC (Linux / Windows).** The two screens sit next to virtual knobs, buttons and a piano.
  Everything can be played with the keyboard alone or with the mouse alone.
- **Hardware (Raspberry Pi / Radxa).** Only the two screens are drawn, on SPI panels. You play it
  with physical encoders, buttons and MIDI. The low-end target is the Pi Zero 2 W.

## Screenshots

| | |
|---|---|
| ![Filter curve and mod envelope](docs/screencaps/ADSR.png) | ![LFOs and mod matrix](docs/screencaps/LFO.png) |
| Filter and mod envelope | LFOs and the mod matrix |
| ![Oscillator mixer and noise](docs/screencaps/osc.png) | ![Sampler oscillator with a nylon guitar](docs/screencaps/guitar.png) |
| Oscillator mixer and noise | Sampler oscillator (nylon guitar) |
| ![Effects chain and output](docs/screencaps/effects.png) | ![Step sequencer](docs/screencaps/seq.png) |
| Effects chain and output | Step sequencer |
| ![System settings in the green colour scheme](docs/screencaps/settings.png) | |
| Settings, green phosphor scheme | |

## Try it

You don't need .NET installed to run a prebuilt version. Grab one from the
[nightly release](../../releases/tag/nightly):

- **Linux:** `tar xzf CurtaSynth-linux-x64.tar.gz && ./CurtaSynth-linux-x64/CurtaSynth`
  (on a Pi or other ARM machine, use the `-linux-arm64` download instead)
- **Windows:** unzip the download and run `CurtaSynth.exe`. The build is unsigned, so
  SmartScreen may ask you to confirm.

## Build from source

You need the .NET 10 SDK. On Linux you also need gcc, which builds the native audio library.

```sh
dotnet build
dotnet test
dotnet run --project src/CurtaSynth.Desktop
```

## Layout

| Path | What's there |
|---|---|
| `src/CurtaSynth.Engine` | Real-time audio engine and DSP. It never touches the UI. |
| `src/CurtaSynth.Core` | Lock-free ring buffers that connect the engine and the UI |
| `src/CurtaSynth.Ui` | Dot-matrix UI, which sees only the hardware abstraction layer (HAL) |
| `src/CurtaSynth.Hal` | Hardware abstraction: encoders, buttons, faders, notes, framebuffer |
| `src/CurtaSynth.Desktop` | PC app |
| `src/CurtaSynth.Audio`, `Midi`, `Content` | Audio output, MIDI input, and sample and preset loading |
| `native/` | Small C audio library built on [miniaudio](https://miniaud.io) |
| `content/Samples/Stock` | Factory samples, all CC0. See the README there for sources. |
| `tools/samples` | Scripts that rebuild or generate the samples |
| `docs/hardware` | Notes on building the hardware version |

## License

MIT. The factory samples are CC0.
