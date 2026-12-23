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

    public bool PadsActive { get; private set; }
    public (byte Level, string Label)[] Pads { get; } = Enumerable.Repeat(((byte)0, ""), Panel.PadCount).ToArray();
    public Dictionary<PanelButton, (bool Lit, string Label)> Buttons { get; } = [];

    public void SetPadsActive(bool active) => PadsActive = active;
    public void SetPad(int pad, byte level, string label)
    {
        if ((uint)pad < (uint)Pads.Length) Pads[pad] = (level, label);
    }

    public void SetButton(PanelButton button, bool lit, string label) => Buttons[button] = (lit, label);
}
