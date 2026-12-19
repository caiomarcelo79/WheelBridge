using KalganBridge.Core.Config;
using KalganBridge.Core.Input;
using KalganBridge.Core.Output;

namespace KalganBridge.Core.Mapping;

/// <summary>Diagnostic values exposed to the live monitor.</summary>
public readonly record struct MapperDiagnostics(
    double SteeringInput,
    double SteeringOutput,
    double Throttle,
    double Brake,
    double Clutch,
    int? EngagedGear,
    int AssumedGear,
    int PendingShifts);

/// <summary>Combines all processors into a single physical → Xbox translation step.</summary>
public sealed class InputMapper
{
    private readonly ClutchButton _clutch = new();
    private readonly HShifterTranslator _shifter = new();
    private bool _lastPaddleUp;
    private bool _lastPaddleDown;

    public MapperDiagnostics Diagnostics { get; private set; }

    public HShifterTranslator Shifter => _shifter;

    public XboxState Map(RawInputState input, BridgeProfile p, long nowMs)
    {
        var state = new XboxState();

        // Steering
        double steerIn = SteeringProcessor.Normalize(input.GetAxis(p.Steering.Axis.Axis), p.Steering.Axis);
        double steerOut = SteeringProcessor.Shape(steerIn, p.Steering);
        state.LeftX = SteeringProcessor.ToStick(steerOut);

        // Pedals
        double throttle = PedalProcessor.Process(input.GetAxis(p.Throttle.Axis.Axis), p.Throttle);
        double brake = PedalProcessor.Process(input.GetAxis(p.Brake.Axis.Axis), p.Brake);
        double clutch = PedalProcessor.Process(input.GetAxis(p.Clutch.Axis.Axis), p.Clutch);
        state.RightTrigger = PedalProcessor.ToTrigger(throttle);
        state.LeftTrigger = PedalProcessor.ToTrigger(brake);
        bool clutchPressed = p.Clutch.Enabled && _clutch.Update(clutch, p.Clutch);

        // Generic buttons
        foreach (var binding in p.Buttons)
        {
            if (input.IsPressed(binding.PhysicalButton))
                state.Buttons |= binding.Target;
        }

        // POV → D-pad
        if (p.Dpad.PovToDpad && p.Dpad.PovIndex >= 0 && p.Dpad.PovIndex < input.Povs.Length)
            state.Buttons |= PovToDpad(input.Povs[p.Dpad.PovIndex]);

        // Paddles (FH3: B = shift up, X = shift down)
        bool paddleUp = input.IsPressed(p.Paddles.ShiftUpButton);
        bool paddleDown = input.IsPressed(p.Paddles.ShiftDownButton);
        if (paddleUp && !_lastPaddleUp)
            _shifter.NotifyExternalShift(up: true, p.HShifter);
        if (paddleDown && !_lastPaddleDown)
            _shifter.NotifyExternalShift(up: false, p.HShifter);
        _lastPaddleUp = paddleUp;
        _lastPaddleDown = paddleDown;

        // H-shifter
        int? engaged = GetEngagedGear(input, p.HShifter);
        bool resync = input.IsPressed(p.HShifter.ResyncButton);
        var shift = _shifter.Update(engaged, resync, nowMs, p.HShifter);

        if (paddleUp || shift.ShiftUp)
            state.Buttons |= XboxButtons.B;
        if (paddleDown || shift.ShiftDown)
            state.Buttons |= XboxButtons.X;
        if (clutchPressed || shift.Clutch)
            state.Buttons |= XboxButtons.LeftShoulder;

        Diagnostics = new MapperDiagnostics(
            steerIn, steerOut, throttle, brake, clutch,
            engaged, _shifter.CurrentGear, _shifter.PendingPulses);

        return state;
    }

    public static int? GetEngagedGear(RawInputState input, HShifterSettings s)
    {
        foreach (var g in s.Gears)
        {
            if (input.IsPressed(g.Button))
                return g.Gear;
        }
        return null;
    }

    public static XboxButtons PovToDpad(int pov)
    {
        if (pov < 0 || pov > 36000)
            return XboxButtons.None;

        // 8-way: 45° sectors centered on each direction.
        int sector = (int)Math.Round(pov / 4500.0) % 8;
        return sector switch
        {
            0 => XboxButtons.DpadUp,
            1 => XboxButtons.DpadUp | XboxButtons.DpadRight,
            2 => XboxButtons.DpadRight,
            3 => XboxButtons.DpadDown | XboxButtons.DpadRight,
            4 => XboxButtons.DpadDown,
            5 => XboxButtons.DpadDown | XboxButtons.DpadLeft,
            6 => XboxButtons.DpadLeft,
            _ => XboxButtons.DpadUp | XboxButtons.DpadLeft,
        };
    }
}
