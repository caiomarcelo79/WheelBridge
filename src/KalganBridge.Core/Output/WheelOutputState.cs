namespace KalganBridge.Core.Output;

/// <summary>Logical wheel/controller buttons independent of target wheel hardware layout.</summary>
[Flags]
public enum WheelLogicalButtons : uint
{
    None = 0,
    DpadUp = 1u << 0,
    DpadDown = 1u << 1,
    DpadLeft = 1u << 2,
    DpadRight = 1u << 3,
    /// <summary>Xbox A / PlayStation Cross.</summary>
    Primary = 1u << 4,
    /// <summary>Xbox B / PlayStation Circle.</summary>
    Secondary = 1u << 5,
    /// <summary>Xbox X / PlayStation Square.</summary>
    Tertiary = 1u << 6,
    /// <summary>Xbox Y / PlayStation Triangle.</summary>
    Quaternary = 1u << 7,
    LeftPaddle = 1u << 8,
    RightPaddle = 1u << 9,
    LeftBumper = 1u << 10,
    RightBumper = 1u << 11,
    L2 = 1u << 12,
    R2 = 1u << 13,
    L3 = 1u << 14,
    R3 = 1u << 15,
    Start = 1u << 16,
    Back = 1u << 17,
    Guide = 1u << 18,
    Plus = 1u << 19,
    Minus = 1u << 20,
    DialCw = 1u << 21,
    DialCcw = 1u << 22,
    Enter = 1u << 23,
    Horn = 1u << 24,
    Extra1 = 1u << 25,
    Extra2 = 1u << 26,
    Extra3 = 1u << 27,
    Extra4 = 1u << 28,
    /// <summary>Dedicated extra button 1 on the H-shifter body (e.g. High/Low).</summary>
    ShifterExtra1 = 1u << 29,
    /// <summary>Dedicated extra button 2 on the H-shifter body (e.g. Handbrake / Park).</summary>
    ShifterExtra2 = 1u << 30,
}

/// <summary>
/// Backend-agnostic virtual steering wheel report produced by <see cref="Mapping.UniversalMapper"/>.
/// Consumed by ViGEm Xbox 360, vJoy, and USB/IP Logitech wheel outputs.
/// </summary>
public struct WheelOutputState
{
    /// <summary>Normalized steering [-1, +1] (-1 = full left, +1 = full right).</summary>
    public double Steering;

    /// <summary>16-bit unsigned steering [0..65535] (32768 = center).</summary>
    public ushort SteeringU16;

    /// <summary>Throttle [0..1].</summary>
    public double Throttle;

    /// <summary>Brake [0..1].</summary>
    public double Brake;

    /// <summary>Clutch [0..1].</summary>
    public double Clutch;

    /// <summary>POV hat in hundredths of a degree [0..35999], or -1 for centered.</summary>
    public int Pov;

    /// <summary>Physically engaged H-shifter gear: null = neutral, 0 = reverse, 1..7 = forward.</summary>
    public int? EngagedGear;

    /// <summary>Sequential shift up pulse (from paddle or H-shifter sequential translation).</summary>
    public bool ShiftUp;

    /// <summary>Sequential shift down pulse (from paddle or H-shifter sequential translation).</summary>
    public bool ShiftDown;

    /// <summary>True when either the physical clutch pedal threshold or auto-clutch is active.</summary>
    public bool ClutchHeld;

    /// <summary>True when H-shifter should be emitted as discrete gear buttons rather than sequential pulses.</summary>
    public bool EmitDirectGears;

    public WheelLogicalButtons Buttons;

    public readonly bool Has(WheelLogicalButtons button) => (Buttons & button) == button;
}
