using KalganBridge.Core.Config;
using KalganBridge.Core.Input;
using KalganBridge.Core.Output;

namespace KalganBridge.Core.Mapping;

/// <summary>
/// Maps raw DirectInput readings from the physical wheel into a model-independent
/// <see cref="WheelOutputState"/>, then projects it to Xbox 360, Logitech, Thrustmaster, or vJoy wheel states.
/// </summary>
public sealed class UniversalMapper
{
    private const int PaddleClutchLeadMs = 15;
    private const int PaddleClutchTailMs = 25;
    private const int PaddleClutchMinHoldMs = 65;

    private static readonly WheelLogicalButtons[] UnmappedSlotPool =
    {
        WheelLogicalButtons.ShifterExtra1,
        WheelLogicalButtons.ShifterExtra2,
        WheelLogicalButtons.DialCw,
        WheelLogicalButtons.DialCcw,
        WheelLogicalButtons.Plus,
        WheelLogicalButtons.Minus,
        WheelLogicalButtons.Enter,
        WheelLogicalButtons.Extra1,
        WheelLogicalButtons.Extra2,
        WheelLogicalButtons.Extra3,
        WheelLogicalButtons.Extra4,
        WheelLogicalButtons.Horn,
    };

    private readonly ClutchButton _clutch = new();
    private readonly HShifterTranslator _shifter = new();
    private bool _lastPaddleUp;
    private bool _lastPaddleDown;

    private bool _autoClutchPaddleActive;
    private long _autoClutchPaddleStartMs;
    private long _autoClutchPaddleEndMs;
    private bool _autoClutchPendingUp;
    private bool _autoClutchPendingDown;

    public MapperDiagnostics Diagnostics { get; private set; }
    public HShifterTranslator Shifter => _shifter;

    public WheelOutputState MapWheel(RawInputState input, BridgeProfile p, long nowMs, double? effectiveAngleOverride = null)
    {
        double steerIn = SteeringProcessor.Normalize(input.GetAxis(p.Steering.Axis.Axis), p.Steering.Axis);
        double steerOut = SteeringProcessor.Shape(steerIn, p.Steering, effectiveAngleOverride);
        ushort steerU16 = (ushort)Math.Clamp(Math.Round((steerOut + 1.0) * 0.5 * 65535.0), 0, 65535);

        double throttle = PedalProcessor.Process(input.GetAxis(p.Throttle.Axis.Axis), p.Throttle);
        double brake = PedalProcessor.Process(input.GetAxis(p.Brake.Axis.Axis), p.Brake);
        double clutch = PedalProcessor.Process(input.GetAxis(p.Clutch.Axis.Axis), p.Clutch);
        bool clutchPressed = p.Clutch.Enabled && _clutch.Update(clutch, p.Clutch);

        bool allowPaddles = p.TransmissionMode != TransmissionInputMode.HShifterOnly;
        bool allowHShifter = p.TransmissionMode != TransmissionInputMode.PaddlesOnly;

        WheelLogicalButtons logical = WheelLogicalButtons.None;
        uint logicalBoundPhys = 0;
        uint usedPhysMask = 0;
        WheelLogicalButtons usedLogical = WheelLogicalButtons.None;

        foreach (var b in p.LogicalButtons)
        {
            usedLogical |= b.Target;
            if (b.PhysicalButton is >= 0 and < 32)
            {
                uint bit = 1u << b.PhysicalButton;
                logicalBoundPhys |= bit;
                usedPhysMask |= bit;
            }
            if (input.IsPressed(b.PhysicalButton))
                logical |= b.Target;
        }

        // Only apply legacy Xbox button bindings for physical buttons not explicitly bound in LogicalButtons.
        foreach (var b in p.Buttons)
        {
            if (b.PhysicalButton is >= 0 and < 32)
                usedPhysMask |= 1u << b.PhysicalButton;

            bool shadowed = p.LogicalButtons.Count > 0
                && b.PhysicalButton is >= 0 and < 32
                && (logicalBoundPhys & (1u << b.PhysicalButton)) != 0;

            var mappedLogical = XboxToLogical(b.Target);
            if (!shadowed)
            {
                usedLogical |= mappedLogical;
                if (input.IsPressed(b.PhysicalButton))
                    logical |= mappedLogical;
            }
        }

        // Reserve paddle, H-shifter gear, and resync buttons even if disabled in current transmission mode
        // so parked H-shifter gates never spill into unmapped pass-through buttons.
        if (p.Paddles.ShiftUpButton is >= 0 and < 32) usedPhysMask |= 1u << p.Paddles.ShiftUpButton;
        if (p.Paddles.ShiftDownButton is >= 0 and < 32) usedPhysMask |= 1u << p.Paddles.ShiftDownButton;
        if (p.HShifter.ResyncButton is >= 0 and < 32) usedPhysMask |= 1u << p.HShifter.ResyncButton;
        foreach (var g in p.HShifter.Gears)
        {
            if (g.Button is >= 0 and < 32)
                usedPhysMask |= 1u << g.Button;
        }

        if (p.PassThroughUnmappedButtons)
        {
            int nextFreeIdx = 0;
            for (int b = 0; b < 32; b++)
            {
                if ((usedPhysMask & (1u << b)) != 0)
                    continue;
                WheelLogicalButtons slot = FindNthFreeUnmappedSlot(usedLogical, nextFreeIdx);
                if (slot == WheelLogicalButtons.None)
                    break;
                if (input.IsPressed(b))
                    logical |= slot;
                nextFreeIdx++;
            }
        }

        int pov = -1;
        if (p.Dpad.PovToDpad && p.Dpad.PovIndex >= 0 && p.Dpad.PovIndex < input.Povs.Length)
        {
            pov = input.Povs[p.Dpad.PovIndex];
            logical |= PovToLogicalDpad(pov);
        }

        bool rawPaddleUp = allowPaddles && input.IsPressed(p.Paddles.ShiftUpButton);
        bool rawPaddleDown = allowPaddles && input.IsPressed(p.Paddles.ShiftDownButton);
        bool paddleUp = rawPaddleUp;
        bool paddleDown = rawPaddleDown;

        if (!allowPaddles)
        {
            logical &= ~(WheelLogicalButtons.LeftPaddle | WheelLogicalButtons.RightPaddle);
            _autoClutchPaddleActive = false;
            _autoClutchPendingUp = false;
            _autoClutchPendingDown = false;
            _lastPaddleUp = false;
            _lastPaddleDown = false;
        }
        else if (p.Paddles.AutoClutchOnPaddles)
        {
            bool risingUp = rawPaddleUp && !_lastPaddleUp;
            bool risingDown = rawPaddleDown && !_lastPaddleDown;

            if ((risingUp || risingDown) && clutch < 0.5)
            {
                if (!_autoClutchPaddleActive)
                {
                    _autoClutchPaddleActive = true;
                    _autoClutchPaddleStartMs = nowMs;
                    _autoClutchPaddleEndMs = nowMs + PaddleClutchMinHoldMs;
                    _autoClutchPendingUp = risingUp;
                    _autoClutchPendingDown = risingDown;
                }
                else
                {
                    _autoClutchPaddleEndMs = Math.Max(_autoClutchPaddleEndMs, nowMs + PaddleClutchTailMs);
                    if (risingUp) _autoClutchPendingUp = true;
                    if (risingDown) _autoClutchPendingDown = true;
                }
            }

            if (_autoClutchPaddleActive)
            {
                if (rawPaddleUp || rawPaddleDown)
                    _autoClutchPaddleEndMs = Math.Max(_autoClutchPaddleEndMs, nowMs + PaddleClutchTailMs);

                long elapsed = nowMs - _autoClutchPaddleStartMs;
                clutch = 1.0;
                clutchPressed = true;

                if (elapsed < PaddleClutchLeadMs)
                {
                    paddleUp = false;
                    paddleDown = false;
                    logical &= ~(WheelLogicalButtons.LeftPaddle | WheelLogicalButtons.RightPaddle);
                }
                else
                {
                    bool holdPulse = elapsed < 45;
                    paddleUp = rawPaddleUp || (_autoClutchPendingUp && holdPulse);
                    paddleDown = rawPaddleDown || (_autoClutchPendingDown && holdPulse);
                }

                if (!rawPaddleUp && !rawPaddleDown && nowMs >= _autoClutchPaddleEndMs)
                {
                    _autoClutchPaddleActive = false;
                    _autoClutchPendingUp = false;
                    _autoClutchPendingDown = false;
                }
            }
        }
        else
        {
            _autoClutchPaddleActive = false;
            _autoClutchPendingUp = false;
            _autoClutchPendingDown = false;
        }

        if (allowPaddles)
        {
            if (paddleUp) logical |= WheelLogicalButtons.RightPaddle;
            if (paddleDown) logical |= WheelLogicalButtons.LeftPaddle;

            if (rawPaddleUp && !_lastPaddleUp)
                _shifter.NotifyExternalShift(up: true, p.HShifter);
            if (rawPaddleDown && !_lastPaddleDown)
                _shifter.NotifyExternalShift(up: false, p.HShifter);
            _lastPaddleUp = rawPaddleUp;
            _lastPaddleDown = rawPaddleDown;
        }

        int? engaged = null;
        bool directGears = false;
        ShifterOutput shift = default;
        if (allowHShifter)
        {
            engaged = InputMapper.GetEngagedGear(input, p.HShifter);
            bool resync = input.IsPressed(p.HShifter.ResyncButton);
            directGears = ShouldEmitDirectGears(p);

            // Always update sequential shifter pulses too so companion Xbox 360 fallback has working H-shifter pulses.
            shift = _shifter.Update(engaged, resync, nowMs, p.HShifter, clutchPressed);
        }

        Diagnostics = new MapperDiagnostics(
            steerIn, steerOut, throttle, brake, clutch,
            engaged, _shifter.CurrentGear, _shifter.PendingPulses);

        return new WheelOutputState
        {
            Steering = steerOut,
            SteeringU16 = steerU16,
            Throttle = throttle,
            Brake = brake,
            Clutch = clutch,
            Pov = pov,
            EngagedGear = engaged,
            ShiftUp = paddleUp || shift.ShiftUp,
            ShiftDown = paddleDown || shift.ShiftDown,
            ClutchHeld = clutchPressed || shift.Clutch,
            EmitDirectGears = directGears,
            Buttons = logical,
        };
    }

    public static XboxState ToXboxState(in WheelOutputState w, BridgeProfile p)
    {
        double xboxSteer = w.Steering;
        if (p.OutputBackend != OutputBackendKind.ViGEmXbox360)
        {
            // When mirroring a 900° G29/vJoy wheel to Xbox 360 fallback (e.g. Forza Horizon 3),
            // scale to a responsive 300° effective lock and overcome the 14% Xbox stick deadzone.
            double eff = Math.Min(Math.Max(180.0, p.Steering.EffectiveAngleDegrees), 300.0);
            double ratio = Math.Max(1.0, p.Steering.WheelRotationDegrees) / eff;
            double scaled = Math.Clamp(w.Steering * ratio, -1.0, 1.0);
            double abs = Math.Abs(scaled);
            if (abs <= 0.015)
            {
                xboxSteer = 0;
            }
            else
            {
                double norm = (abs - 0.015) / (1.0 - 0.015);
                double ad = Math.Max(p.Steering.AntiDeadzone, 0.14);
                xboxSteer = Math.Sign(scaled) * Math.Min(1.0, ad + (1.0 - ad) * norm);
            }
        }

        var state = new XboxState
        {
            LeftX = SteeringProcessor.ToStick(xboxSteer),
            RightTrigger = PedalProcessor.ToTrigger(w.Throttle),
            LeftTrigger = PedalProcessor.ToTrigger(w.Brake),
            Buttons = LogicalToXbox(w.Buttons),
        };

        // Keep explicit legacy button mappings exact
        foreach (var b in p.Buttons)
        {
            // Direct button bindings already included via LogicalToXbox; no conflict.
            _ = b;
        }

        if (w.ShiftUp)
            state.Buttons |= XboxButtons.B;
        if (w.ShiftDown)
            state.Buttons |= XboxButtons.X;
        if (w.ClutchHeld)
            state.Buttons |= XboxButtons.LeftShoulder;

        return state;
    }

    public static bool ShouldEmitDirectGears(BridgeProfile p)
    {
        if (p.TransmissionMode == TransmissionInputMode.PaddlesOnly)
            return false;
        if (p.ShifterMode == ShifterOutputMode.DirectGearButtons)
            return true;
        if (p.ShifterMode == ShifterOutputMode.SequentialPulses)
            return false;

        // AutoByModel: wheel backends emit direct H-shifter gates for wheels with H-shifters, sequential for DFGT/Xbox360
        if (p.OutputBackend == OutputBackendKind.ViGEmXbox360)
            return false;
        return WheelCatalog.Get(p.TargetWheel).HasHShifter;
    }

    public static WheelLogicalButtons XboxToLogical(XboxButtons xb)
    {
        WheelLogicalButtons res = WheelLogicalButtons.None;
        if ((xb & XboxButtons.DpadUp) != 0) res |= WheelLogicalButtons.DpadUp;
        if ((xb & XboxButtons.DpadDown) != 0) res |= WheelLogicalButtons.DpadDown;
        if ((xb & XboxButtons.DpadLeft) != 0) res |= WheelLogicalButtons.DpadLeft;
        if ((xb & XboxButtons.DpadRight) != 0) res |= WheelLogicalButtons.DpadRight;
        if ((xb & XboxButtons.Start) != 0) res |= WheelLogicalButtons.Start;
        if ((xb & XboxButtons.Back) != 0) res |= WheelLogicalButtons.Back;
        if ((xb & XboxButtons.LeftThumb) != 0) res |= WheelLogicalButtons.L3;
        if ((xb & XboxButtons.RightThumb) != 0) res |= WheelLogicalButtons.R3;
        if ((xb & XboxButtons.LeftShoulder) != 0) res |= WheelLogicalButtons.LeftBumper;
        if ((xb & XboxButtons.RightShoulder) != 0) res |= WheelLogicalButtons.RightBumper;
        if ((xb & XboxButtons.Guide) != 0) res |= WheelLogicalButtons.Guide;
        if ((xb & XboxButtons.A) != 0) res |= WheelLogicalButtons.Primary;
        if ((xb & XboxButtons.B) != 0) res |= WheelLogicalButtons.Secondary;
        if ((xb & XboxButtons.X) != 0) res |= WheelLogicalButtons.Tertiary;
        if ((xb & XboxButtons.Y) != 0) res |= WheelLogicalButtons.Quaternary;
        return res;
    }

    public static XboxButtons LogicalToXbox(WheelLogicalButtons lb)
    {
        XboxButtons res = XboxButtons.None;
        if ((lb & WheelLogicalButtons.DpadUp) != 0) res |= XboxButtons.DpadUp;
        if ((lb & WheelLogicalButtons.DpadDown) != 0) res |= XboxButtons.DpadDown;
        if ((lb & WheelLogicalButtons.DpadLeft) != 0) res |= XboxButtons.DpadLeft;
        if ((lb & WheelLogicalButtons.DpadRight) != 0) res |= XboxButtons.DpadRight;
        if ((lb & WheelLogicalButtons.Start) != 0) res |= XboxButtons.Start;
        if ((lb & WheelLogicalButtons.Back) != 0) res |= XboxButtons.Back;
        if ((lb & WheelLogicalButtons.L3) != 0) res |= XboxButtons.LeftThumb;
        if ((lb & WheelLogicalButtons.R3) != 0) res |= XboxButtons.RightThumb;
        if ((lb & (WheelLogicalButtons.LeftBumper | WheelLogicalButtons.L2)) != 0) res |= XboxButtons.LeftShoulder;
        if ((lb & (WheelLogicalButtons.RightBumper | WheelLogicalButtons.R2)) != 0) res |= XboxButtons.RightShoulder;
        if ((lb & WheelLogicalButtons.Guide) != 0) res |= XboxButtons.Guide;
        if ((lb & WheelLogicalButtons.Primary) != 0) res |= XboxButtons.A;
        if ((lb & WheelLogicalButtons.Secondary) != 0) res |= XboxButtons.B;
        if ((lb & WheelLogicalButtons.Tertiary) != 0) res |= XboxButtons.X;
        if ((lb & WheelLogicalButtons.Quaternary) != 0) res |= XboxButtons.Y;
        return res;
    }

    private static WheelLogicalButtons FindNthFreeUnmappedSlot(WheelLogicalButtons usedLogical, int targetIndex)
    {
        int found = 0;
        for (int i = 0; i < UnmappedSlotPool.Length; i++)
        {
            WheelLogicalButtons candidate = UnmappedSlotPool[i];
            if ((usedLogical & candidate) != 0)
                continue;
            if (found == targetIndex)
                return candidate;
            found++;
        }
        return WheelLogicalButtons.None;
    }

    private static WheelLogicalButtons PovToLogicalDpad(int pov)
    {
        var dpad = InputMapper.PovToDpad(pov);
        return XboxToLogical(dpad);
    }
}
