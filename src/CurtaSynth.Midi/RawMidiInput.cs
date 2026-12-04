using System.Text.RegularExpressions;

namespace CurtaSynth.Midi;

/// <summary>
/// MIDI input from raw device nodes, with no native dependencies. On Linux, ALSA exposes every
/// MIDI port as /dev/snd/midiC&lt;card&gt;D&lt;device&gt;: USB keyboards on a desktop and on a Pi alike.
/// The directory is re-scanned every couple of seconds, so devices can come and go; each one
/// is read on its own background thread. (Software MIDI from other apps via the ALSA sequencer
/// isn't covered; that's a separate backend.)
/// </summary>
public sealed partial class RawMidiInput : IDisposable
{
    private readonly string _directory;
    private readonly Regex _pattern;
    private readonly Action<MidiMessage> _received;
    private readonly Dictionary<string, Device> _devices = [];
    private readonly HashSet<string> _finished = []; // hit end-of-file: don't reopen until it disappears
    private readonly Timer _scan;
    private bool _disposed;

    private sealed class Device(string path, string name)
    {
        public readonly string Path = path;
        public readonly string Name = name;
        public FileStream? Stream;
        public volatile bool Done;
    }

    /// <param name="directory">Where device nodes live (default /dev/snd).</param>
    /// <param name="received">Called on the device's reader thread for every message.</param>
    public RawMidiInput(Action<MidiMessage> received, string directory = "/dev/snd", string pattern = @"^midiC\d+D\d+$", TimeSpan? rescan = null)
    {
        _received = received;
        _directory = directory;
        _pattern = new Regex(pattern);
        _scan = new Timer(_ => Scan(), null, TimeSpan.Zero, rescan ?? TimeSpan.FromSeconds(2));
    }

    /// <summary>Raised (on a background thread) when the set of devices changes.</summary>
    public event Action<IReadOnlyList<string>>? DevicesChanged;

    public IReadOnlyList<string> DeviceNames
    {
        get { lock (_devices) return _devices.Values.Select(d => d.Name).ToList(); }
    }

    public static bool IsSupported => OperatingSystem.IsLinux();

    private void Scan()
    {
        if (_disposed || !Directory.Exists(_directory)) return;
        bool changed = false;
        string[] present = Directory.GetFiles(_directory).Where(p => _pattern.IsMatch(Path.GetFileName(p))).ToArray();

        lock (_devices)
        {
            foreach (var (path, device) in _devices.Where(kv => kv.Value.Done || !present.Contains(kv.Key)).ToList())
            {
                device.Stream?.Dispose();
                _devices.Remove(path);
                changed = true;
            }
            _finished.IntersectWith(present);

            foreach (string path in present)
            {
                if (_devices.ContainsKey(path) || _finished.Contains(path)) continue;
                try
                {
                    var device = new Device(path, DescribeDevice(path));
                    device.Stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 1);
                    _devices[path] = device;
                    new Thread(() => Read(device)) { IsBackground = true, Name = $"MIDI {device.Name}" }.Start();
                    changed = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Busy (another app has it) or no permission: try again on the next scan.
                }
            }
        }
        if (changed) DevicesChanged?.Invoke(DeviceNames);
    }

    private void Read(Device device)
    {
        var parser = new MidiParser();
        var buffer = new byte[256];
        try
        {
            while (!_disposed)
            {
                int n = device.Stream!.Read(buffer, 0, buffer.Length); // blocks until bytes arrive
                if (n <= 0) break;                                     // end of file (not a live device)
                parser.Feed(buffer.AsSpan(0, n), _received);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Unplugged.
        }
        lock (_devices) _finished.Add(device.Path);
        device.Done = true;
    }

    /// <summary>"midiC1D0" → the card's name from sysfs when available (e.g. "MiniLab3"), else the node name.</summary>
    private static string DescribeDevice(string path)
    {
        string node = Path.GetFileName(path);
        Match m = CardRegex().Match(node);
        if (m.Success)
        {
            string id = $"/sys/class/sound/card{m.Groups[1].Value}/id";
            try
            {
                if (File.Exists(id)) return File.ReadAllText(id).Trim() + (m.Groups[2].Value == "0" ? "" : $" {m.Groups[2].Value}");
            }
            catch (IOException) { }
        }
        return node;
    }

    [GeneratedRegex(@"^midiC(\d+)D(\d+)$")]
    private static partial Regex CardRegex();

    public void Dispose()
    {
        _disposed = true;
        _scan.Dispose();
        lock (_devices)
        {
            foreach (Device d in _devices.Values) d.Stream?.Dispose();
            _devices.Clear();
        }
    }
}
