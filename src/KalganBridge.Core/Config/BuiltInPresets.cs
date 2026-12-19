using KalganBridge.Core.Input;
using KalganBridge.Core.Output;

namespace KalganBridge.Core.Config;

/// <summary>
/// Built-in factory hardware calibration for the Kalkan G500 (VID 11FF / PID 2355)
/// plus ready-to-play game and simulated Logitech wheel presets.
/// </summary>
public static class BuiltInPresets
{
    public static PhysicalRigCalibration CreateKalkanG500DefaultRig() => new()
    {
        Id = "kalkan-g500",
        Name = "Kalkan G500 (Modo PC/FFB 11FF:2355 • 1080°)",
        Device = new DeviceSelector { InstanceName = "KalkanG500", VendorId = 0x11FF, ProductId = 0x2355 },
        PhysicalRotationDegrees = 1080,
        InvertFfb = true,
        SteeringAxis = new SteeringAxisBinding { Axis = AxisId.X, Left = 0, Center = 32768, Right = 65535 },
        ThrottleAxis = new PedalAxisBinding { Axis = AxisId.Z, Released = 0, Pressed = 65535 },
        BrakeAxis = new PedalAxisBinding { Axis = AxisId.RotationZ, Released = 0, Pressed = 65535 },
        ClutchAxis = new PedalAxisBinding { Axis = AxisId.Slider0, Released = 0, Pressed = 65535 },
        ClutchEnabled = true,
        Paddles = new PaddleSettings { ShiftUpButton = 5, ShiftDownButton = 4 },
        HShifter = new HShifterSettings
        {
            Enabled = true,
            AutoClutch = true,
            PulseMs = 28,
            GapMs = 22,
            AutoClutchLeadMs = 15,
            MaxGear = 6,
            ResyncButton = -1,
            Gears = new List<GearBinding>
            {
                new() { Gear = 1, Button = 16 },
                new() { Gear = 2, Button = 17 },
                new() { Gear = 3, Button = 18 },
                new() { Gear = 4, Button = 19 },
                new() { Gear = 5, Button = 20 },
                new() { Gear = 6, Button = 21 },
                new() { Gear = 0, Button = 22 },
            },
        },
        Buttons = new List<ButtonBinding>
        {
            new() { PhysicalButton = 0, Target = XboxButtons.A },
            new() { PhysicalButton = 1, Target = XboxButtons.B },
            new() { PhysicalButton = 2, Target = XboxButtons.X },
            new() { PhysicalButton = 3, Target = XboxButtons.Y },
            new() { PhysicalButton = 6, Target = XboxButtons.LeftShoulder },
            new() { PhysicalButton = 7, Target = XboxButtons.RightShoulder },
            new() { PhysicalButton = 8, Target = XboxButtons.Back },
            new() { PhysicalButton = 9, Target = XboxButtons.Start },
            new() { PhysicalButton = 10, Target = XboxButtons.LeftThumb },
            new() { PhysicalButton = 11, Target = XboxButtons.RightThumb },
        },
        LogicalButtons = new List<WheelButtonBinding>
        {
            new() { PhysicalButton = 0, Target = WheelLogicalButtons.Primary },
            new() { PhysicalButton = 1, Target = WheelLogicalButtons.Secondary },
            new() { PhysicalButton = 2, Target = WheelLogicalButtons.Tertiary },
            new() { PhysicalButton = 3, Target = WheelLogicalButtons.Quaternary },
            new() { PhysicalButton = 4, Target = WheelLogicalButtons.LeftPaddle },
            new() { PhysicalButton = 5, Target = WheelLogicalButtons.RightPaddle },
            new() { PhysicalButton = 6, Target = WheelLogicalButtons.L2 },
            new() { PhysicalButton = 7, Target = WheelLogicalButtons.R2 },
            new() { PhysicalButton = 8, Target = WheelLogicalButtons.Back },
            new() { PhysicalButton = 9, Target = WheelLogicalButtons.Start },
            new() { PhysicalButton = 10, Target = WheelLogicalButtons.L3 },
            new() { PhysicalButton = 11, Target = WheelLogicalButtons.R3 },
            new() { PhysicalButton = 12, Target = WheelLogicalButtons.Plus },
            new() { PhysicalButton = 13, Target = WheelLogicalButtons.Minus },
            new() { PhysicalButton = 14, Target = WheelLogicalButtons.Enter },
            new() { PhysicalButton = 15, Target = WheelLogicalButtons.ShifterExtra2 },
            new() { PhysicalButton = 23, Target = WheelLogicalButtons.ShifterExtra1 },
        },
        Dpad = new DpadSettings { PovToDpad = true, PovIndex = 0 },
    };

    /// <summary>
    /// Built-in physical hardware rig templates so any PC steering wheel
    /// (Kalkan G500, Logitech, Thrustmaster, PXN, Multilaser/Warrior/Hori, or generic USB) can start immediately.
    /// </summary>
    public static List<PhysicalRigCalibration> CreateRigTemplates()
    {
        static List<ButtonBinding> StandardXboxButtons() => new()
        {
            new() { PhysicalButton = 0, Target = XboxButtons.A },
            new() { PhysicalButton = 1, Target = XboxButtons.B },
            new() { PhysicalButton = 2, Target = XboxButtons.X },
            new() { PhysicalButton = 3, Target = XboxButtons.Y },
            new() { PhysicalButton = 6, Target = XboxButtons.LeftShoulder },
            new() { PhysicalButton = 7, Target = XboxButtons.RightShoulder },
            new() { PhysicalButton = 8, Target = XboxButtons.Back },
            new() { PhysicalButton = 9, Target = XboxButtons.Start },
            new() { PhysicalButton = 10, Target = XboxButtons.LeftThumb },
            new() { PhysicalButton = 11, Target = XboxButtons.RightThumb },
        };

        static List<WheelButtonBinding> StandardLogicalButtons() => new()
        {
            new() { PhysicalButton = 0, Target = WheelLogicalButtons.Primary },
            new() { PhysicalButton = 1, Target = WheelLogicalButtons.Secondary },
            new() { PhysicalButton = 2, Target = WheelLogicalButtons.Tertiary },
            new() { PhysicalButton = 3, Target = WheelLogicalButtons.Quaternary },
            new() { PhysicalButton = 4, Target = WheelLogicalButtons.LeftPaddle },
            new() { PhysicalButton = 5, Target = WheelLogicalButtons.RightPaddle },
            new() { PhysicalButton = 6, Target = WheelLogicalButtons.L2 },
            new() { PhysicalButton = 7, Target = WheelLogicalButtons.R2 },
            new() { PhysicalButton = 8, Target = WheelLogicalButtons.Back },
            new() { PhysicalButton = 9, Target = WheelLogicalButtons.Start },
            new() { PhysicalButton = 10, Target = WheelLogicalButtons.L3 },
            new() { PhysicalButton = 11, Target = WheelLogicalButtons.R3 },
        };

        return new List<PhysicalRigCalibration>
        {
            CreateKalkanG500DefaultRig(),
            new PhysicalRigCalibration
            {
                Id = "logitech-wheel",
                Name = "Logitech (G29 / G920 / G923 / G27 / G25 / DFGT / MOMO)",
                Device = new DeviceSelector(),
                PhysicalRotationDegrees = 900,
                InvertFfb = false,
                SteeringAxis = new SteeringAxisBinding { Axis = AxisId.X, Left = 0, Center = 32768, Right = 65535 },
                ThrottleAxis = new PedalAxisBinding { Axis = AxisId.Y, Released = 65535, Pressed = 0 },
                BrakeAxis = new PedalAxisBinding { Axis = AxisId.RotationZ, Released = 65535, Pressed = 0 },
                ClutchAxis = new PedalAxisBinding { Axis = AxisId.Slider0, Released = 65535, Pressed = 0 },
                ClutchEnabled = true,
                Paddles = new PaddleSettings { ShiftUpButton = 4, ShiftDownButton = 5 },
                HShifter = new HShifterSettings { Enabled = false },
                Buttons = StandardXboxButtons(),
                LogicalButtons = new List<WheelButtonBinding>
                {
                    new() { PhysicalButton = 0, Target = WheelLogicalButtons.Primary },
                    new() { PhysicalButton = 1, Target = WheelLogicalButtons.Tertiary },
                    new() { PhysicalButton = 2, Target = WheelLogicalButtons.Secondary },
                    new() { PhysicalButton = 3, Target = WheelLogicalButtons.Quaternary },
                    new() { PhysicalButton = 4, Target = WheelLogicalButtons.RightPaddle },
                    new() { PhysicalButton = 5, Target = WheelLogicalButtons.LeftPaddle },
                    new() { PhysicalButton = 6, Target = WheelLogicalButtons.R2 },
                    new() { PhysicalButton = 7, Target = WheelLogicalButtons.L2 },
                    new() { PhysicalButton = 8, Target = WheelLogicalButtons.Back },
                    new() { PhysicalButton = 9, Target = WheelLogicalButtons.Start },
                    new() { PhysicalButton = 10, Target = WheelLogicalButtons.R3 },
                    new() { PhysicalButton = 11, Target = WheelLogicalButtons.L3 },
                },
                Dpad = new DpadSettings { PovToDpad = true, PovIndex = 0 },
            },
            new PhysicalRigCalibration
            {
                Id = "thrustmaster-wheel",
                Name = "Thrustmaster (T150 / T300 / TMX / TX / T248 / T80)",
                Device = new DeviceSelector(),
                PhysicalRotationDegrees = 900,
                InvertFfb = false,
                SteeringAxis = new SteeringAxisBinding { Axis = AxisId.X, Left = 0, Center = 32768, Right = 65535 },
                ThrottleAxis = new PedalAxisBinding { Axis = AxisId.RotationZ, Released = 65535, Pressed = 0 },
                BrakeAxis = new PedalAxisBinding { Axis = AxisId.Y, Released = 65535, Pressed = 0 },
                ClutchAxis = new PedalAxisBinding { Axis = AxisId.Slider0, Released = 65535, Pressed = 0 },
                ClutchEnabled = true,
                Paddles = new PaddleSettings { ShiftUpButton = 1, ShiftDownButton = 0 },
                HShifter = new HShifterSettings { Enabled = false },
                Buttons = StandardXboxButtons(),
                LogicalButtons = StandardLogicalButtons(),
                Dpad = new DpadSettings { PovToDpad = true, PovIndex = 0 },
            },
            new PhysicalRigCalibration
            {
                Id = "pxn-wheel",
                Name = "PXN (V9 / V99 / V10 / V3)",
                Device = new DeviceSelector(),
                PhysicalRotationDegrees = 900,
                InvertFfb = false,
                SteeringAxis = new SteeringAxisBinding { Axis = AxisId.X, Left = 0, Center = 32768, Right = 65535 },
                ThrottleAxis = new PedalAxisBinding { Axis = AxisId.Z, Released = 0, Pressed = 65535 },
                BrakeAxis = new PedalAxisBinding { Axis = AxisId.RotationZ, Released = 0, Pressed = 65535 },
                ClutchAxis = new PedalAxisBinding { Axis = AxisId.Slider0, Released = 0, Pressed = 65535 },
                ClutchEnabled = true,
                Paddles = new PaddleSettings { ShiftUpButton = 5, ShiftDownButton = 4 },
                HShifter = new HShifterSettings { Enabled = false },
                Buttons = StandardXboxButtons(),
                LogicalButtons = StandardLogicalButtons(),
                Dpad = new DpadSettings { PovToDpad = true, PovIndex = 0 },
            },
            new PhysicalRigCalibration
            {
                Id = "generic-separate",
                Name = "Volante USB Genérico (Pedais Separados Invertidos 65535→0)",
                Device = new DeviceSelector(),
                PhysicalRotationDegrees = 900,
                InvertFfb = false,
                SteeringAxis = new SteeringAxisBinding { Axis = AxisId.X, Left = 0, Center = 32768, Right = 65535 },
                ThrottleAxis = new PedalAxisBinding { Axis = AxisId.Y, Released = 65535, Pressed = 0 },
                BrakeAxis = new PedalAxisBinding { Axis = AxisId.RotationZ, Released = 65535, Pressed = 0 },
                ClutchAxis = new PedalAxisBinding { Axis = AxisId.Slider0, Released = 65535, Pressed = 0 },
                ClutchEnabled = false,
                Paddles = new PaddleSettings { ShiftUpButton = 5, ShiftDownButton = 4 },
                HShifter = new HShifterSettings { Enabled = false },
                Buttons = StandardXboxButtons(),
                LogicalButtons = StandardLogicalButtons(),
                Dpad = new DpadSettings { PovToDpad = true, PovIndex = 0 },
            },
            new PhysicalRigCalibration
            {
                Id = "generic-separate-normal",
                Name = "Volante USB Genérico (Pedais Separados Normais 0→65535)",
                Device = new DeviceSelector(),
                PhysicalRotationDegrees = 900,
                InvertFfb = false,
                SteeringAxis = new SteeringAxisBinding { Axis = AxisId.X, Left = 0, Center = 32768, Right = 65535 },
                ThrottleAxis = new PedalAxisBinding { Axis = AxisId.Z, Released = 0, Pressed = 65535 },
                BrakeAxis = new PedalAxisBinding { Axis = AxisId.RotationZ, Released = 0, Pressed = 65535 },
                ClutchAxis = new PedalAxisBinding { Axis = AxisId.Slider0, Released = 0, Pressed = 65535 },
                ClutchEnabled = false,
                Paddles = new PaddleSettings { ShiftUpButton = 5, ShiftDownButton = 4 },
                HShifter = new HShifterSettings { Enabled = false },
                Buttons = StandardXboxButtons(),
                LogicalButtons = StandardLogicalButtons(),
                Dpad = new DpadSettings { PovToDpad = true, PovIndex = 0 },
            },
            new PhysicalRigCalibration
            {
                Id = "generic-combined",
                Name = "Volante Genérico / Multilaser / Warrior / Hori (Pedais Combinados Eixo Y, 270°)",
                Device = new DeviceSelector(),
                PhysicalRotationDegrees = 270,
                InvertFfb = false,
                SteeringAxis = new SteeringAxisBinding { Axis = AxisId.X, Left = 0, Center = 32768, Right = 65535 },
                ThrottleAxis = new PedalAxisBinding { Axis = AxisId.Y, Released = 32768, Pressed = 0 },
                BrakeAxis = new PedalAxisBinding { Axis = AxisId.Y, Released = 32768, Pressed = 65535 },
                ClutchAxis = new PedalAxisBinding { Axis = AxisId.Slider0, Released = 65535, Pressed = 0 },
                ClutchEnabled = false,
                Paddles = new PaddleSettings { ShiftUpButton = 5, ShiftDownButton = 4 },
                HShifter = new HShifterSettings { Enabled = false },
                Buttons = StandardXboxButtons(),
                LogicalButtons = StandardLogicalButtons(),
                Dpad = new DpadSettings { PovToDpad = true, PovIndex = 0 },
            },
        };
    }

    public static string SelectTemplateIdForDevice(ushort vid, ushort pid, string? instanceName)
    {
        string name = instanceName ?? string.Empty;
        if ((vid == 0x11FF && pid is 0x2355 or 0xF201)
            || name.Contains("Kalkan", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Kalgan", StringComparison.OrdinalIgnoreCase))
        {
            return "kalkan-g500";
        }

        if (vid == 0x046D
            || ContainsAny(name, "Logitech", "G29", "G27", "G25", "G920", "G923", "Driving Force", "MOMO"))
        {
            return "logitech-wheel";
        }

        if (vid == 0x044F
            || ContainsAny(name, "Thrustmaster", "T150", "T300", "T248", "TMX", "T80", "T500"))
        {
            return "thrustmaster-wheel";
        }

        if (vid == 0x11FF || name.Contains("PXN", StringComparison.OrdinalIgnoreCase))
            return "pxn-wheel";

        if (vid == 0x0F0D
            || ContainsAny(name, "Multilaser", "Warrior", "Knup", "Dazz", "Hori", "JS087", "JS090"))
        {
            return "generic-combined";
        }

        return "generic-separate";
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));

    public static List<BridgeProfile> CreateDefaultCatalog(PhysicalRigCalibration? rig = null)
    {
        var r = rig ?? CreateKalkanG500DefaultRig();
        double physRot = r.PhysicalRotationDegrees >= 90 ? r.PhysicalRotationDegrees : 1080;
        var list = new List<BridgeProfile>
        {
            Make("xbox-universal", "Controle Xbox 360 Universal — Plug & Play (ViGEm)",
                "Modo Plug & Play imediato via ViGEmBus (045E:028E). Converte qualquer volante + câmbio H em controle Xbox 360 com 270°, anti-deadzone 12% e FFB por rumble.",
                WheelModel.Xbox360, OutputBackendKind.ViGEmXbox360, ShifterOutputMode.SequentialPulses,
                physRot, 270, 0.12, 1.0, Array.Empty<string>(), r),

            Make("g29-universal", "Emulador Logitech G29 — 0 Deadzone & Câmbio H Fluido (USB/IP)",
                "Simula um Logitech G29 genuíno (046D:C24F) 1:1 com 900°, 0% deadzone, câmbio H direto (1..6+Ré), botões extras do câmbio e Force Feedback real.",
                WheelModel.LogitechG29, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, Array.Empty<string>(), r),

            Make("g920-universal", "Logitech G920 — 900° FFB (USB/IP)",
                "Simula um Logitech G920 (046D:C262) 1:1 com 900°, embreagem, câmbio H direto e Force Feedback real.",
                WheelModel.LogitechG920, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, Array.Empty<string>(), r),

            Make("t300-universal", "Thrustmaster T300RS — 1080° FFB Universal (USB/IP)",
                "Simula um Thrustmaster T300RS (044F:B66E) com 1080° completos, HID PID nativo do Windows e Force Feedback completo.",
                WheelModel.ThrustmasterT300RS, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 1080, 0.0, 1.0, Array.Empty<string>(), r),

            Make("t150-universal", "Thrustmaster T150 — 1080° FFB (USB/IP)",
                "Simula um Thrustmaster T150 (044F:B677) com 1080° completos, HID PID nativo do Windows e Force Feedback completo.",
                WheelModel.ThrustmasterT150, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 1080, 0.0, 1.0, Array.Empty<string>(), r),

            Make("vjoy-universal", "Volante DirectInput Universal — vJoy 32 Botões + FFB",
                "Volante virtual DirectInput (vJoy 2.2.x) com 32 botões, câmbio H direto e 12 efeitos de Force Feedback.",
                WheelModel.DirectInputGenericWheel, OutputBackendKind.VJoyWheel, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, Array.Empty<string>(), r),

            Make("fh3-xbox", "Forza Horizon 3 — Zero Deadzone & Câmbio Rápido (ViGEm)",
                "Plug-and-play no FH3 via ViGEmBus com curva 100% linear, anti-deadzone automático (0.14) e trocas de marcha rápidas (28ms).",
                WheelModel.Xbox360, OutputBackendKind.ViGEmXbox360, ShifterOutputMode.SequentialPulses,
                physRot, 270, 0.14, 1.0, new[] { "forza_x64_release_final" }, r),

            Make("fh3-g29", "Forza Horizon 3 — Simular Logitech G29 (USB/IP)",
                "Expõe seu volante como Logitech G29 (046D:C24F) 900° com câmbio H direto, botões extras do câmbio e FFB.",
                WheelModel.LogitechG29, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, new[] { "forza_x64_release_final" }, r),

            Make("fh4-xbox", "Forza Horizon 4 — Zero Deadzone & Câmbio Rápido (ViGEm)",
                "Plug-and-play no FH4 Steam/MS Store com curva 100% linear, anti-deadzone (0.14) e câmbio H rápido (28ms).",
                WheelModel.Xbox360, OutputBackendKind.ViGEmXbox360, ShifterOutputMode.SequentialPulses,
                physRot, 270, 0.14, 1.0, new[] { "ForzaHorizon4" }, r),

            Make("fh4-g29", "Forza Horizon 4 — Simular Logitech G29 (USB/IP)",
                "Expõe seu volante como Logitech G29 (046D:C24F) 900° com embreagem, câmbio H e FFB.",
                WheelModel.LogitechG29, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, new[] { "ForzaHorizon4" }, r),

            Make("fh5-g29", "Forza Horizon 5 / Motorsport — Logitech G29 (USB/IP)",
                "Perfil 900° para FH5 / Forza Motorsport simulando Logitech G29.",
                WheelModel.LogitechG29, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, new[] { "ForzaHorizon5", "forza_gaming.desktop.x64_release_final" }, r),

            Make("ets2-g29", "Euro Truck Simulator 2 / ATS — Logitech G29 (900°)",
                "Rotação real de 900° e câmbio H direto para ETS2 e American Truck Simulator.",
                WheelModel.LogitechG29, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, new[] { "eurotrucks2", "amtrucks" }, r),

            Make("ac-g27", "Assetto Corsa / ACC — Logitech G27 (900°)",
                "Simula Logitech G27 (046D:C29B) com 900°, embreagem e FFB direto 1:1.",
                WheelModel.LogitechG27, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, new[] { "acs", "AssettoCorsa", "AC2-Win64-Shipping" }, r),

            Make("beamng-vjoy", "BeamNG.drive / Sims DirectInput — vJoy FFB (900°)",
                "Saída vJoy DirectInput com FFB completo (Constante, Mola, Damper, Fricção) para sims.",
                WheelModel.DirectInputGenericWheel, OutputBackendKind.VJoyWheel, ShifterOutputMode.DirectGearButtons,
                physRot, 900, 0.0, 1.0, new[] { "BeamNG.drive.x64", "BeamNG.drive" }, r),

            Make("rally-dfgt", "DiRT Rally 2.0 / EA WRC — Driving Force GT (540°)",
                "Simula Logitech Driving Force GT (046D:C29A) com ângulo de rally 540° e trava rígida.",
                WheelModel.LogitechDrivingForceGT, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.SequentialPulses,
                physRot, 540, 0.0, 1.0, new[] { "dirtrally2", "WRC" }, r),

            Make("f1-g25", "F1 22 / 23 / 24 — Logitech G25 (360°)",
                "Simula Logitech G25 (046D:C299) com 360° e troca pelas borboletas.",
                WheelModel.LogitechG25, OutputBackendKind.UsbIpLogitech, ShifterOutputMode.SequentialPulses,
                physRot, 360, 0.0, 1.0, new[] { "F1_22", "F1_23", "F1_24", "F1_2021" }, r),

            Make("nfs-xbox", "Need for Speed / Arcade — Zero Deadzone (ViGEm)",
                "Modo arcade 270° com curva 100% linear e anti-deadzone (0.14) para Need for Speed, The Crew, GTA V, etc.",
                WheelModel.Xbox360, OutputBackendKind.ViGEmXbox360, ShifterOutputMode.SequentialPulses,
                physRot, 270, 0.14, 1.0, new[] { "NeedForSpeedHeat", "NeedForSpeedUnbound", "NeedForSpeedPayback", "TheCrew2" }, r),
        };
        return list;
    }

    private static BridgeProfile Make(
        string id,
        string name,
        string description,
        WheelModel wheel,
        OutputBackendKind backend,
        ShifterOutputMode shifterMode,
        double physicalRotation,
        double effectiveAngle,
        double antiDeadzone,
        double curveExponent,
        string[] processNames,
        PhysicalRigCalibration rig)
    {
        var p = new BridgeProfile
        {
            Id = id,
            Name = name,
            Description = description,
            TargetWheel = wheel,
            OutputBackend = backend,
            UsbHidMode = UsbHidMode.StandardHidPid,
            ShifterMode = shifterMode,
            ProcessNames = processNames.ToList(),
            Steering = new SteeringSettings
            {
                WheelRotationDegrees = physicalRotation,
                EffectiveAngleDegrees = effectiveAngle,
                CenterDeadzone = 0.0,
                AntiDeadzone = antiDeadzone,
                CurveExponent = curveExponent,
                SoftLockEnabled = true,
                LockMode = RotationLockMode.Hard,
            },
            Effects = new EffectsSettings { SoftLockStrength = 1.0, InvertFfb = rig.InvertFfb },
            Throttle = new PedalSettings { LowerDeadzone = 0.0, UpperDeadzone = 0.0 },
            Brake = new PedalSettings { LowerDeadzone = 0.0, UpperDeadzone = 0.0 },
            Clutch = new ClutchSettings { LowerDeadzone = 0.0, UpperDeadzone = 0.0 },
        };
        rig.ApplyTo(p);
        return p;
    }
}
