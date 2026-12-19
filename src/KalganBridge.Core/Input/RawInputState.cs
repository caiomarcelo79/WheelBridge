namespace KalganBridge.Core.Input;

/// <summary>Physical axes exposed by a DirectInput joystick, in DIJOYSTATE order.</summary>
public enum AxisId
{
    X = 0,
    Y = 1,
    Z = 2,
    RotationX = 3,
    RotationY = 4,
    RotationZ = 5,
    Slider0 = 6,
    Slider1 = 7,
}

/// <summary>
/// Snapshot of the physical wheel, independent of DirectInput types.
/// Axes use the DirectInput default range 0..65535.
/// </summary>
public sealed class RawInputState
{
    public const int AxisCount = 8;
    public const int AxisMax = 65535;
    public const int ButtonCount = 128;

    public int[] Axes { get; } = new int[AxisCount];
    public bool[] Buttons { get; } = new bool[ButtonCount];

    /// <summary>POV hats in hundredths of degrees; -1 means centered.</summary>
    public int[] Povs { get; } = { -1, -1, -1, -1 };

    public int GetAxis(AxisId axis) => Axes[(int)axis];

    public bool IsPressed(int button) => button >= 0 && button < Buttons.Length && Buttons[button];

    public RawInputState Clone()
    {
        var copy = new RawInputState();
        Array.Copy(Axes, copy.Axes, AxisCount);
        Array.Copy(Buttons, copy.Buttons, ButtonCount);
        Array.Copy(Povs, copy.Povs, Povs.Length);
        return copy;
    }
}
