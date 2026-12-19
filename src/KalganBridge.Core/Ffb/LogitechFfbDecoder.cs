namespace KalganBridge.Core.Ffb;

/// <summary>
/// Decodes Logitech Driving Force / G25 / G27 / G29 7-byte HID FFB and 0xF8 extended command packets
/// into hardware-agnostic <see cref="FfbDeviceState"/> updates.
/// </summary>
public static class LogitechFfbDecoder
{
    public static void ProcessReport(ReadOnlySpan<byte> report, FfbDeviceState state)
    {
        if (report.Length == 0)
            return;

        // Some transports prefix Report ID 0x00; Logitech native 7-byte packets start directly at byte 0.
        ReadOnlySpan<byte> cmd = report.Length >= 8 && report[0] == 0x00 ? report[1..] : report;
        if (cmd.Length < 2)
            return;

        byte header = cmd[0];
        if (header == 0xF8)
        {
            HandleExtendedCommand(cmd, state);
            return;
        }

        // Standard Logitech autocenter shortcuts
        if (header == 0xFE)
        {
            // Enable / configure autocenter spring (classic)
            int strength = cmd.Length > 2 ? Math.Clamp(cmd[2] * 10000 / 255, 0, 10000) : 5000;
            state.SetAutoCenterSpring(strength);
            return;
        }
        if (header == 0xF5 || header == 0xF4)
        {
            // Disable autocenter / default spring off
            state.SetAutoCenterSpring(0);
            return;
        }
        if (header == 0xFA)
        {
            // Set autocenter spring params
            int k = cmd.Length > 3 ? cmd[3] : 0;
            state.SetAutoCenterSpring(Math.Clamp(k * 10000 / 255, 0, 10000));
            return;
        }

        // Slot command: high nibble = slot mask (F0=0x10, F1=0x20, F2=0x40, F3=0x80), low nibble = action
        int slotMask = (header >> 4) & 0x0F;
        int action = header & 0x0F;
        byte forceType = cmd[1];

        for (int slotIdx = 0; slotIdx < 4; slotIdx++)
        {
            if ((slotMask & (1 << slotIdx)) == 0)
                continue;

            int blockIndex = slotIdx + 1;
            switch (action)
            {
                case 0x00: // Download force
                case 0x01: // Download and play
                case 0x0C: // Refresh / update playing force
                    ApplySlotParameters(blockIndex, forceType, cmd, state, play: action != 0x00);
                    break;

                case 0x02: // Play force
                    state.SetSlotPlaying(blockIndex, true);
                    break;

                case 0x03: // Stop force
                    state.SetSlotPlaying(blockIndex, false);
                    break;
            }
        }
    }

    private static void HandleExtendedCommand(ReadOnlySpan<byte> cmd, FfbDeviceState state)
    {
        if (cmd.Length < 2)
            return;

        byte sub = cmd[1];
        switch (sub)
        {
            case 0x81: // Set wheel rotation range (degrees in cmd[2] | (cmd[3] << 8))
                if (cmd.Length >= 4)
                {
                    int range = cmd[2] | (cmd[3] << 8);
                    if (range >= 40 && range <= 1080)
                        state.SetRequestedRange(range);
                }
                break;

            case 0x12: // Set RPM LEDs bitmask (lower 5 bits)
                if (cmd.Length >= 3)
                    state.SetRpmLeds(cmd[2]);
                break;

            case 0x02: // Autocenter off
                state.SetAutoCenterSpring(0);
                break;

            case 0x03: // Autocenter on
                state.SetAutoCenterSpring(4000);
                break;
        }
    }

    private static void ApplySlotParameters(int blockIndex, byte forceType, ReadOnlySpan<byte> cmd, FfbDeviceState state, bool play)
    {
        switch (forceType)
        {
            case 0x00: // Constant force (byte[2] = 0..255, 128 = 0)
                if (cmd.Length >= 3)
                {
                    // Logitech 0..255 where 128 is zero force
                    int mag = (cmd[2] - 128) * 10000 / 127;
                    state.UpdateSlot(blockIndex, s =>
                    {
                        s.Type = FfbEffectType.ConstantForce;
                        s.Magnitude = Math.Clamp(mag, -10000, 10000);
                        s.Gain = 10000;
                        s.DirectionX = 1;
                        s.IsPlaying = play;
                    });
                }
                break;

            case 0x0C: // High-resolution constant force (cmd[2..5] = 4 channels or 16-bit depending on firmware)
                if (cmd.Length >= 3)
                {
                    int raw = cmd[2];
                    int mag = (raw - 128) * 10000 / 127;
                    state.UpdateSlot(blockIndex, s =>
                    {
                        s.Type = FfbEffectType.ConstantForce;
                        s.Magnitude = Math.Clamp(mag, -10000, 10000);
                        s.Gain = 10000;
                        s.DirectionX = 1;
                        s.IsPlaying = play;
                    });
                }
                break;

            case 0x01: // Spring
            case 0x0B: // High-res spring
                if (cmd.Length >= 6)
                {
                    int k1 = (cmd[4] >> 4) & 0x07;
                    int k2 = cmd[4] & 0x07;
                    int clip = cmd.Length >= 7 ? cmd[6] : 255;
                    int coeff = Math.Max(k1, k2) * 10000 / 7 * clip / 255;
                    state.UpdateSlot(blockIndex, s =>
                    {
                        s.Type = FfbEffectType.Spring;
                        s.PositiveCoefficient = coeff;
                        s.NegativeCoefficient = coeff;
                        s.Gain = 10000;
                        s.IsPlaying = play;
                    });
                }
                break;

            case 0x02: // Damper
            case 0x0D: // High-res damper
                if (cmd.Length >= 5)
                {
                    int k1 = cmd[2] & 0x0F;
                    int k2 = cmd[4] & 0x0F;
                    int coeff = Math.Max(k1, k2) * 10000 / 15;
                    state.UpdateSlot(blockIndex, s =>
                    {
                        s.Type = FfbEffectType.Damper;
                        s.PositiveCoefficient = coeff;
                        s.NegativeCoefficient = coeff;
                        s.Gain = 10000;
                        s.IsPlaying = play;
                    });
                }
                break;

            case 0x03: // Auto-center spring
                if (cmd.Length >= 5)
                {
                    int k = Math.Max(cmd[2], cmd[3]) * 10000 / 255;
                    state.SetAutoCenterSpring(k);
                }
                break;

            case 0x06: // Trapezoid / periodic rumble
                if (cmd.Length >= 6)
                {
                    int high = cmd[2];
                    int low = cmd[3];
                    int amp = Math.Abs(high - low) * 10000 / 255;
                    int periodMs = Math.Max(15, (cmd[4] + cmd[5]) * 4);
                    state.UpdateSlot(blockIndex, s =>
                    {
                        s.Type = FfbEffectType.Square;
                        s.Magnitude = Math.Clamp(amp, 0, 10000);
                        s.PeriodMs = periodMs;
                        s.Gain = 10000;
                        s.IsPlaying = play;
                    });
                }
                break;
        }
    }
}
