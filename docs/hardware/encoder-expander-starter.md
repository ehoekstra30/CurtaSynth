# Encoder to GPIO expander starter schematic

**Status:** provisional. This is a logical wiring schematic, not a fabrication-ready PCB design.

## Assumptions

- The mini PC has a Raspberry Pi-compatible 2×20, 2.54 mm GPIO header.
- The header exposes 3.3 V I²C on physical pins 3 (SDA/GPIO2) and 5 (SCL/GPIO3).
- Ten mechanical incremental encoders each have A, B, and push-switch contacts (30 inputs total).
- Two MCP23017 16-bit I²C GPIO expanders are used, five encoders per chip.
- Encoder contacts are dry contacts to ground. All logic is 3.3 V.

Confirm the header pinout and logic voltage against the eventual mini PC before connecting it.

## Logical schematic

```text
                 MINI PC — assumed 2×20 header
            ┌──────────────────────────────────────┐
3V3 pin 1 ──┤ 3V3                              GND ├── pin 6 ───────────┐
SDA  pin 3 ─┤ GPIO2 / SDA1                        │                    │
SCL  pin 5 ─┤ GPIO3 / SCL1                   GPIO17├── pin 11 ◄── INT* ─┤
            └─────┬────────┬───────────────────────┘           │        │
                  │        │                                   │        │
                  │        └──────────── SCL ───────────────┐  │        │
                  └─────────────────── SDA ─────────────┐   │  │        │
                                                        │   │  │        │
         ┌────────────────────────┐       ┌─────────────┴───┴──┴───┐    │
         │ U1 MCP23017, 0x20      │       │ U2 MCP23017, 0x21      │    │
3V3 ────┤ VDD                INT*├───┐   │ VDD                INT*├────┘
GND ────┤ VSS                    │   └───┤ VSS                    │── GND
SDA ────┤ SDA                    │       │ SDA                    │
SCL ────┤ SCL                    │       │ SCL                    │
        │ GPA0..7, GPB0..6       │       │ GPA0..7, GPB0..6       │
        └──────────┬─────────────┘       └───────────┬────────────┘
                   │                                 │
             Encoders 0–4                      Encoders 5–9
            (A, B, SW each)                    (A, B, SW each)
                   │                                 │
                   └──────── all contacts ───────────┘
                                  to GND

INT* shared open-drain net: add one 10 kΩ pull-up to 3.3 V.
```

`INT*` means configure the expander interrupt output as active-low, open-drain. Enable interrupt-on-change for the encoder inputs. The two open-drain interrupt outputs can share the host interrupt net; add one pull-up (start with 10 kΩ) from that net to 3.3 V. Keep the expander boards' own interrupt pull-ups disabled if they would create extra pull-ups on the shared net.

## Input assignment

| Expander | Address | Inputs | Assignment |
| --- | --- | --- | --- |
| U1 | `0x20` | GPA0–GPA7, GPB0–GPB6 | Encoders 0–4: A, B, SW per encoder |
| U2 | `0x21` | GPA0–GPA7, GPB0–GPB6 | Encoders 5–9: A, B, SW per encoder |

For each MCP23017, tie A0/A1/A2 to GND for `0x20`; tie A0 to 3.3 V and A1/A2 to GND for `0x21`. Tie RESET high to 3.3 V (directly or through the breakout's existing pull-up). Unused inputs can remain inputs and be disabled in software; do not leave any used input without a defined pull-up.

## Wiring notes

- Use the expander's internal pull-ups for A, B, and SW initially; configure those pins as inputs. In software, decode A/B as quadrature and debounce SW. Do not add large RC filters to A/B in this starter design.
- Connect grounds between the PC header, both expanders, and all encoder switches. Never feed 5 V into the assumed 3.3 V header or expander I/O.
- Check the breakout boards for onboard SDA/SCL pull-ups and their voltage rail. Keep the I²C pull-ups connected to 3.3 V, and avoid stacking multiple low-value pull-ups.
- The MCP23017 interrupt flag is cleared by reading the captured/current port state. Treat INT as a prompt to read both expanders, then decode the sampled states.
- This is a reasonable bring-up topology, but expander interrupts report changes rather than queueing every quadrature edge. If fast turns or simultaneous turns lose steps, move the encoder scanning/decoding to a small MCU with hardware-timed inputs and report events to the PC.

## Raspberry Pi-style header mapping used here

| Physical pin | Signal | Use |
| ---: | --- | --- |
| 1 | 3V3 | Expander logic supply and interrupt pull-up |
| 3 | GPIO2 / SDA1 | I²C data |
| 5 | GPIO3 / SCL1 | I²C clock |
| 6 | GND | Common ground |
| 11 | GPIO17 | Shared expander interrupt |

This mapping is an assumption for the schematic only; 2×20 headers are not guaranteed to share the Raspberry Pi pinout.

## References

- [Raspberry Pi computer hardware documentation](https://www.raspberrypi.com/documentation/computers/raspberry-pi.html) — 40-pin header and GPIO/I²C pin mapping.
- [Microchip MCP23017/MCP23S17 datasheet](https://ww1.microchip.com/downloads/en/DeviceDoc/20001952C.pdf) — I²C addressing, interrupt behavior, and open-drain interrupt configuration.
