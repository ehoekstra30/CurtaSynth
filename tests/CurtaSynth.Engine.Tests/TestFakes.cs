using CurtaSynth.Core;
using CurtaSynth.Hal;

namespace CurtaSynth.Engine.Tests;

/// <summary>Records what the UI sends instead of making sound.</summary>
internal sealed class FakeEngine : IEngineLink
{
    public List<EngineCommand> Sent { get; } = [];
    public int SampleRate => 48000;
    public SampleRing Scope { get; } = new(16);
    public EnvelopeMonitor AmpEnvelope { get; } = new();
    public GrainMonitor Grains { get; } = new();
    public EnvelopeMonitor ModEnvelope { get; } = new();
    public LfoMonitor Lfos { get; } = new();
    public LevelMonitor Output { get; } = new();
    public ArpMonitor Arp { get; } = new();
    public PlaybackMonitor PreviewPlayback { get; } = new();
    public PlaybackMonitor SamplerPlayback { get; } = new();
    public List<PreviewClip?> Previews { get; } = [];
    public void Preview(PreviewClip? clip) => Previews.Add(clip);
    public List<PanelSound> Clicks { get; } = [];
    public void Click(PanelSound sound) => Clicks.Add(sound);

    public bool Send(in EngineCommand command)
    {
        Sent.Add(command);
        return true;
    }

    public List<EngineCommand> SentRealtime { get; } = [];

    public bool SendRealtime(in EngineCommand command)
    {
        SentRealtime.Add(command);
        return true;
    }

    /// <summary>Last value sent for a parameter.</summary>
    public float? Last(ParamId param) =>
        Sent.LastOrDefault(c => c.Type == EngineCommandType.SetParam && c.Param == param) is { Type: EngineCommandType.SetParam } c ? c.Value : null;
}

internal sealed class FakePanel : IPanelFeedback
{
    public float[] Rings { get; } = new float[Panel.EncoderCount];
    public string[] Labels { get; } = new string[Panel.EncoderCount];
    public void SetEncoderRing(int encoder, float position) => Rings[encoder] = position;
    public void SetEncoderLabel(int encoder, string label) => Labels[encoder] = label;
    public bool PadsActive { get; private set; }
    public (byte Level, string Label)[] Pads { get; } = new (byte, string)[Panel.PadCount];
    public Dictionary<PanelButton, (bool Lit, string Label)> Buttons { get; } = [];
    public void SetPadsActive(bool active) => PadsActive = active;
    public void SetPad(int pad, byte level, string label) => Pads[pad] = (level, label);
    public void SetButton(PanelButton button, bool lit, string label) => Buttons[button] = (lit, label);
}

internal static class TempDirs
{
    /// <summary>
    /// Deletes a test's temp folder. Background work the test started (a sample decode saving
    /// library.json, an export) may still be writing for a moment, so retry briefly instead of
    /// failing the test on "Directory not empty".
    /// </summary>
    public static void Delete(string dir)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 50)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException) when (attempt < 50)
            {
                Thread.Sleep(50);
            }
        }
    }
}
