# CurtaSynth factory samples

Everything in this folder can be used, changed and redistributed freely, including in
commercial work, with no attribution required.

| Folder | What | Source and license |
|---|---|---|
| `Instruments/` (all except NYLON GUITAR) | Piano, harp, marimba, kalimba, strumstick, glockenspiel, tubular bells, hand chimes, pipe organ, alto recorder | Recordings from the [Versilian Community Sample Library](https://github.com/sgossner/VCSL) by Versilian Studios, released into the public domain under **CC0 1.0** |
| `Instruments/HARPSICHORD/`, `Instruments/XYLOPHONE SOFT/`, `Instruments/VIBRAPHONE SOFT/`, `Instruments/VIBRAPHONE BOWED/` | French harpsichord, soft-mallet xylophone, soft-mallet and bowed vibraphone multisamples | Recordings from the [Versilian Community Sample Library](https://github.com/sgossner/VCSL), **CC0 1.0** |
| `Instruments/BOWED PSALTERY/`, `WINE GLASSES/`, `DAN TRANH/`, `OCARINA/`, `RENAISSANCE ORGAN/`, `BALAFON/`, `MBIRA/`, `FM PIANO/` | Bowed psaltery, rubbed wine glasses, Vietnamese zither, ocarina, Renaissance organ (8'), soft-mallet balafon, Zimbabwean mbira, Yamaha TX81Z FM piano | Recordings from the [Versilian Community Sample Library](https://github.com/sgossner/VCSL), **CC0 1.0** |
| `Instruments/NYLON GUITAR/` | Plucked guitar | Synthesised by `tools/samples/generate_ambient.py` (physical model), **CC0 1.0** |
| `Ambient/` | Seamless stereo beds: rain, wind, ocean, stream, crickets, cicadas, birds, campfire, rumble | Synthesised by `tools/samples/generate_ambient.py`, **CC0 1.0** |
| `SPRITEPILOT/` | Twelve alternate 13.2-second loop beds: rain, wind, campfire, forest, cave, ocean, river, night, desert wind, city at night, dungeon, rain on roof | [SpritePilot ambient pack](https://spritepilot.com/free-game-assets/sound-effects/ambient), **CC0 1.0** |
| `Hits/` | One-shots for SCATTER layers: drops, twig, thunder, gust, birds, cricket | Synthesised, **CC0 1.0** |
| `Hits/Bongos/`, `Hits/Conga/`, `Hits/Darbuka/` | Hand percussion hits with velocity and round-robin variations | Recordings from the [Versilian Community Sample Library](https://github.com/sgossner/VCSL), **CC0 1.0** |
| `Hits/GONG/`, `Hits/FRAME DRUM/`, `Hits/SLIT DRUM/`, `Hits/FINGER CYMBALS/`, `Hits/OCEAN DRUM/` | Gong strikes and scrape, frame drum, log drum, finger cymbals, ocean drum swells | Recordings from the [Versilian Community Sample Library](https://github.com/sgossner/VCSL), **CC0 1.0** (list: `tools/samples/vcsl-hits.txt`) |
| `Hits/Animals/`, `Ambient/Animals/` | Animal calls (farm, pets, frog, deer, crows, owls, songbirds, cockatiel, screaming piha, beetle) cut into one-shots, and looping beds (starlings, baby birds, swallows, toads, field cricket, grasshoppers, cicada, cat purr) | Recordings by Joseph Sardin from [BigSoundBank](https://bigsoundbank.com), **CC0 1.0**. Each file's source sound is listed, by ID, in `tools/samples/bigsoundbank-animals.txt` |
| `Textures/` | Tuned, seamless pads and drones for the sampler and granular | Synthesised, **CC0 1.0** |

File names end in the note they sound at (C4 = middle C); files in the same folder that differ
only by note form a multisample set, and the SAMPLER plays the nearest one.

Rebuild the animals with `tools/samples/prepare_animals.py`: BigSoundBank downloads go through a
page meant for people, so save the listed WAVs by hand first (`--missing` prints their links).
Rebuild with `tools/samples/prepare_instruments.py` (VCSL originals; `--only "NAME,..."` for a
few sets) and `tools/samples/generate_ambient.py`. Check pitch with
`tools/samples/measure_octaves.py`. VCSL's octave numbering differs between instruments, so the
measured offset goes in each instrument's `octave` setting.

The harpsichord, xylophone, vibraphone and hand-drum sets were added before
`prepare_instruments.py` listed them, so its lists don't rebuild those yet.
