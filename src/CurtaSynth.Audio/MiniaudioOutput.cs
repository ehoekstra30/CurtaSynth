using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CurtaSynth.Audio;

/// <summary>Playback device backed by the native miniaudio shim (native/curtaaudio).</summary>
public sealed unsafe partial class MiniaudioOutput : IAudioOutput
{
    private const string Lib = "curtaaudio";

    private readonly RenderCallback _render;
    private GCHandle _self;
    private nint _device;

    /// <summary>Opens the default playback device. The device may not honour the requested rate/period.</summary>
    public MiniaudioOutput(RenderCallback render, int sampleRate = 48000, int channels = 2, int periodFrames = 256)
    {
        _render = render;
        _self = GCHandle.Alloc(this);

        uint actualRate, actualPeriod;
        _device = ca_open((uint)sampleRate, (uint)channels, (uint)periodFrames,
            &OnRender, GCHandle.ToIntPtr(_self), &actualRate, &actualPeriod);
        if (_device == 0)
        {
            _self.Free();
            throw new InvalidOperationException("Failed to open audio device.");
        }

        SampleRate = (int)actualRate;
        Channels = channels;
        PeriodFrames = (int)actualPeriod;
    }

    public int SampleRate { get; }
    public int Channels { get; }
    public int PeriodFrames { get; }

    public void Start()
    {
        if (ca_start(_device) != 0) throw new InvalidOperationException("Failed to start audio device.");
    }

    public void Stop() => ca_stop(_device);

    public void Dispose()
    {
        if (_device != 0)
        {
            ca_close(_device); // blocks until the callback thread has stopped
            _device = 0;
        }
        if (_self.IsAllocated) _self.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRender(float* output, uint frames, uint channels, nint user)
    {
        var self = (MiniaudioOutput)GCHandle.FromIntPtr(user).Target!;
        var buffer = new Span<float>(output, (int)(frames * channels));
        try
        {
            self._render(buffer, (int)channels);
        }
        catch
        {
            // An exception must never cross into native code; output silence instead.
            buffer.Clear();
        }
    }

    [LibraryImport(Lib)]
    private static partial nint ca_open(uint sampleRate, uint channels, uint periodFrames,
        delegate* unmanaged[Cdecl]<float*, uint, uint, nint, void> render, nint user,
        uint* actualRate, uint* actualPeriod);

    [LibraryImport(Lib)]
    private static partial int ca_start(nint device);

    [LibraryImport(Lib)]
    private static partial int ca_stop(nint device);

    [LibraryImport(Lib)]
    private static partial void ca_close(nint device);
}
