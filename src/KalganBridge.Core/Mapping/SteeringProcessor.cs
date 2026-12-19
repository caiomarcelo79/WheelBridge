using KalganBridge.Core.Config;

namespace KalganBridge.Core.Mapping;

/// <summary>Converts a raw steering axis value into a stick deflection.</summary>
public static class SteeringProcessor
{
    /// <summary>Raw axis value → signed position in [-1, 1] (left negative) using 3-point calibration.</summary>
    public static double Normalize(int raw, SteeringAxisBinding cal)
    {
        double center = cal.Center;
        double towardLeft = cal.Left - center;
        double towardRight = cal.Right - center;
        double delta = raw - center;

        if (towardLeft != 0 && Math.Sign(delta) == Math.Sign(towardLeft))
            return -Math.Clamp(delta / towardLeft, 0, 1);
        if (towardRight != 0 && Math.Sign(delta) == Math.Sign(towardRight))
            return Math.Clamp(delta / towardRight, 0, 1);
        return 0;
    }

    /// <summary>Signed position [-1, 1] → processed output [-1, 1].</summary>
    public static double Shape(double position, SteeringSettings s) => Shape(position, s, null);

    /// <summary>Signed position [-1, 1] → processed output [-1, 1], with optional runtime range override.</summary>
    public static double Shape(double position, SteeringSettings s, double? effectiveAngleOverride)
    {
        double x = s.Invert ? -position : position;

        double effective = Math.Max(1, effectiveAngleOverride ?? s.EffectiveAngleDegrees);
        double ratio = Math.Max(1, s.WheelRotationDegrees) / effective;
        x = Math.Clamp(x * ratio, -1, 1);

        double sign = Math.Sign(x);
        double mag = Math.Abs(x);

        double ad = Math.Clamp(s.AntiDeadzone, 0, 0.95);
        // When AntiDeadzone > 0, apply a tiny 1.2% rest threshold so untouched center doesn't jump to AntiDeadzone
        double dz = Math.Clamp(s.CenterDeadzone, ad > 0 ? 0.012 : 0, 0.95);
        if (mag <= dz)
            return 0;
        mag = (mag - dz) / (1 - dz);

        mag = Math.Pow(mag, Math.Clamp(s.CurveExponent, 0.2, 5));

        if (mag > 0)
            mag = ad + (1 - ad) * mag;

        return sign * Math.Min(mag, 1);
    }

    public static short ToStick(double value) => (short)Math.Round(Math.Clamp(value, -1, 1) * short.MaxValue);

    public static short Process(int raw, SteeringSettings s) => ToStick(Shape(Normalize(raw, s.Axis), s));
}
