namespace KalganBridge.Core.Ffb;

/// <summary>
/// Decodes standard USB HID PID 1.01 Force Feedback Output &amp; Feature reports
/// (used by Windows hidusb.sys + pid.dll when running in StandardHidPid mode)
/// and manages the PID Block Load / PID Pool / PID State responses.
/// </summary>
public sealed class HidPidFfbDecoder
{
    public const byte ReportIdSetEffect = 0x01;
    public const byte ReportIdSetEnvelope = 0x02;
    public const byte ReportIdSetCondition = 0x03;
    public const byte ReportIdSetPeriodic = 0x04;
    public const byte ReportIdSetConstantForce = 0x05;
    public const byte ReportIdSetRampForce = 0x06;
    public const byte ReportIdEffectOperation = 0x0A;
    public const byte ReportIdBlockFree = 0x0B;
    public const byte ReportIdDeviceControl = 0x0C;
    public const byte ReportIdDeviceGain = 0x0D;

    // Feature report IDs (Descriptor uses 5/6/7 matching KalkanG500/pid.dll; 1/2/3 also accepted for compatibility)
    public const byte FeatureCreateNewEffect = 0x05;
    public const byte FeaturePidBlockLoad = 0x06;
    public const byte FeaturePidPool = 0x07;

    public const byte LegacyFeatureCreateNewEffect = 0x01;
    public const byte LegacyFeaturePidBlockLoad = 0x02;
    public const byte LegacyFeaturePidPool = 0x03;

    private int _lastAllocatedBlock = 1;
    private byte _lastLoadStatus = 1; // 1 = Success

    public void ProcessOutputReport(ReadOnlySpan<byte> data, FfbDeviceState state)
    {
        if (data.Length < 2)
            return;

        byte reportId = data[0];
        switch (reportId)
        {
            case ReportIdSetEffect when data.Length >= 10:
                // [0]=ID(1), [1]=BlockIdx, [2]=EffectType(1..12), [3..4]=Duration, [5..6]=TrigRepeat,
                // [7..8]=SamplePeriod, [9]=Gain(0..255), [10]=TrigBtn, [11]=Axes/DirEnable,
                // [12]=DirX(u8 0..255), [13]=DirY(u8), [14..15]=TSBlockOffset1, [16..17]=TSBlockOffset2
                {
                    int block = data[1];
                    var type = MapPidEffectType(data[2]);
                    int gain = data[9] * 10000 / 255;
                    int dirX = 1;
                    if (data.Length >= 18)
                    {
                        byte angleByte = data[12];
                        if (angleByte >= 97 && angleByte <= 224)
                            dirX = -1;
                    }
                    else if (data.Length >= 14)
                    {
                        ushort angle = (ushort)(data[12] | (data[13] << 8));
                        if (data[13] == 0 && data[12] >= 97 && data[12] <= 224)
                            dirX = -1;
                        else if (angle >= 13500 && angle <= 31500)
                            dirX = -1;
                    }
                    state.UpdateSlot(block, s =>
                    {
                        if (type != FfbEffectType.None)
                            s.Type = type;
                        s.Gain = gain;
                        s.DirectionX = dirX;
                    });
                }
                break;

            case ReportIdSetCondition when data.Length >= 12:
                // [0]=ID(3), [1]=BlockIdx, [2]=ParamBlockOffset, [3..4]=CPOffset(i16), [5..6]=PosCoeff(i16),
                // [7..8]=NegCoeff(i16), [9..10]=PosSat(u16), [11..12]=NegSat(u16), [13..14]=DeadBand(u16)
                {
                    int block = data[1];
                    short cpOffset = ReadI16(data, 3);
                    short posCoeff = ReadI16(data, 5);
                    short negCoeff = ReadI16(data, 7);
                    ushort posSat = data.Length >= 11 ? ReadU16(data, 9) : (ushort)10000;
                    ushort negSat = data.Length >= 13 ? ReadU16(data, 11) : (ushort)10000;
                    ushort deadBand = data.Length >= 15 ? ReadU16(data, 13) : (ushort)0;
                    state.UpdateSlot(block, s =>
                    {
                        s.Offset = cpOffset;
                        s.PositiveCoefficient = posCoeff;
                        s.NegativeCoefficient = negCoeff;
                        s.PositiveSaturation = posSat;
                        s.NegativeSaturation = negSat;
                        s.DeadBand = deadBand;
                    });
                }
                break;

            case ReportIdSetPeriodic when data.Length >= 10:
                // [0]=ID(4), [1]=BlockIdx, [2..3]=Magnitude(u16), [4..5]=Offset(i16), [6..7]=Phase(u16), [8..11]=Period(u16/u32 ms)
                {
                    int block = data[1];
                    ushort mag = ReadU16(data, 2);
                    short off = ReadI16(data, 4);
                    ushort phase = ReadU16(data, 6);
                    uint period = data.Length >= 12
                        ? (uint)(data[8] | (data[9] << 8) | (data[10] << 16) | (data[11] << 24))
                        : ReadU16(data, 8);
                    state.UpdateSlot(block, s =>
                    {
                        s.Magnitude = Math.Clamp((int)mag, 0, 10000);
                        s.Offset = off;
                        s.Phase = phase;
                        s.PeriodMs = (int)Math.Clamp(period, 5u, 10000u);
                    });
                }
                break;

            case ReportIdSetConstantForce when data.Length >= 4:
                // [0]=ID, [1]=BlockIdx, [2..3]=Magnitude(i16)
                {
                    int block = data[1];
                    short mag = ReadI16(data, 2);
                    state.UpdateSlot(block, s =>
                    {
                        s.Type = FfbEffectType.ConstantForce;
                        s.Magnitude = Math.Clamp((int)mag, -10000, 10000);
                    });
                }
                break;

            case ReportIdSetRampForce when data.Length >= 6:
                // [0]=ID, [1]=BlockIdx, [2..3]=RampStart(i16), [4..5]=RampEnd(i16)
                {
                    int block = data[1];
                    short start = ReadI16(data, 2);
                    short end = ReadI16(data, 4);
                    state.UpdateSlot(block, s =>
                    {
                        s.Type = FfbEffectType.RampForce;
                        s.RampStart = start;
                        s.RampEnd = end;
                    });
                }
                break;

            case ReportIdEffectOperation when data.Length >= 3:
                // [0]=ID, [1]=BlockIdx, [2]=Op (1=Start, 2=StartSolo, 3=Stop), [3]=LoopCount
                {
                    int block = data[1];
                    byte op = data[2];
                    if (op == 1)
                        state.SetSlotPlaying(block, true, solo: false);
                    else if (op == 2)
                        state.SetSlotPlaying(block, true, solo: true);
                    else if (op == 3)
                        state.SetSlotPlaying(block, false);
                }
                break;

            case ReportIdBlockFree:
                state.FreeSlot(data[1]);
                break;

            case ReportIdDeviceControl:
                // 1=EnableActuators, 2=DisableActuators, 3=StopAllEffects, 4=Reset, 5=Pause, 6=Continue
                switch (data[1])
                {
                    case 1: state.SetActuatorsEnabled(true); break;
                    case 2: state.SetActuatorsEnabled(false); break;
                    case 3: state.StopAll(); break;
                    case 4: state.ResetAll(); break;
                    case 5: state.SetPaused(true); break;
                    case 6: state.SetPaused(false); break;
                }
                break;

            case ReportIdDeviceGain:
                state.SetMasterGain(data[1] / 255.0);
                break;
        }
    }

    public void ProcessFeatureSetReport(byte reportId, ReadOnlySpan<byte> data, FfbDeviceState state)
    {
        if ((reportId == FeatureCreateNewEffect || reportId == LegacyFeatureCreateNewEffect) && data.Length >= 1)
        {
            byte effectTypeByte = (data[0] == reportId && data.Length >= 2) ? data[1] : data[0];
            var type = MapPidEffectType(effectTypeByte);
            if (type == FfbEffectType.None)
                type = FfbEffectType.ConstantForce;
            _lastAllocatedBlock = state.AllocSlot(type);
            _lastLoadStatus = 1; // Success
        }
    }

    public byte[] GetFeatureReport(byte reportId)
    {
        return reportId switch
        {
            FeaturePidBlockLoad or LegacyFeaturePidBlockLoad => new byte[]
            {
                reportId,
                (byte)_lastAllocatedBlock,
                _lastLoadStatus,
                0xFF, 0xFF // RAM Pool Available = 65535 bytes
            },
            FeaturePidPool or LegacyFeaturePidPool => new byte[]
            {
                reportId,
                0xFF, 0xFF, // RAM Pool Size = 65535
                FfbDeviceState.MaxSlots,
                0x03 // Bit 0: Device Managed Pool, Bit 1: Shared Parameter Blocks
            },
            _ => new byte[] { reportId, 0x00, 0x00, 0x00, 0x00 },
        };
    }

    private static FfbEffectType MapPidEffectType(byte b) => b switch
    {
        1 => FfbEffectType.ConstantForce,
        2 => FfbEffectType.RampForce,
        3 => FfbEffectType.Square,
        4 => FfbEffectType.Sine,
        5 => FfbEffectType.Triangle,
        6 => FfbEffectType.SawtoothUp,
        7 => FfbEffectType.SawtoothDown,
        8 => FfbEffectType.Spring,
        9 => FfbEffectType.Damper,
        10 => FfbEffectType.Inertia,
        11 => FfbEffectType.Friction,
        _ => FfbEffectType.None,
    };

    private static short ReadI16(ReadOnlySpan<byte> s, int offset) =>
        (short)(s[offset] | (s[offset + 1] << 8));

    private static ushort ReadU16(ReadOnlySpan<byte> s, int offset) =>
        (ushort)(s[offset] | (s[offset + 1] << 8));
}
