using System.Runtime.InteropServices;

namespace KalganBridge.Infrastructure.Output;

/// <summary>
/// Dynamic P/Invoke loader for vJoyInterface.dll (supports njz3/vJoy 2.2.x FFB and standard vJoy 2.1.x).
/// Never throws DllNotFoundException when checking availability.
/// </summary>
public static class VJoyNative
{
    public enum VjdStat
    {
        VJD_STAT_OWN = 0,
        VJD_STAT_FREE = 1,
        VJD_STAT_BUSY = 2,
        VJD_STAT_MISS = 3,
        VJD_STAT_UNKN = 4,
    }

    public enum HidUsage : uint
    {
        X = 0x30,
        Y = 0x31,
        Z = 0x32,
        RX = 0x33,
        RY = 0x34,
        RZ = 0x35,
        SL0 = 0x36,
        SL1 = 0x37,
        WHL = 0x38,
        POV = 0x39,
        AILERON = 0xB0,
        RUDDER = 0xBA,
        THROTTLE = 0xBB,
        ACCELERATOR = 0xC4,
        BRAKE = 0xC5,
        CLUTCH = 0xC6,
        STEERING = 0xC8,
    }

    public enum FfbPType : uint
    {
        PT_EFFREP = 0x01,
        PT_ENVREP = 0x02,
        PT_CONDREP = 0x03,
        PT_PRIDREP = 0x04,
        PT_CONSTREP = 0x05,
        PT_RAMPREP = 0x06,
        PT_CSTMREP = 0x07,
        PT_SMPLREP = 0x08,
        PT_EFOPREP = 0x0A,
        PT_BLKFRREP = 0x0B,
        PT_CTRLREP = 0x0C,
        PT_GAINREP = 0x0D,
        PT_SETCREP = 0x0E,
        PT_NEWEFREP = 0x11,
        PT_BLKLDREP = 0x12,
        PT_POOLREP = 0x13,
        PT_STATEREP = 0x14,
    }

    public enum FfbOp : uint
    {
        EFF_START = 1,
        EFF_SOLO = 2,
        EFF_STOP = 3,
    }

    public enum FfbCtrl : uint
    {
        CTRL_ENACT = 1,
        CTRL_DISACT = 2,
        CTRL_STOPALL = 3,
        CTRL_DEVRST = 4,
        CTRL_DEVPAUSE = 5,
        CTRL_DEVCONT = 6,
    }

    public enum FfbEffectTypeNative : uint
    {
        ET_NONE = 0,
        ET_CONST = 1,
        ET_RAMP = 2,
        ET_SQR = 3,
        ET_SINE = 4,
        ET_TRNGL = 5,
        ET_STUP = 6,
        ET_STDN = 7,
        ET_SPRNG = 8,
        ET_DMPR = 9,
        ET_INRT = 10,
        ET_FRCTN = 11,
        ET_CSTM = 12,
    }

    /// <summary>
    /// Exact 124-byte JOYSTICK_POSITION_V2 / V3 layout used by vJoy 2.2.x (njz3/Brunner).
    /// Matches vJoyInterfaceWrap.vJoy+JoystickState byte-for-byte.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct JoystickPositionV2
    {
        public byte bDevice;        // [0]
        public int wThrottle;       // [4]
        public int wRudder;         // [8]
        public int wAileron;        // [12]
        public int wAxisX;          // [16]
        public int wAxisY;          // [20]
        public int wAxisZ;          // [24]
        public int wAxisXRot;       // [28]
        public int wAxisYRot;       // [32]
        public int wAxisZRot;       // [36]
        public int wSlider;         // [40]
        public int wDial;           // [44]
        public int wWheel;          // [48]
        public int wAccelerator;    // [52]
        public int wBrake;          // [56]
        public int wClutch;         // [60]
        public int wSteering;       // [64]
        public int wAxisVX;         // [68]
        public int wAxisVY;         // [72]
        public uint lButtons;       // [76]
        public uint bHats;          // [80]
        public uint bHatsEx1;       // [84]
        public uint bHatsEx2;       // [88]
        public uint bHatsEx3;       // [92]
        public uint lButtonsEx1;    // [96]
        public uint lButtonsEx2;    // [100]
        public uint lButtonsEx3;    // [104]
        public int wAxisVZ;         // [108]
        public int wAxisVBRX;       // [112]
        public int wAxisVBRY;       // [116]
        public int wAxisVBRZ;       // [120]
    }

    /// <summary>
    /// Legacy 108-byte JOYSTICK_POSITION_V2 layout used by older vJoy 2.1.x (&lt; 0x0220).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct JoystickPositionV2Legacy
    {
        public byte bDevice;
        public int wThrottle;
        public int wRudder;
        public int wAileron;
        public int wAxisX;
        public int wAxisY;
        public int wAxisZ;
        public int wAxisXRot;
        public int wAxisYRot;
        public int wAxisZRot;
        public int wSlider;
        public int wDial;
        public int wWheel;
        public int wAxisVX;
        public int wAxisVY;
        public int wAxisVZ;
        public int wAxisVBRX;
        public int wAxisVBRY;
        public int wAxisVBRZ;
        public uint lButtons;
        public uint bHats;
        public uint bHatsEx1;
        public uint bHatsEx2;
        public uint bHatsEx3;
        public uint lButtonsEx1;
        public uint lButtonsEx2;
        public uint lButtonsEx3;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct FfbEffConstant
    {
        [FieldOffset(0)] public byte EffectBlockIndex;
        [FieldOffset(4)] public short Magnitude;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct FfbEffPeriod
    {
        [FieldOffset(0)] public byte EffectBlockIndex;
        [FieldOffset(4)] public uint Magnitude;
        [FieldOffset(8)] public short Offset;
        [FieldOffset(12)] public uint Phase;
        [FieldOffset(16)] public uint Period;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct FfbEffCond
    {
        [FieldOffset(0)] public byte EffectBlockIndex;
        [FieldOffset(4)] public byte isY;
        [FieldOffset(8)] public short CenterPointOffset;
        [FieldOffset(12)] public short PosCoeff;
        [FieldOffset(16)] public short NegCoeff;
        [FieldOffset(20)] public uint PosSatur;
        [FieldOffset(24)] public uint NegSatur;
        [FieldOffset(28)] public int DeadBand;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct FfbEffRamp
    {
        [FieldOffset(0)] public byte EffectBlockIndex;
        [FieldOffset(4)] public short Start;
        [FieldOffset(8)] public short End;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct FfbEffOp
    {
        [FieldOffset(0)] public byte EffectBlockIndex;
        [FieldOffset(4)] public FfbOp EffectOp;
        [FieldOffset(8)] public byte LoopCount;
    }

    /// <summary>
    /// Matches vJoyInterfaceWrap.vJoy+FFB_EFF_REPORT offsets exactly.
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    public struct FfbEffReport
    {
        [FieldOffset(0)] public byte EffectBlockIndex;
        [FieldOffset(4)] public FfbEffectTypeNative EffectType;
        [FieldOffset(8)] public ushort Duration;
        [FieldOffset(10)] public ushort TrigerRpt;
        [FieldOffset(12)] public ushort SamplePrd;
        [FieldOffset(14)] public ushort StartDelay;
        [FieldOffset(16)] public byte Gain;
        [FieldOffset(17)] public byte TrigerBtn;
        [FieldOffset(18)] public byte AxesEnabledDirection;
        [FieldOffset(20)] public byte Polar;
        [FieldOffset(24)] public ushort Direction;
        [FieldOffset(24)] public ushort DirX;
        [FieldOffset(26)] public ushort DirY;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate void FfbGenCallback(IntPtr data, IntPtr userData);

    private static IntPtr _libHandle;
    private static readonly object _loadLock = new();

    public static string? LoadedDllPath { get; private set; }

    static VJoyNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(VJoyNative).Assembly, (name, _, _) =>
        {
            if (!name.Equals("vJoyInterface.dll", StringComparison.OrdinalIgnoreCase))
                return IntPtr.Zero;
            return EnsureLoaded() ? _libHandle : IntPtr.Zero;
        });
    }

    public static bool EnsureLoaded()
    {
        lock (_loadLock)
        {
            if (_libHandle != IntPtr.Zero)
                return true;

            foreach (string candidate in GetCandidatePaths())
            {
                if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out _libHandle))
                {
                    LoadedDllPath = candidate;
                    return true;
                }
            }

            if (NativeLibrary.TryLoad("vJoyInterface.dll", out _libHandle))
            {
                LoadedDllPath = "vJoyInterface.dll";
                return true;
            }
            return false;
        }
    }

    private static IEnumerable<string> GetCandidatePaths()
    {
        yield return Path.Combine(SystemTools.AppPaths.ExecutableDirectory, "vJoyInterface.dll");
        yield return Path.Combine(AppContext.BaseDirectory, "vJoyInterface.dll");
        yield return @"C:\Program Files\vJoy\x64\vJoyInterface.dll";
        yield return @"C:\Program Files (x86)\vJoy\x64\vJoyInterface.dll";
        yield return @"C:\Program Files\vJoy\vJoyInterface.dll";
    }

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool vJoyEnabled();

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern short GetvJoyVersion();

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern VjdStat GetVJDStatus(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetVJDButtonNumber(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetVJDContPovNumber(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetVJDDiscPovNumber(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsDeviceFfb(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AcquireVJD(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void RelinquishVJD(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UpdateVJD(uint rID, ref JoystickPositionV2 pData);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "UpdateVJD")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UpdateVJDLegacy(uint rID, ref JoystickPositionV2Legacy pData);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetAxis(int Value, uint rID, HidUsage Axis);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetBtn([MarshalAs(UnmanagedType.Bool)] bool Value, uint rID, byte nBtn);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetContPov(int Value, uint rID, byte nPov);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ResetVJD(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool FfbStart(uint rID);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void FfbRegisterGenCB(FfbGenCallback cb, IntPtr data);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_DeviceID(IntPtr packet, ref int id);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_Type(IntPtr packet, ref FfbPType type);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_Eff_Report(IntPtr packet, ref FfbEffReport effect);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_EffOp(IntPtr packet, ref FfbEffOp op);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_Eff_Constant(IntPtr packet, ref FfbEffConstant constant);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_Eff_Period(IntPtr packet, ref FfbEffPeriod period);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_Eff_Cond(IntPtr packet, ref FfbEffCond cond);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_Eff_Ramp(IntPtr packet, ref FfbEffRamp ramp);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_DevGain(IntPtr packet, ref byte gain);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_DevCtrl(IntPtr packet, ref FfbCtrl control);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_EffNew(IntPtr packet, ref FfbEffectTypeNative effect);

    [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint Ffb_h_EBI(IntPtr packet, ref int index);
}
