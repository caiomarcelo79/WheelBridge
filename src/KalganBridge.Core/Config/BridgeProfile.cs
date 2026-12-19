using KalganBridge.Core.Input;
using KalganBridge.Core.Output;

namespace KalganBridge.Core.Config;

/// <summary>Complete user configuration, persisted as JSON.</summary>
public sealed class BridgeProfile
{
    public string Id { get; set; } = "default";
    public string Name { get; set; } = "Padrão";
    public string Description { get; set; } = "Perfil universal Kalgan G500";
    public List<string> ProcessNames { get; set; } = new();

    public WheelModel TargetWheel { get; set; } = WheelModel.LogitechG29;
    public OutputBackendKind OutputBackend { get; set; } = OutputBackendKind.ViGEmXbox360;
    public UsbHidMode UsbHidMode { get; set; } = UsbHidMode.StandardHidPid;
    public ShifterOutputMode ShifterMode { get; set; } = ShifterOutputMode.AutoByModel;
    public TransmissionInputMode TransmissionMode { get; set; } = TransmissionInputMode.Both;
    public bool PassThroughUnmappedButtons { get; set; } = true;
    public List<KeyButtonBinding> KeyBindings { get; set; } = new();
    public uint VJoyDeviceId { get; set; } = 1;
    public bool AutoAttachUsbIp { get; set; } = true;
    public bool HidHideEnabled { get; set; }

    /// <summary>When false (default), avoids spawning a duplicate ghost Xbox 360 pad alongside G29/vJoy.</summary>
    public bool EnableCompanionXboxFallback { get; set; }

    /// <summary>Automatically applies HidHide cloak for the physical wheel when this profile connects.</summary>
    public bool AutoCloakHidHide { get; set; }

    public DeviceSelector Device { get; set; } = new();
    public SteeringSettings Steering { get; set; } = new();
    public PedalSettings Throttle { get; set; } = new() { Axis = new PedalAxisBinding { Axis = AxisId.Z, Released = 0, Pressed = RawInputState.AxisMax } };
    public PedalSettings Brake { get; set; } = new() { Axis = new PedalAxisBinding { Axis = AxisId.RotationZ, Released = 0, Pressed = RawInputState.AxisMax } };
    public ClutchSettings Clutch { get; set; } = new() { Axis = new PedalAxisBinding { Axis = AxisId.Slider0, Released = 0, Pressed = RawInputState.AxisMax } };
    public PaddleSettings Paddles { get; set; } = new();
    public HShifterSettings HShifter { get; set; } = new();
    public List<ButtonBinding> Buttons { get; set; } = new();
    public List<WheelButtonBinding> LogicalButtons { get; set; } = new();
    public DpadSettings Dpad { get; set; } = new();
    public EffectsSettings Effects { get; set; } = new();
    public AppSettings App { get; set; } = new();
}

public sealed class DeviceSelector
{
    /// <summary>Specific DirectInput instance GUID when user picks one of multiple attached devices.</summary>
    public Guid? InstanceGuid { get; set; }

    /// <summary>DirectInput product GUID (stable across USB ports).</summary>
    public Guid? ProductGuid { get; set; }
    public string? InstanceName { get; set; }
    public ushort? VendorId { get; set; }
    public ushort? ProductId { get; set; }
}

/// <summary>Steering axis calibration: raw values at full left, center and full right.</summary>
public sealed class SteeringAxisBinding
{
    public AxisId Axis { get; set; } = AxisId.X;
    public int Left { get; set; }
    public int Center { get; set; } = RawInputState.AxisMax / 2;
    public int Right { get; set; } = RawInputState.AxisMax;
}

public sealed class SteeringSettings
{
    public SteeringAxisBinding Axis { get; set; } = new();

    /// <summary>Physical lock-to-lock rotation of the wheel, in degrees.</summary>
    public double WheelRotationDegrees { get; set; } = 1080;

    /// <summary>Lock-to-lock rotation that maps to full virtual deflection.</summary>
    public double EffectiveAngleDegrees { get; set; } = 270;

    /// <summary>Applies progressive spring resistance beyond EffectiveAngleDegrees on a multi-turn wheel.</summary>
    public bool SoftLockEnabled { get; set; } = true;

    /// <summary>End-stop stiffness profile enforced by FFB at EffectiveAngleDegrees.</summary>
    public RotationLockMode LockMode { get; set; } = RotationLockMode.Hard;

    /// <summary>When enabled, allows games sending Logitech 0xF8 0x81 range commands to override EffectiveAngleDegrees.</summary>
    public bool AutoRangeFromGame { get; set; } = false;

    /// <summary>Fraction (0..1) around center that outputs zero.</summary>
    public double CenterDeadzone { get; set; } = 0.0;

    /// <summary>Fraction (0..1) added to non-zero output to defeat the game's stick deadzone.</summary>
    public double AntiDeadzone { get; set; } = 0.0;

    /// <summary>Response exponent: 1 = linear, &gt;1 = softer around center.</summary>
    public double CurveExponent { get; set; } = 1.0;

    public bool Invert { get; set; }
}

/// <summary>Pedal calibration: raw values when released and fully pressed.</summary>
public sealed class PedalAxisBinding
{
    public AxisId Axis { get; set; }
    public int Released { get; set; } = RawInputState.AxisMax;
    public int Pressed { get; set; }
}

public class PedalSettings
{
    public bool Enabled { get; set; } = true;
    public PedalAxisBinding Axis { get; set; } = new();
    public double LowerDeadzone { get; set; } = 0.0;
    public double UpperDeadzone { get; set; } = 0.0;

    /// <summary>Response exponent: 1.0 = linear, &gt;1.0 = progressive brake feel.</summary>
    public double CurveExponent { get; set; } = 1.0;
}

public sealed class ClutchSettings : PedalSettings
{
    public ClutchSettings()
    {
        Enabled = false;
        Axis = new PedalAxisBinding { Axis = AxisId.Slider0 };
    }

    /// <summary>Pedal travel (0..1) above which the clutch button is pressed.</summary>
    public double PressThreshold { get; set; } = 0.5;

    /// <summary>Hysteresis to avoid chatter around the threshold.</summary>
    public double Hysteresis { get; set; } = 0.05;
}

public sealed class PaddleSettings
{
    public int ShiftUpButton { get; set; } = -1;
    public int ShiftDownButton { get; set; } = -1;

    /// <summary>Holds virtual clutch briefly around paddle shifts so games set to Manual+Clutch accept them.</summary>
    public bool AutoClutchOnPaddles { get; set; } = false;
}

public sealed class GearBinding
{
    /// <summary>Gear number: 0 = reverse, 1..N = forward gears.</summary>
    public int Gear { get; set; }
    public int Button { get; set; } = -1;
}

public sealed class HShifterSettings
{
    public bool Enabled { get; set; }
    public List<GearBinding> Gears { get; set; } = new();
    public int PulseMs { get; set; } = 28;
    public int GapMs { get; set; } = 22;
    public bool AutoClutch { get; set; } = true;
    public int AutoClutchLeadMs { get; set; } = 15;
    public int ResyncButton { get; set; } = -1;

    /// <summary>Highest forward gear; resync sends this many + 1 downshifts.</summary>
    public int MaxGear { get; set; } = 7;
}

public sealed class ButtonBinding
{
    public int PhysicalButton { get; set; }
    public XboxButtons Target { get; set; }
}

public sealed class WheelButtonBinding
{
    public int PhysicalButton { get; set; }
    public WheelLogicalButtons Target { get; set; }
}

/// <summary>Optional keyboard macro triggered by a physical wheel/shifter button.</summary>
public sealed class KeyButtonBinding
{
    public int PhysicalButton { get; set; }
    public ushort VirtualKey { get; set; }
    public string Label { get; set; } = string.Empty;
}

public sealed class DpadSettings
{
    public bool PovToDpad { get; set; } = true;
    public int PovIndex { get; set; }
}

public sealed class EffectsSettings
{
    public bool RumbleEnabled { get; set; } = true;
    public double RumbleGain { get; set; } = 0.6;
    public bool SpringEnabled { get; set; } = true;
    public double SpringStrength { get; set; } = 0.3;

    /// <summary>Master gain (0..1) applied to DirectInput / Logitech FFB translation.</summary>
    public double MasterFfbGain { get; set; } = 0.85;
    public double ConstantGain { get; set; } = 1.0;
    public double DamperGain { get; set; } = 0.5;
    public double FrictionGain { get; set; } = 0.4;
    public double SoftLockStrength { get; set; } = 1.0;

    /// <summary>Minimum force boost (0..0.25) applied to small non-zero FFB torques to eliminate gear deadzone.</summary>
    public double MinForceBoost { get; set; } = 0.0;

    /// <summary>Inverts ConstantForce polarity (needed by Kalkan G500 H-bridge; false for standard wheels).</summary>
    public bool InvertFfb { get; set; } = true;
}

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimized { get; set; } = true;
    public bool AutoSwitchByGame { get; set; } = true;
}

/// <summary>
/// Physical wheel rig calibration snapshot shared across game profiles so switching games
/// never wipes out the user's calibrated steering, pedals, paddles, and H-shifter bindings.
/// Multiple physical wheels can be saved and switched in one click.
/// </summary>
public sealed class PhysicalRigCalibration
{
    public string Id { get; set; } = "kalkan-g500";
    public string Name { get; set; } = "Kalkan G500 (Padrão)";
    public DateTime? UpdatedAtUtc { get; set; }
    public DeviceSelector Device { get; set; } = new();
    public double PhysicalRotationDegrees { get; set; } = 1080;
    public bool InvertFfb { get; set; } = true;
    public SteeringAxisBinding SteeringAxis { get; set; } = new();
    public PedalAxisBinding ThrottleAxis { get; set; } = new() { Axis = AxisId.Z, Released = 0, Pressed = RawInputState.AxisMax };
    public PedalAxisBinding BrakeAxis { get; set; } = new() { Axis = AxisId.RotationZ, Released = 0, Pressed = RawInputState.AxisMax };
    public PedalAxisBinding ClutchAxis { get; set; } = new() { Axis = AxisId.Slider0, Released = 0, Pressed = RawInputState.AxisMax };
    public bool ClutchEnabled { get; set; }
    public PaddleSettings Paddles { get; set; } = new();
    public HShifterSettings HShifter { get; set; } = new();
    public List<ButtonBinding> Buttons { get; set; } = new();
    public List<WheelButtonBinding> LogicalButtons { get; set; } = new();
    public List<KeyButtonBinding> KeyBindings { get; set; } = new();
    public DpadSettings Dpad { get; set; } = new();

    public PhysicalRigCalibration Clone()
    {
        var copy = ProfileSerializer.DeserializeWorkspace(
            ProfileSerializer.SerializeWorkspace(new WorkspaceConfig
            {
                Rig = this,
                SavedRigs = new List<PhysicalRigCalibration> { this },
            }));
        return copy.Rig;
    }

    public static PhysicalRigCalibration FromProfile(BridgeProfile p, string? id = null, string? name = null)
    {
        var clone = ProfileSerializer.Clone(p);
        return new PhysicalRigCalibration
        {
            Id = string.IsNullOrWhiteSpace(id) ? "kalkan-g500" : id,
            Name = string.IsNullOrWhiteSpace(name)
                ? (string.IsNullOrWhiteSpace(clone.Device.InstanceName) ? "Kalkan G500 (Padrão)" : clone.Device.InstanceName)
                : name,
            UpdatedAtUtc = DateTime.UtcNow,
            Device = clone.Device,
            PhysicalRotationDegrees = clone.Steering.WheelRotationDegrees,
            InvertFfb = clone.Effects.InvertFfb,
            SteeringAxis = clone.Steering.Axis,
            ThrottleAxis = clone.Throttle.Axis,
            BrakeAxis = clone.Brake.Axis,
            ClutchAxis = clone.Clutch.Axis,
            ClutchEnabled = clone.Clutch.Enabled,
            Paddles = clone.Paddles,
            HShifter = clone.HShifter,
            Buttons = clone.Buttons,
            LogicalButtons = clone.LogicalButtons,
            KeyBindings = clone.KeyBindings,
            Dpad = clone.Dpad,
        };
    }

    public void ApplyTo(BridgeProfile target)
    {
        var copy = ProfileSerializer.Deserialize(ProfileSerializer.Serialize(new BridgeProfile
        {
            Device = Device,
            Steering = new SteeringSettings { Axis = SteeringAxis, WheelRotationDegrees = PhysicalRotationDegrees },
            Effects = new EffectsSettings { InvertFfb = InvertFfb },
            Throttle = new PedalSettings { Axis = ThrottleAxis },
            Brake = new PedalSettings { Axis = BrakeAxis },
            Clutch = new ClutchSettings { Enabled = ClutchEnabled, Axis = ClutchAxis },
            Paddles = Paddles,
            HShifter = HShifter,
            Buttons = Buttons,
            LogicalButtons = LogicalButtons,
            KeyBindings = KeyBindings,
            Dpad = Dpad,
        }));

        target.Device = copy.Device;
        target.Steering.Axis = copy.Steering.Axis;
        if (PhysicalRotationDegrees >= 90)
            target.Steering.WheelRotationDegrees = PhysicalRotationDegrees;
        target.Effects.InvertFfb = InvertFfb;
        target.Throttle.Axis = copy.Throttle.Axis;
        target.Brake.Axis = copy.Brake.Axis;
        target.Clutch.Axis = copy.Clutch.Axis;
        target.Clutch.Enabled = copy.Clutch.Enabled;
        target.Paddles = copy.Paddles;
        target.HShifter = copy.HShifter;
        target.Buttons = copy.Buttons;
        target.LogicalButtons = copy.LogicalButtons;
        target.KeyBindings = copy.KeyBindings;
        target.Dpad = copy.Dpad;
    }
}
