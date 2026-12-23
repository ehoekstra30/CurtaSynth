using System.Runtime;
using CurtaSynth.Audio;
using CurtaSynth.Content;
using CurtaSynth.Desktop;
using CurtaSynth.Engine;
using CurtaSynth.Engine.Create;
using CurtaSynth.Engine.Groove;
using CurtaSynth.Midi;
using CurtaSynth.Ui;

// Build stamp, e.g. "nightly+1a2b3c4" from CI (set with -p:InformationalVersion=...).
string build = System.Reflection.Assembly.GetExecutingAssembly()
    .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
    .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "dev";

if (args is ["--snapshot", var snapshotPath, .. var turns])
    return Snapshot.Run(snapshotPath, turns, build);

Console.WriteLine($"CurtaSynth {build}");

// FLAC / MP3 (and WAV) through miniaudio when its native library is there; WAV-only otherwise.
var decoders = MiniaudioDecoder.IsAvailable() ? new Decoders([new WavDecoder(), new MiniaudioDecoder()]) : Decoders.Default;
int installed = FactoryContent.Install(ContentLibrary.DefaultRoot); // factory samples into ~/CurtaSynth/Samples/Stock
if (installed > 0) Console.WriteLine($"Installed {installed} factory samples into {Path.Combine(ContentLibrary.DefaultRoot, "Samples", FactoryContent.Folder)}");
var content = ContentLibrary.Load(decoders: decoders);
Console.WriteLine($"Content: {content.Wavetables.Count} wavetables, {content.Samples.Count} granular sources (user folder: {content.Root})");
foreach (string warning in content.Warnings) Console.Error.WriteLine($"Skipped {warning}");

// Keep the GC from stopping the world while the audio thread is running.
GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

SynthEngine? engine = null;
ProjectHost? project = null; // CREATE's player, mixed into the engine's output
GrooveHost? groove = null;   // and GROOVE's
MiniaudioOutput? audio = null;
string? audioProblem = null; // shown on screen, so silence is never a mystery
try
{
    audio = new MiniaudioOutput((buffer, channels) => engine!.Render(buffer, channels));
    engine = new SynthEngine(audio.SampleRate, content);
    project = new ProjectHost(audio.SampleRate, content);
    groove = new GrooveHost(audio.SampleRate, content);
    engine.MixIn = new MixInGroup(project.MixIn, groove.MixIn); // before audio starts
    audio.Start();
    Console.WriteLine($"Audio: {audio.SampleRate} Hz, {audio.Channels} ch, period {audio.PeriodFrames} frames");
}
catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException)
{
    // No sound device: keep running so the UI can still be worked on.
    Console.Error.WriteLine($"Audio unavailable ({ex.Message}); running silent.");
    audioProblem = ex is DllNotFoundException ? "AUDIO LIBRARY MISSING (libcurtaaudio.so)" : "NO AUDIO DEVICE";
    audio?.Dispose();
    audio = null;
    engine = new SynthEngine(48000, content);
    project = new ProjectHost(48000, content);
    groove = new GrooveHost(48000, content);
    engine.MixIn = new MixInGroup(project.MixIn, groove.MixIn);
}

// MIDI: straight into the engine's real-time queue; the router also tells the UI what's happening.
var midi = new MidiRouter(engine);
using RawMidiInput? midiInput = RawMidiInput.IsSupported ? new RawMidiInput(midi.Handle) : null;
if (midiInput is not null)
    midiInput.DevicesChanged += devices =>
    {
        midi.Devices = devices;
        Console.WriteLine($"MIDI devices: {(devices.Count == 0 ? "none" : string.Join(", ", devices))}");
    };

// The audio callback outputs silence when rendering throws: say why on the console.
using var faultWatch = audio is null ? null : new Timer(_ =>
{
    if (audio.TakeFault() is { } fault) Console.Error.WriteLine($"Audio render failed (silence): {fault}");
}, null, 500, 500);

using (audio)
using (var host = new DesktopHost())
{
    var panel = new DesktopPanel();
    var ui = new UiRoot(engine, panel, content, new OfflineRenderer(content), midiInput is null ? null : midi, build, startInMenu: true, audioProblem: audioProblem, project: project, groove: groove);
    host.Run(ui, panel, midiInput is null ? null : midi);
    audio?.Stop();
}
return 0;
