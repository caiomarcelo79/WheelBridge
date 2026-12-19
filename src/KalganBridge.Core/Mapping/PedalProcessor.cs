using KalganBridge.Core.Config;

namespace KalganBridge.Core.Mapping;

public static class PedalProcessor
{
    /// <summary>Raw axis value → pedal travel in [0, 1] (0 = released). Direction is inferred from calibration.</summary>
    public static double Normalize(int raw, PedalAxisBinding cal)
    {
        double span = cal.Pressed - cal.Released;
        if (span == 0)
            return 0;
        return Math.Clamp((raw - cal.Released) / span, 0, 1);
    }

    public static double Shape(double travel, PedalSettings s)
    {
        double lo = Math.Clamp(s.LowerDeadzone, 0, 0.45);
        double hi = Math.Clamp(s.UpperDeadzone, 0, 0.45);
        double linear = Math.Clamp((travel - lo) / (1 - lo - hi), 0, 1);
        double exp = Math.Clamp(s.CurveExponent, 0.25, 4.0);
        return linear > 0 && Math.Abs(exp - 1.0) > 0.001 ? Math.Pow(linear, exp) : linear;
    }

    public static double Process(int raw, PedalSettings s) => s.Enabled ? Shape(Normalize(raw, s.Axis), s) : 0;

    public static byte ToTrigger(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * byte.MaxValue);
}

/// <summary>Turns the analog clutch pedal into a digital button with hysteresis.</summary>
public sealed class ClutchButton
{
    public bool IsPressed { get; private set; }

    public bool Update(double travel, ClutchSettings s)
    {
        double on = s.PressThreshold;
        double off = Math.Max(0, s.PressThreshold - s.Hysteresis);
        if (IsPressed)
            IsPressed = travel > off;
        else
            IsPressed = travel >= on;
        return IsPressed;
    }
}
