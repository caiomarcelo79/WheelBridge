namespace KalganBridge.Core.Ffb;

public enum FfbEffectType
{
    None = 0,
    ConstantForce = 1,
    RampForce = 2,
    Square = 3,
    Sine = 4,
    Triangle = 5,
    SawtoothUp = 6,
    SawtoothDown = 7,
    Spring = 8,
    Damper = 9,
    Inertia = 10,
    Friction = 11,
}

/// <summary>Hardware-agnostic force-feedback effect slot decoded from USB/IP or vJoy.</summary>
public sealed class FfbEffectSlot
{
    public int BlockIndex { get; init; }
    public FfbEffectType Type { get; set; }
    public bool IsPlaying { get; set; }
    public int Gain { get; set; } = 10000;          // 0..10000
    public int Magnitude { get; set; }              // -10000..10000 (Constant / Periodic)
    public int Offset { get; set; }                 // -10000..10000 (Periodic / Condition CP Offset)
    public int Phase { get; set; }                  // 0..35999
    public int PeriodMs { get; set; } = 50;         // ms
    public int RampStart { get; set; }              // -10000..10000
    public int RampEnd { get; set; }                // -10000..10000
    public int PositiveCoefficient { get; set; }    // -10000..10000
    public int NegativeCoefficient { get; set; }    // -10000..10000
    public int PositiveSaturation { get; set; } = 10000;
    public int NegativeSaturation { get; set; } = 10000;
    public int DeadBand { get; set; }
    public int DirectionX { get; set; } = 1;
}

/// <summary>Aggregated real-time FFB snapshot passed to the physical Kalkan G500 FFB actuator.</summary>
public readonly record struct FfbTelemetry(
    double ConstantForce,
    double SpringForce,
    double DamperForce,
    double FrictionForce,
    double PeriodicMagnitude,
    int PeriodicPeriodMs,
    FfbEffectType PeriodicType,
    double SoftLockForce,
    byte RumbleLarge,
    byte RumbleSmall,
    byte RpmLedsMask,
    int RequestedWheelRangeDegrees,
    double LastAppliedTorque = 0,
    bool HasActiveFfbClient = false,
    double ActiveEffectiveAngleDegrees = 0,
    bool IsHardLockEngaged = false);

/// <summary>
/// Thread-safe accumulator holding active FFB effect slots + device-level parameters
/// received from any virtual wheel backend (USB/IP Logitech, USB HID PID, vJoy, or ViGEm rumble).
/// </summary>
public sealed class FfbDeviceState
{
    public const int MaxSlots = 16;

    private readonly object _lock = new();
    private readonly FfbEffectSlot[] _slots = Enumerable.Range(0, MaxSlots)
        .Select(i => new FfbEffectSlot { BlockIndex = i + 1 })
        .ToArray();

    private double _masterGain = 1.0;
    private bool _actuatorsEnabled = true;
    private bool _paused;
    private byte _rumbleLarge;
    private byte _rumbleSmall;
    private byte _rpmLedsMask;
    private int _requestedRangeDegrees;
    private int _autoCenterSpring; // 0..10000
    private long _lastClientEffectMs;

    public int AllocSlot(FfbEffectType type)
    {
        lock (_lock)
        {
            _lastClientEffectMs = Environment.TickCount64;
            foreach (var slot in _slots)
            {
                if (slot.Type == FfbEffectType.None)
                {
                    ResetSlot(slot, type);
                    return slot.BlockIndex;
                }
            }
            // Reuse slot 1 if pool is full
            ResetSlot(_slots[0], type);
            return _slots[0].BlockIndex;
        }
    }

    public void FreeSlot(int blockIndex)
    {
        lock (_lock)
        {
            if (TryGetSlot(blockIndex, out var slot))
                ResetSlot(slot!, FfbEffectType.None);
        }
    }

    public void StopAll()
    {
        lock (_lock)
        {
            foreach (var slot in _slots)
                slot.IsPlaying = false;
            _autoCenterSpring = 0;
        }
    }

    public void ResetAll()
    {
        lock (_lock)
        {
            foreach (var slot in _slots)
                ResetSlot(slot, FfbEffectType.None);
            _masterGain = 1.0;
            _actuatorsEnabled = true;
            _paused = false;
            _autoCenterSpring = 0;
        }
    }

    public void UpdateSlot(int blockIndex, Action<FfbEffectSlot> update)
    {
        lock (_lock)
        {
            _lastClientEffectMs = Environment.TickCount64;
            if (TryGetSlot(blockIndex, out var slot))
                update(slot!);
        }
    }

    public void SetSlotPlaying(int blockIndex, bool playing, bool solo = false)
    {
        lock (_lock)
        {
            if (playing)
                _lastClientEffectMs = Environment.TickCount64;
            if (solo)
            {
                foreach (var s in _slots)
                    s.IsPlaying = false;
            }
            if (TryGetSlot(blockIndex, out var slot))
                slot!.IsPlaying = playing;
        }
    }

    public void SetMasterGain(double gain01)
    {
        lock (_lock)
            _masterGain = Math.Clamp(gain01, 0, 1);
    }

    public void SetActuatorsEnabled(bool enabled)
    {
        lock (_lock)
            _actuatorsEnabled = enabled;
    }

    public void SetPaused(bool paused)
    {
        lock (_lock)
            _paused = paused;
    }

    public void SetRumble(byte large, byte small)
    {
        lock (_lock)
        {
            _rumbleLarge = large;
            _rumbleSmall = small;
        }
    }

    public void SetRpmLeds(byte mask)
    {
        lock (_lock)
            _rpmLedsMask = (byte)(mask & 0x1F);
    }

    public void SetRequestedRange(int degrees)
    {
        lock (_lock)
            _requestedRangeDegrees = Math.Clamp(degrees, 40, 1080);
    }

    public void SetAutoCenterSpring(int strength0To10000)
    {
        lock (_lock)
            _autoCenterSpring = Math.Clamp(strength0To10000, 0, 10000);
    }

    public FfbTelemetry Sample()
    {
        lock (_lock)
        {
            if (!_actuatorsEnabled || _paused)
            {
                return new FfbTelemetry(0, 0, 0, 0, 0, 50, FfbEffectType.None, 0, 0, 0, _rpmLedsMask, _requestedRangeDegrees);
            }

            double constant = 0;
            double spring = _autoCenterSpring / 10000.0;
            double damper = 0;
            double friction = 0;
            double periodicMag = 0;
            int periodicPeriod = 50;
            FfbEffectType periodicType = FfbEffectType.None;

            foreach (var s in _slots)
            {
                if (!s.IsPlaying || s.Type == FfbEffectType.None)
                    continue;

                double slotGain = Math.Clamp(s.Gain / 10000.0, 0, 1);
                switch (s.Type)
                {
                    case FfbEffectType.ConstantForce:
                        constant += Math.Clamp(s.Magnitude / 10000.0, -1, 1) * slotGain * (s.DirectionX < 0 ? -1 : 1);
                        break;
                    case FfbEffectType.RampForce:
                        constant += Math.Clamp(((s.RampStart + s.RampEnd) * 0.5) / 10000.0, -1, 1) * slotGain;
                        break;
                    case FfbEffectType.Spring:
                        spring = Math.Max(spring, Math.Clamp(Math.Max(Math.Abs(s.PositiveCoefficient), Math.Abs(s.NegativeCoefficient)) / 10000.0, 0, 1) * slotGain);
                        break;
                    case FfbEffectType.Damper:
                        damper = Math.Max(damper, Math.Clamp(Math.Max(Math.Abs(s.PositiveCoefficient), Math.Abs(s.NegativeCoefficient)) / 10000.0, 0, 1) * slotGain);
                        break;
                    case FfbEffectType.Friction:
                    case FfbEffectType.Inertia:
                        friction = Math.Max(friction, Math.Clamp(Math.Max(Math.Abs(s.PositiveCoefficient), Math.Abs(s.NegativeCoefficient)) / 10000.0, 0, 1) * slotGain);
                        break;
                    case FfbEffectType.Sine:
                    case FfbEffectType.Square:
                    case FfbEffectType.Triangle:
                    case FfbEffectType.SawtoothUp:
                    case FfbEffectType.SawtoothDown:
                        double mag = Math.Clamp(Math.Abs(s.Magnitude) / 10000.0, 0, 1) * slotGain;
                        if (mag >= periodicMag)
                        {
                            periodicMag = mag;
                            periodicPeriod = Math.Clamp(s.PeriodMs, 5, 1000);
                            periodicType = s.Type;
                        }
                        break;
                }
            }

            bool hasActiveClient = (_lastClientEffectMs > 0 && Environment.TickCount64 - _lastClientEffectMs < 120_000)
                || _autoCenterSpring > 0
                || _slots.Any(s => s.IsPlaying && s.Type != FfbEffectType.None);

            return new FfbTelemetry(
                Math.Clamp(constant * _masterGain, -1, 1),
                Math.Clamp(spring * _masterGain, 0, 1),
                Math.Clamp(damper * _masterGain, 0, 1),
                Math.Clamp(friction * _masterGain, 0, 1),
                Math.Clamp(periodicMag * _masterGain, 0, 1),
                periodicPeriod,
                periodicType,
                0,
                _rumbleLarge,
                _rumbleSmall,
                _rpmLedsMask,
                _requestedRangeDegrees,
                0,
                hasActiveClient);
        }
    }

    private bool TryGetSlot(int blockIndex, out FfbEffectSlot? slot)
    {
        int idx = blockIndex - 1;
        if (idx >= 0 && idx < _slots.Length)
        {
            slot = _slots[idx];
            return true;
        }
        slot = null;
        return false;
    }

    private static void ResetSlot(FfbEffectSlot slot, FfbEffectType type)
    {
        slot.Type = type;
        slot.IsPlaying = false;
        slot.Gain = 10000;
        slot.Magnitude = 0;
        slot.Offset = 0;
        slot.Phase = 0;
        slot.PeriodMs = 50;
        slot.RampStart = 0;
        slot.RampEnd = 0;
        slot.PositiveCoefficient = 0;
        slot.NegativeCoefficient = 0;
        slot.PositiveSaturation = 10000;
        slot.NegativeSaturation = 10000;
        slot.DeadBand = 0;
        slot.DirectionX = 1;
    }
}
