using KalganBridge.Core.Config;
using KalganBridge.Core.Mapping;

namespace KalganBridge.Core.Tests;

public class SteeringProcessorTests
{
    private static SteeringSettings Linear(double rotation = 900, double effective = 900) => new()
    {
        Axis = new SteeringAxisBinding { Left = 0, Center = 32768, Right = 65535 },
        WheelRotationDegrees = rotation,
        EffectiveAngleDegrees = effective,
    };

    [Theory]
    [InlineData(0, -1.0)]
    [InlineData(32768, 0.0)]
    [InlineData(65535, 1.0)]
    [InlineData(16384, -0.5)]
    public void Normalize_maps_calibration_points(int raw, double expected)
    {
        Assert.Equal(expected, SteeringProcessor.Normalize(raw, Linear().Axis), 2);
    }

    [Fact]
    public void Normalize_handles_reversed_axis()
    {
        var cal = new SteeringAxisBinding { Left = 65535, Center = 32768, Right = 0 };
        Assert.Equal(-1.0, SteeringProcessor.Normalize(65535, cal), 3);
        Assert.Equal(1.0, SteeringProcessor.Normalize(0, cal), 3);
    }

    [Fact]
    public void Normalize_clamps_beyond_calibration()
    {
        var cal = new SteeringAxisBinding { Left = 10000, Center = 32768, Right = 55000 };
        Assert.Equal(-1.0, SteeringProcessor.Normalize(0, cal));
        Assert.Equal(1.0, SteeringProcessor.Normalize(65535, cal));
    }

    [Fact]
    public void Effective_angle_reaches_full_lock_earlier()
    {
        var s = Linear(rotation: 900, effective: 270);
        // 45° to the right of a 900° wheel = 0.1 of half-range; with 270° effective → 45/135 = 0.333
        Assert.Equal(1.0 / 3, SteeringProcessor.Shape(0.1, s), 3);
        Assert.Equal(1.0, SteeringProcessor.Shape(0.5, s));
    }

    [Fact]
    public void Center_deadzone_zeroes_and_rescales()
    {
        var s = Linear();
        s.CenterDeadzone = 0.1;
        Assert.Equal(0, SteeringProcessor.Shape(0.05, s));
        Assert.Equal(1.0, SteeringProcessor.Shape(1.0, s), 3);
        Assert.Equal(0.5, SteeringProcessor.Shape(0.55, s), 3);
    }

    [Fact]
    public void Anti_deadzone_offsets_nonzero_output()
    {
        var s = Linear();
        s.AntiDeadzone = 0.2;
        Assert.Equal(0, SteeringProcessor.Shape(0, s));
        Assert.Equal(0, SteeringProcessor.Shape(0.005, s)); // rest threshold 1.2% prevents chatter around center
        double expected = 0.2 + 0.8 * ((0.5 - 0.012) / (1.0 - 0.012));
        Assert.Equal(expected, SteeringProcessor.Shape(0.5, s), 3);
        Assert.Equal(-expected, SteeringProcessor.Shape(-0.5, s), 3);
    }

    [Fact]
    public void Curve_exponent_softens_center()
    {
        var s = Linear();
        s.CurveExponent = 2;
        Assert.Equal(0.25, SteeringProcessor.Shape(0.5, s), 3);
    }

    [Fact]
    public void Invert_flips_sign()
    {
        var s = Linear();
        s.Invert = true;
        Assert.Equal(-0.5, SteeringProcessor.Shape(0.5, s), 3);
    }

    [Fact]
    public void ToStick_uses_full_range()
    {
        Assert.Equal(short.MaxValue, SteeringProcessor.ToStick(1));
        Assert.Equal(-short.MaxValue, SteeringProcessor.ToStick(-1));
        Assert.Equal(0, SteeringProcessor.ToStick(0));
    }
}
