using System.Buffers.Binary;
using System.IO.Compression;
using CurtaSynth.Audio;
using CurtaSynth.Content;
using CurtaSynth.Engine;
using CurtaSynth.Engine.Create;
using CurtaSynth.Engine.Groove;
using CurtaSynth.Hal;
using CurtaSynth.Ui;

namespace CurtaSynth.Desktop;

/// <summary>
/// Headless render of the panel to a PNG: runs engine + UI offline for a moment, no window or
/// sound card needed. Usage: CurtaSynth.Desktop --snapshot out.png [encoder:delta | n:note | p:pages ...]
/// e.g. "0:1" turns encoder 0 by +1, "n:69" holds MIDI note 69 (A4) through the capture,
/// "p:2" turns the page knob two pages right, "c:1" clicks (pushes) encoder 1. Arguments apply in order.
/// </summary>
internal static class Snapshot
{
    public static int Run(string path, IEnumerable<string> turns, string build = "dev")
    {
        // "menu" as the first argument starts on the main menu (like the app); otherwise in the synth.
        bool menu = turns.FirstOrDefault() == "menu";
        if (menu) turns = turns.Skip(1);
        const int rate = 48000, fps = 60;
        FactoryContent.Install(ContentLibrary.DefaultRoot);
        var content = ContentLibrary.Load(decoders: MiniaudioDecoder.IsAvailable() ? new Decoders([new WavDecoder(), new MiniaudioDecoder()]) : null);
        var engine = new SynthEngine(rate, content);
        var project = new ProjectHost(rate, content);
        var groove = new GrooveHost(rate, content);
        engine.MixIn = new MixInGroup(project.MixIn, groove.MixIn);
        var panel = new DesktopPanel();
        var ui = new UiRoot(engine, panel, content, new OfflineRenderer(content), new CurtaSynth.Midi.MidiRouter(engine), build, startInMenu: menu, project: project, groove: groove);

        var held = new List<int>();
        double seconds = 1; // "t:4" renders 4 s of frames before the picture (let a scene play)
        foreach (string arg in turns)
        {
            string[] parts = arg.Split(':');
            if (parts[0] == "c")
            {
                ui.HandleEvent(ControlEvent.Push(int.Parse(parts[1]), true));
                ui.HandleEvent(ControlEvent.Push(int.Parse(parts[1]), false));
            }
            else if (parts[0] == "play")
            {
                ui.HandleEvent(ControlEvent.ButtonEvent(PanelButton.Play, true));
            }
            else if (parts[0] is "pad" or "hold")
            {
                // "pad:0" taps a trig pad, "hold:0" keeps it down (GROOVE)
                ui.HandleEvent(ControlEvent.PadEvent(int.Parse(parts[1]), true));
                if (parts[0] == "pad") ui.HandleEvent(ControlEvent.PadEvent(int.Parse(parts[1]), false));
            }
            else if (parts[0] is "rec" or "track" or "pattern" or "keys")
            {
                ui.HandleEvent(ControlEvent.ButtonEvent(Enum.Parse<PanelButton>(parts[0] == "rec" ? nameof(PanelButton.Record) : parts[0], ignoreCase: true), true));
            }
            else if (parts[0] == "t")
            {
                seconds = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (parts[0] == "p")
            {
                ui.HandleEvent(ControlEvent.Turn(Panel.PageEncoder, int.Parse(parts[1])));
            }
            else if (parts[0] == "n")
            {
                int note = int.Parse(parts[1]);
                held.Add(note - PianoLayout.BaseNote);
                ui.HandleEvent(ControlEvent.NoteEvent(note, true));
            }
            else
            {
                ui.HandleEvent(ControlEvent.Turn(int.Parse(parts[0]), int.Parse(parts[1])));
            }
        }

        var fb = new Framebuffer();
        var side = new Framebuffer();
        var audio = new float[rate / fps * 2];
        for (int frame = 0; frame < (int)(fps * seconds); frame++)
        {
            engine.Render(audio, 2);
            ui.Update(1.0 / fps);
            ui.Render(fb, side);
        }

        var canvas = new Canvas(PanelRenderer.CanvasWidth, PanelRenderer.CanvasHeight);
        var keysDown = new bool[PianoLayout.Keys.Length];
        foreach (int k in held) if ((uint)k < (uint)keysDown.Length) keysDown[k] = true;
        new PanelRenderer().Draw(canvas, fb, side, panel, shiftActive: false, keysDown);
        WritePng(path, canvas);
        Console.WriteLine($"wrote {path}");
        return 0;
    }

    private static void WritePng(string path, Canvas canvas)
    {
        using var file = File.Create(path);
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, canvas.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], canvas.Height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // RGB
        WriteChunk(file, "IHDR", ihdr);

        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[1 + canvas.Width * 3];
            for (int y = 0; y < canvas.Height; y++)
            {
                for (int x = 0; x < canvas.Width; x++)
                {
                    uint p = canvas.Pixels[y * canvas.Width + x];
                    row[1 + x * 3] = (byte)(p >> 16);
                    row[2 + x * 3] = (byte)(p >> 8);
                    row[3 + x * 3] = (byte)p;
                }
                z.Write(row);
            }
        }
        WriteChunk(file, "IDAT", raw.ToArray());
        WriteChunk(file, "IEND", []);
    }

    private static void WriteChunk(Stream s, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
        for (int i = 0; i < 4; i++) header[4 + i] = (byte)type[i];
        s.Write(header);
        s.Write(data);

        uint crc = Crc32(header[4..], 0xFFFFFFFFu);
        crc = Crc32(data, crc) ^ 0xFFFFFFFFu;
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
        s.Write(tail);
    }

    private static uint Crc32(ReadOnlySpan<byte> data, uint crc)
    {
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }
}
