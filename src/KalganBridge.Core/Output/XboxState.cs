namespace KalganBridge.Core.Output;

[Flags]
public enum XboxButtons
{
    None = 0,
    DpadUp = 1 << 0,
    DpadDown = 1 << 1,
    DpadLeft = 1 << 2,
    DpadRight = 1 << 3,
    Start = 1 << 4,
    Back = 1 << 5,
    LeftThumb = 1 << 6,
    RightThumb = 1 << 7,
    LeftShoulder = 1 << 8,
    RightShoulder = 1 << 9,
    Guide = 1 << 10,
    A = 1 << 11,
    B = 1 << 12,
    X = 1 << 13,
    Y = 1 << 14,
}

/// <summary>Virtual Xbox 360 report produced by the mapper.</summary>
public struct XboxState
{
    public short LeftX;
    public short LeftY;
    public short RightX;
    public short RightY;
    public byte LeftTrigger;
    public byte RightTrigger;
    public XboxButtons Buttons;

    public readonly bool Has(XboxButtons button) => (Buttons & button) == button;
}
