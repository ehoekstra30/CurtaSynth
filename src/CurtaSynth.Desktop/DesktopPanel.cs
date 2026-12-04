using CurtaSynth.Hal;

namespace CurtaSynth.Desktop;

/// <summary>State the UI pushes to the virtual panel (LED rings, encoder labels).</summary>
internal sealed class DesktopPanel : IPanelFeedback
{
    public float[] Rings { get; } = new float[Panel.EncoderCount];
    public string[] Labels { get; } = Enumerable.Repeat("", Panel.EncoderCount).ToArray();

    public void SetEncoderRing(int encoder, float position)
    {
        if ((uint)encoder < (uint)Rings.Length) Rings[encoder] = position < 0 ? -1f : Math.Clamp(position, 0f, 1f);
    }

    public void SetEncoderLabel(int encoder, string label)
    {
        if ((uint)encoder < (uint)Labels.Length) Labels[encoder] = label;
    }
}
