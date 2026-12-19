using KalganBridge.Core.Config;
using KalganBridge.Core.Output;

namespace KalganBridge.Core.UsbIp;

/// <summary>
/// Encodes a <see cref="WheelOutputState"/> into the exact HID Input Report byte payload
/// matching each Logitech model's button numbers, H-shifter gates, and pedal layout.
/// </summary>
public static class LogitechReportEncoder
{
    public static byte[] Encode(in WheelOutputState w, WheelModel model, UsbHidMode hidMode)
    {
        bool includeReportId = hidMode == UsbHidMode.StandardHidPid;
        int len = includeReportId
            ? HidReportDescriptors.StandardHidPidInputLength
            : HidReportDescriptors.LogitechNativeInputLength;

        var buf = new byte[len];
        int o = 0;
        if (includeReportId)
            buf[o++] = 0x01; // Report ID 1

        // 16-bit Steering (Little-Endian)
        buf[o++] = (byte)(w.SteeringU16 & 0xFF);
        buf[o++] = (byte)(w.SteeringU16 >> 8);

        // 8-bit Pedals (0..255, Logitech standard: 255 = released, 0 = pressed)
        byte throttleByte = (byte)Math.Clamp(Math.Round((1.0 - w.Throttle) * 255.0), 0, 255);
        byte brakeByte = (byte)Math.Clamp(Math.Round((1.0 - w.Brake) * 255.0), 0, 255);
        byte clutchByte = (byte)Math.Clamp(Math.Round((1.0 - w.Clutch) * 255.0), 0, 255);

        if (model is WheelModel.LogitechG29 or WheelModel.LogitechG923)
        {
            // Windows.Gaming.Input (046DC24F00010004) maps G29/G923 axes as:
            // Axis 0 (X) = Wheel, Axis 1 (Y) = Clutch (85 01), Axis 2 (Z) = Throttle (85 02), Axis 3 (Rz) = Brake (85 03)
            buf[o++] = clutchByte;
            buf[o++] = throttleByte;
            buf[o++] = brakeByte;
        }
        else
        {
            // G27 / G25 / DFGT: Axis 1 (Y) = Throttle, Axis 2 (Z) = Brake, Axis 3 (Rz) = Clutch
            buf[o++] = throttleByte;
            buf[o++] = brakeByte;
            buf[o++] = clutchByte;
        }

        byte hat = EncodeHat(w.Pov);
        uint buttons = BuildModelButtonMask(w, model);

        // Byte o: low nibble = hat (0..8), high nibble = buttons 0..3
        buf[o++] = (byte)((hat & 0x0Fu) | ((buttons & 0x0Fu) << 4));
        buf[o++] = (byte)((buttons >> 4) & 0xFF);
        buf[o++] = (byte)((buttons >> 12) & 0xFF);
        buf[o++] = (byte)((buttons >> 20) & 0xFF);

        return buf;
    }

    public static byte EncodeHat(int pov)
    {
        if (pov < 0 || pov > 36000)
            return 8; // Centered (null state)
        return (byte)(Math.Round(pov / 4500.0) % 8);
    }

    public static uint BuildModelButtonMask(in WheelOutputState w, WheelModel model)
    {
        uint mask = 0;
        int maxBits = model == WheelModel.DirectInputGenericWheel ? 32 : 28;
        void Set(int idx, bool on)
        {
            if (on && idx >= 0 && idx < maxBits)
                mask |= 1u << idx;
        }

        switch (model)
        {
            case WheelModel.LogitechG29:
            case WheelModel.LogitechG923:
                Set(0, w.Has(WheelLogicalButtons.Primary));    // Cross
                Set(1, w.Has(WheelLogicalButtons.Tertiary));   // Square
                Set(2, w.Has(WheelLogicalButtons.Secondary));  // Circle
                Set(3, w.Has(WheelLogicalButtons.Quaternary)); // Triangle
                Set(4, w.Has(WheelLogicalButtons.RightPaddle) || (!w.EmitDirectGears && w.ShiftUp));
                Set(5, w.Has(WheelLogicalButtons.LeftPaddle) || (!w.EmitDirectGears && w.ShiftDown));
                Set(6, w.Has(WheelLogicalButtons.R2) || w.Has(WheelLogicalButtons.RightBumper));
                Set(7, w.Has(WheelLogicalButtons.L2) || w.Has(WheelLogicalButtons.LeftBumper));
                Set(8, w.Has(WheelLogicalButtons.Back));       // Share
                Set(9, w.Has(WheelLogicalButtons.Start));      // Options
                Set(10, w.Has(WheelLogicalButtons.R3));
                Set(11, w.Has(WheelLogicalButtons.L3));
                if (w.EmitDirectGears && w.EngagedGear is int g29)
                {
                    if (g29 is >= 1 and <= 6) Set(11 + g29, true); // 12..17 = 1st..6th
                    else if (g29 == 0) Set(18, true);               // 18 = Reverse
                }
                Set(19, w.Has(WheelLogicalButtons.Plus) || w.Has(WheelLogicalButtons.Extra1));
                Set(20, w.Has(WheelLogicalButtons.Minus) || w.Has(WheelLogicalButtons.Extra2));
                // Bits 21/22 (G29 Btn 22/23) are natively bindable in Forza Horizon 3/4/5 and all PC sims.
                Set(21, w.Has(WheelLogicalButtons.DialCw) || w.Has(WheelLogicalButtons.ShifterExtra1) || w.Has(WheelLogicalButtons.Extra3));
                Set(22, w.Has(WheelLogicalButtons.DialCcw) || w.Has(WheelLogicalButtons.ShifterExtra2) || w.Has(WheelLogicalButtons.Extra4));
                Set(23, w.Has(WheelLogicalButtons.Enter));
                Set(24, w.Has(WheelLogicalButtons.Guide));
                Set(25, w.Has(WheelLogicalButtons.Horn));
                break;

            case WheelModel.LogitechG920:
                Set(0, w.Has(WheelLogicalButtons.Primary));    // A
                Set(1, w.Has(WheelLogicalButtons.Secondary));  // B
                Set(2, w.Has(WheelLogicalButtons.Tertiary));   // X
                Set(3, w.Has(WheelLogicalButtons.Quaternary)); // Y
                Set(4, w.Has(WheelLogicalButtons.RightPaddle) || (!w.EmitDirectGears && w.ShiftUp));
                Set(5, w.Has(WheelLogicalButtons.LeftPaddle) || (!w.EmitDirectGears && w.ShiftDown));
                Set(6, w.Has(WheelLogicalButtons.Start));
                Set(7, w.Has(WheelLogicalButtons.Back));
                Set(8, w.Has(WheelLogicalButtons.R3));
                Set(9, w.Has(WheelLogicalButtons.L3));
                Set(10, w.Has(WheelLogicalButtons.Guide));
                Set(11, w.Has(WheelLogicalButtons.R2) || w.Has(WheelLogicalButtons.RightBumper));
                if (w.EmitDirectGears && w.EngagedGear is int g920)
                {
                    if (g920 is >= 1 and <= 6) Set(11 + g920, true); // 12..17 = 1st..6th
                    else if (g920 == 0) Set(18, true);               // 18 = Reverse
                }
                Set(19, w.Has(WheelLogicalButtons.ShifterExtra1) || w.Has(WheelLogicalButtons.Plus) || w.Has(WheelLogicalButtons.Extra1));
                Set(20, w.Has(WheelLogicalButtons.ShifterExtra2) || w.Has(WheelLogicalButtons.Minus) || w.Has(WheelLogicalButtons.Extra2));
                Set(21, w.Has(WheelLogicalButtons.DialCw) || w.Has(WheelLogicalButtons.Extra3));
                Set(22, w.Has(WheelLogicalButtons.DialCcw) || w.Has(WheelLogicalButtons.Extra4));
                Set(23, w.Has(WheelLogicalButtons.Enter) || w.Has(WheelLogicalButtons.L2) || w.Has(WheelLogicalButtons.LeftBumper));
                Set(24, w.Has(WheelLogicalButtons.Horn));
                break;

            case WheelModel.LogitechG27:
                Set(0, w.Has(WheelLogicalButtons.Primary));
                Set(1, w.Has(WheelLogicalButtons.Secondary));
                Set(2, w.Has(WheelLogicalButtons.Tertiary));
                Set(3, w.Has(WheelLogicalButtons.Quaternary));
                Set(4, w.Has(WheelLogicalButtons.RightPaddle) || (!w.EmitDirectGears && w.ShiftUp));
                Set(5, w.Has(WheelLogicalButtons.LeftPaddle) || (!w.EmitDirectGears && w.ShiftDown));
                Set(6, w.Has(WheelLogicalButtons.RightBumper) || w.Has(WheelLogicalButtons.R2));
                Set(7, w.Has(WheelLogicalButtons.LeftBumper) || w.Has(WheelLogicalButtons.L2));
                if (w.EmitDirectGears && w.EngagedGear is int g27)
                {
                    if (g27 is >= 1 and <= 6) Set(7 + g27, true); // 8..13 = 1st..6th
                    else if (g27 == 0) Set(14, true);              // 14 = Reverse
                }
                Set(15, w.Has(WheelLogicalButtons.Start));
                Set(16, w.Has(WheelLogicalButtons.Back));
                Set(17, w.Has(WheelLogicalButtons.L3));
                Set(18, w.Has(WheelLogicalButtons.R3));
                Set(19, w.Has(WheelLogicalButtons.Extra1) || w.Has(WheelLogicalButtons.ShifterExtra1) || w.Has(WheelLogicalButtons.Plus));
                Set(20, w.Has(WheelLogicalButtons.Extra2) || w.Has(WheelLogicalButtons.ShifterExtra2) || w.Has(WheelLogicalButtons.Minus));
                Set(21, w.Has(WheelLogicalButtons.Extra3) || w.Has(WheelLogicalButtons.DialCw) || w.Has(WheelLogicalButtons.Enter));
                Set(22, w.Has(WheelLogicalButtons.Extra4) || w.Has(WheelLogicalButtons.DialCcw) || w.Has(WheelLogicalButtons.Horn));
                Set(23, w.Has(WheelLogicalButtons.Guide));
                break;

            case WheelModel.LogitechG25:
                Set(0, w.Has(WheelLogicalButtons.Primary));
                Set(1, w.Has(WheelLogicalButtons.Secondary));
                Set(2, w.Has(WheelLogicalButtons.Tertiary));
                Set(3, w.Has(WheelLogicalButtons.Quaternary));
                Set(4, w.Has(WheelLogicalButtons.RightPaddle) || (!w.EmitDirectGears && w.ShiftUp));
                Set(5, w.Has(WheelLogicalButtons.LeftPaddle) || (!w.EmitDirectGears && w.ShiftDown));
                Set(6, w.Has(WheelLogicalButtons.RightBumper) || w.Has(WheelLogicalButtons.R2));
                Set(7, w.Has(WheelLogicalButtons.LeftBumper) || w.Has(WheelLogicalButtons.L2));
                if (w.EmitDirectGears && w.EngagedGear is int g25)
                {
                    if (g25 is >= 1 and <= 6) Set(7 + g25, true); // 8..13 = 1st..6th
                    else if (g25 == 0) Set(14, true);              // 14 = Reverse
                }
                Set(15, w.Has(WheelLogicalButtons.Start));
                Set(16, w.Has(WheelLogicalButtons.Back));
                Set(17, w.Has(WheelLogicalButtons.L3));
                Set(18, w.Has(WheelLogicalButtons.R3));
                Set(19, w.Has(WheelLogicalButtons.ShifterExtra1) || w.Has(WheelLogicalButtons.Plus) || w.Has(WheelLogicalButtons.Extra1));
                Set(20, w.Has(WheelLogicalButtons.ShifterExtra2) || w.Has(WheelLogicalButtons.Minus) || w.Has(WheelLogicalButtons.Extra2));
                Set(21, w.Has(WheelLogicalButtons.DialCw) || w.Has(WheelLogicalButtons.Enter) || w.Has(WheelLogicalButtons.Extra3));
                Set(22, w.Has(WheelLogicalButtons.DialCcw) || w.Has(WheelLogicalButtons.Horn) || w.Has(WheelLogicalButtons.Extra4));
                break;

            case WheelModel.LogitechDrivingForceGT:
                Set(0, w.Has(WheelLogicalButtons.Primary));
                Set(1, w.Has(WheelLogicalButtons.Tertiary));
                Set(2, w.Has(WheelLogicalButtons.Secondary));
                Set(3, w.Has(WheelLogicalButtons.Quaternary));
                Set(4, w.Has(WheelLogicalButtons.RightPaddle) || w.ShiftUp);
                Set(5, w.Has(WheelLogicalButtons.LeftPaddle) || w.ShiftDown);
                Set(6, w.Has(WheelLogicalButtons.R2) || w.Has(WheelLogicalButtons.RightBumper));
                Set(7, w.Has(WheelLogicalButtons.L2) || w.Has(WheelLogicalButtons.LeftBumper));
                Set(8, w.Has(WheelLogicalButtons.Back));
                Set(9, w.Has(WheelLogicalButtons.Start));
                Set(10, w.Has(WheelLogicalButtons.R3));
                Set(11, w.Has(WheelLogicalButtons.L3));
                Set(12, w.ShiftUp);
                Set(13, w.ShiftDown);
                Set(14, w.Has(WheelLogicalButtons.Plus));
                Set(15, w.Has(WheelLogicalButtons.Minus));
                Set(16, w.Has(WheelLogicalButtons.DialCw) || w.Has(WheelLogicalButtons.ShifterExtra1));
                Set(17, w.Has(WheelLogicalButtons.DialCcw) || w.Has(WheelLogicalButtons.ShifterExtra2));
                Set(18, w.Has(WheelLogicalButtons.Enter));
                Set(19, w.Has(WheelLogicalButtons.Horn));
                Set(20, w.Has(WheelLogicalButtons.Guide));
                break;

            case WheelModel.ThrustmasterT300RS:
            case WheelModel.ThrustmasterT150:
            case WheelModel.ThrustmasterT500RS:
            case WheelModel.ThrustmasterTX:
                // Thrustmaster PC DirectInput layout: Btn 1 (bit 0) = Left Paddle, Btn 2 (bit 1) = Right Paddle.
                Set(0, w.Has(WheelLogicalButtons.LeftPaddle) || (!w.EmitDirectGears && w.ShiftDown));
                Set(1, w.Has(WheelLogicalButtons.RightPaddle) || (!w.EmitDirectGears && w.ShiftUp));
                Set(2, w.Has(WheelLogicalButtons.Tertiary));
                Set(3, w.Has(WheelLogicalButtons.Secondary));
                Set(4, w.Has(WheelLogicalButtons.Quaternary));
                Set(5, w.Has(WheelLogicalButtons.Primary));
                Set(6, w.Has(WheelLogicalButtons.R2) || w.Has(WheelLogicalButtons.RightBumper));
                Set(7, w.Has(WheelLogicalButtons.L2) || w.Has(WheelLogicalButtons.LeftBumper));
                Set(8, w.Has(WheelLogicalButtons.Back));
                Set(9, w.Has(WheelLogicalButtons.Start));
                Set(10, w.Has(WheelLogicalButtons.L3));
                Set(11, w.Has(WheelLogicalButtons.R3));
                Set(12, w.Has(WheelLogicalButtons.Guide));
                if (w.EmitDirectGears && w.EngagedGear is int gtm)
                {
                    if (gtm is >= 1 and <= 6) Set(12 + gtm, true); // 13..18 = 1st..6th
                    else if (gtm == 0) Set(19, true);              // 19 = Reverse
                }
                Set(20, w.Has(WheelLogicalButtons.ShifterExtra1) || w.Has(WheelLogicalButtons.Plus) || w.Has(WheelLogicalButtons.Extra1));
                Set(21, w.Has(WheelLogicalButtons.ShifterExtra2) || w.Has(WheelLogicalButtons.Minus) || w.Has(WheelLogicalButtons.Extra2));
                Set(22, w.Has(WheelLogicalButtons.DialCw) || w.Has(WheelLogicalButtons.Extra3));
                Set(23, w.Has(WheelLogicalButtons.DialCcw) || w.Has(WheelLogicalButtons.Extra4));
                Set(24, w.Has(WheelLogicalButtons.Enter));
                Set(25, w.Has(WheelLogicalButtons.Horn));
                break;

            case WheelModel.DirectInputGenericWheel:
                Set(0, w.Has(WheelLogicalButtons.Primary));
                Set(1, w.Has(WheelLogicalButtons.Secondary));
                Set(2, w.Has(WheelLogicalButtons.Tertiary));
                Set(3, w.Has(WheelLogicalButtons.Quaternary));
                Set(4, w.Has(WheelLogicalButtons.LeftPaddle) || (!w.EmitDirectGears && w.ShiftDown));
                Set(5, w.Has(WheelLogicalButtons.RightPaddle) || (!w.EmitDirectGears && w.ShiftUp));
                Set(6, w.Has(WheelLogicalButtons.L2) || w.Has(WheelLogicalButtons.LeftBumper));
                Set(7, w.Has(WheelLogicalButtons.R2) || w.Has(WheelLogicalButtons.RightBumper));
                Set(8, w.Has(WheelLogicalButtons.Back));
                Set(9, w.Has(WheelLogicalButtons.Start));
                Set(10, w.Has(WheelLogicalButtons.L3));
                Set(11, w.Has(WheelLogicalButtons.R3));
                if (w.EmitDirectGears && w.EngagedGear is int gv)
                {
                    if (gv is >= 1 and <= 6) Set(11 + gv, true);   // 12..17 = 1st..6th
                    else if (gv == 0) Set(18, true);               // 18 = Reverse
                    else if (gv == 7) Set(19, true);               // 19 = 7th
                }
                Set(20, w.Has(WheelLogicalButtons.ShifterExtra1));
                Set(21, w.Has(WheelLogicalButtons.ShifterExtra2));
                Set(22, w.Has(WheelLogicalButtons.Plus));
                Set(23, w.Has(WheelLogicalButtons.Minus));
                Set(24, w.Has(WheelLogicalButtons.DialCw));
                Set(25, w.Has(WheelLogicalButtons.DialCcw));
                Set(26, w.Has(WheelLogicalButtons.Enter));
                Set(27, w.Has(WheelLogicalButtons.Horn));
                Set(28, w.Has(WheelLogicalButtons.Guide));
                Set(29, w.Has(WheelLogicalButtons.Extra1));
                Set(30, w.Has(WheelLogicalButtons.Extra2));
                Set(31, w.Has(WheelLogicalButtons.Extra3));
                break;
        }

        return mask;
    }

    /// <summary>Returns a concise human-readable label for the virtual button index emitted for a logical action.</summary>
    public static string DescribeVirtualButtonForLogical(WheelLogicalButtons logical, WheelModel model)
    {
        if (model == WheelModel.Xbox360)
            return $"Xbox ({Mapping.UniversalMapper.LogicalToXbox(logical)})";

        var sample = new WheelOutputState { Buttons = logical };
        uint mask = BuildModelButtonMask(sample, model);
        if (mask == 0)
            return "-";

        int bit = System.Numerics.BitOperations.TrailingZeroCount(mask);
        string shortName = WheelCatalog.Get(model).ShortName;
        bool forzaOk = model is WheelModel.LogitechG29 or WheelModel.LogitechG923 && bit is >= 0 and <= 23;
        return forzaOk
            ? $"{shortName} Btn {bit + 1} (Forza OK)"
            : $"{shortName} Btn {bit + 1}";
    }
}
