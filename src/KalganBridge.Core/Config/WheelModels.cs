namespace KalganBridge.Core.Config;

/// <summary>Target controller/wheel identity simulated for games.</summary>
public enum WheelModel
{
    LogitechG29,
    LogitechG923,
    LogitechG920,
    LogitechG27,
    LogitechG25,
    LogitechDrivingForceGT,
    ThrustmasterT300RS,
    ThrustmasterT150,
    ThrustmasterT500RS,
    ThrustmasterTX,
    DirectInputGenericWheel,
    Xbox360,
}

/// <summary>Physical end-stop stiffness mode enforced by Force Feedback at the configured rotation limit.</summary>
public enum RotationLockMode
{
    Off,
    Soft,
    Firm,
    Hard,
}

/// <summary>Selects which physical shifting hardware is sent to the game.</summary>
public enum TransmissionInputMode
{
    Both,
    HShifterOnly,
    PaddlesOnly,
}

/// <summary>Virtual device driver backend used to expose the simulated wheel to Windows/games.</summary>
public enum OutputBackendKind
{
    /// <summary>Virtual Xbox 360 gamepad via ViGEmBus (instant plug-and-play, no wheel PID).</summary>
    ViGEmXbox360,

    /// <summary>Virtual DirectInput FFB wheel via njz3/vJoy 2.2.x.</summary>
    VJoyWheel,

    /// <summary>Virtual USB Logitech wheel via usbip-win2 (real Logitech VID/PID + HID).</summary>
    UsbIpLogitech,
}

/// <summary>HID protocol personality presented by the USB/IP virtual Logitech wheel.</summary>
public enum UsbHidMode
{
    /// <summary>Standard USB HID PID 1.01 FFB descriptor: works with Windows native pid.dll without G Hub/LGS.</summary>
    StandardHidPid,

    /// <summary>Logitech native HID report + 7-byte FFB / 0xF8 extended protocol (for LGS / G Hub).</summary>
    LogitechNative,
}

/// <summary>How H-shifter inputs are emitted to the virtual device.</summary>
public enum ShifterOutputMode
{
    /// <summary>Direct gear buttons for wheel backends, sequential B/X pulses for Xbox 360 / DFGT.</summary>
    AutoByModel,

    /// <summary>Always emit discrete H-shifter gear buttons (1..7 + Reverse).</summary>
    DirectGearButtons,

    /// <summary>Always convert H-shifter gates into sequential Shift Up / Shift Down pulses.</summary>
    SequentialPulses,
}

/// <summary>Hardware identity and capabilities of a simulated wheel model.</summary>
public sealed record WheelModelSpec(
    WheelModel Model,
    string DisplayName,
    string ShortName,
    ushort VendorId,
    ushort ProductId,
    ushort BcdDevice,
    string Manufacturer,
    string ProductString,
    int DefaultRotationDegrees,
    int ButtonCount,
    bool HasClutchPedal,
    bool HasHShifter,
    bool HasRpmLeds,
    bool HasDialAndButtons);

public static class WheelCatalog
{
    private static readonly Dictionary<WheelModel, WheelModelSpec> Specs = new()
    {
        [WheelModel.LogitechG29] = new(
            WheelModel.LogitechG29,
            "Logitech G29 Driving Force (PC/PS3)",
            "G29",
            0x046D,
            0xC24F,
            0x8900,
            "Logitech",
            "G29 Driving Force Racing Wheel",
            900,
            25,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: true,
            HasDialAndButtons: true),

        [WheelModel.LogitechG923] = new(
            WheelModel.LogitechG923,
            "Logitech G923 Racing Wheel (PC/PS)",
            "G923",
            0x046D,
            0xC266,
            0x8900,
            "Logitech",
            "G923 Racing Wheel for PlayStation 4 and PC",
            900,
            25,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: true,
            HasDialAndButtons: true),

        [WheelModel.LogitechG920] = new(
            WheelModel.LogitechG920,
            "Logitech G920 Driving Force (PC/Xbox)",
            "G920",
            0x046D,
            0xC262,
            0x9600,
            "Logitech",
            "Logitech G920 Driving Force Racing Wheel",
            900,
            21,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: false,
            HasDialAndButtons: false),

        [WheelModel.LogitechG27] = new(
            WheelModel.LogitechG27,
            "Logitech G27 Racing Wheel",
            "G27",
            0x046D,
            0xC29B,
            0x1238,
            "Logitech",
            "Logitech G27 Racing Wheel USB",
            900,
            23,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: true,
            HasDialAndButtons: false),

        [WheelModel.LogitechG25] = new(
            WheelModel.LogitechG25,
            "Logitech G25 Racing Wheel",
            "G25",
            0x046D,
            0xC299,
            0x1222,
            "Logitech",
            "Logitech G25 Racing Wheel USB",
            900,
            19,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: false,
            HasDialAndButtons: false),

        [WheelModel.LogitechDrivingForceGT] = new(
            WheelModel.LogitechDrivingForceGT,
            "Logitech Driving Force GT",
            "DFGT",
            0x046D,
            0xC29A,
            0x1308,
            "Logitech",
            "Logitech Driving Force GT USB",
            900,
            21,
            HasClutchPedal: false,
            HasHShifter: false,
            HasRpmLeds: false,
            HasDialAndButtons: true),

        [WheelModel.ThrustmasterT300RS] = new(
            WheelModel.ThrustmasterT300RS,
            "Thrustmaster T300RS Racing Wheel (1080°)",
            "T300RS",
            0x044F,
            0xB66E,
            0x0200,
            "Thrustmaster",
            "Thrustmaster T300RS Racing Wheel",
            1080,
            24,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: false,
            HasDialAndButtons: false),

        [WheelModel.ThrustmasterT150] = new(
            WheelModel.ThrustmasterT150,
            "Thrustmaster T150 Racing Wheel (1080°)",
            "T150",
            0x044F,
            0xB677,
            0x0200,
            "Thrustmaster",
            "Thrustmaster T150 Racing Wheel",
            1080,
            24,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: false,
            HasDialAndButtons: false),

        [WheelModel.ThrustmasterT500RS] = new(
            WheelModel.ThrustmasterT500RS,
            "Thrustmaster T500RS Racing Wheel (1080°)",
            "T500RS",
            0x044F,
            0xB65E,
            0x0200,
            "Thrustmaster",
            "Thrustmaster T500RS Racing Wheel",
            1080,
            24,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: false,
            HasDialAndButtons: false),

        [WheelModel.ThrustmasterTX] = new(
            WheelModel.ThrustmasterTX,
            "Thrustmaster TX Racing Wheel (900°)",
            "TX",
            0x044F,
            0xB669,
            0x0200,
            "Thrustmaster",
            "Thrustmaster TX Racing Wheel",
            900,
            24,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: false,
            HasDialAndButtons: false),

        [WheelModel.DirectInputGenericWheel] = new(
            WheelModel.DirectInputGenericWheel,
            "Volante Universal DirectInput (vJoy 32 Botões + FFB)",
            "vJoy 32B",
            0x1234,
            0xBEAD,
            0x0221,
            "vJoy",
            "Volante Universal DirectInput (vJoy 32 Botões + FFB)",
            1080,
            32,
            HasClutchPedal: true,
            HasHShifter: true,
            HasRpmLeds: false,
            HasDialAndButtons: false),

        [WheelModel.Xbox360] = new(
            WheelModel.Xbox360,
            "Controle Xbox 360 (ViGEmBus Universal)",
            "Xbox 360",
            0x045E,
            0x028E,
            0x0114,
            "Microsoft",
            "Controller (XBOX 360 For Windows)",
            270,
            15,
            HasClutchPedal: false,
            HasHShifter: false,
            HasRpmLeds: false,
            HasDialAndButtons: false),
    };

    public static WheelModelSpec Get(WheelModel model) => Specs[model];

    public static IReadOnlyList<WheelModelSpec> All => Specs.Values.ToList();

    public static OutputBackendKind RecommendedBackend(WheelModel model) => model switch
    {
        WheelModel.Xbox360 => OutputBackendKind.ViGEmXbox360,
        WheelModel.DirectInputGenericWheel => OutputBackendKind.VJoyWheel,
        _ => OutputBackendKind.UsbIpLogitech,
    };

    public static bool IsThrustmaster(WheelModel model) =>
        model is WheelModel.ThrustmasterT300RS
            or WheelModel.ThrustmasterT150
            or WheelModel.ThrustmasterT500RS
            or WheelModel.ThrustmasterTX;

    public static bool IsUsbWheel(WheelModel model) =>
        model is not WheelModel.Xbox360 and not WheelModel.DirectInputGenericWheel;
}
