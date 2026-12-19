using KalganBridge.Core.Config;
using KalganBridge.Core.Mapping;

namespace KalganBridge.Core.Tests;

public class PedalProcessorTests
{
    [Theory]
    [InlineData(65535, 0.0)]
    [InlineData(0, 1.0)]
    [InlineData(32767, 0.5)]
    public void Normalize_inverted_pedal(int raw, double expected)
    {
        var cal = new PedalAxisBinding { Released = 65535, Pressed = 0 };
        Assert.Equal(expected, PedalProcessor.Normalize(raw, cal), 2);
    }

    [Fact]
    public void Normalize_regular_pedal_and_clamp()
    {
        var cal = new PedalAxisBinding { Released = 1000, Pressed = 61000 };
        Assert.Equal(0, PedalProcessor.Normalize(0, cal));
        Assert.Equal(1, PedalProcessor.Normalize(65535, cal));
        Assert.Equal(0.5, PedalProcessor.Normalize(31000, cal), 3);
    }

    [Fact]
    public void Zero_span_calibration_returns_zero()
    {
        Assert.Equal(0, PedalProcessor.Normalize(123, new PedalAxisBinding { Released = 5, Pressed = 5 }));
    }

    [Fact]
    public void Deadzones_rescale_travel()
    {
        var s = new PedalSettings { LowerDeadzone = 0.1, UpperDeadzone = 0.1 };
        Assert.Equal(0, PedalProcessor.Shape(0.05, s));
        Assert.Equal(1, PedalProcessor.Shape(0.95, s));
        Assert.Equal(0.5, PedalProcessor.Shape(0.5, s), 3);
    }

    [Fact]
    public void Disabled_pedal_outputs_zero()
    {
        var s = new PedalSettings { Enabled = false, Axis = new PedalAxisBinding { Released = 0, Pressed = 65535 } };
        Assert.Equal(0, PedalProcessor.Process(65535, s));
    }

    [Fact]
    public void ToTrigger_full_range()
    {
        Assert.Equal(0, PedalProcessor.ToTrigger(0));
        Assert.Equal(255, PedalProcessor.ToTrigger(1));
    }

    [Fact]
    public void Clutch_button_uses_hysteresis()
    {
        var s = new ClutchSettings { PressThreshold = 0.5, Hysteresis = 0.1 };
        var clutch = new ClutchButton();
        Assert.False(clutch.Update(0.49, s));
        Assert.True(clutch.Update(0.5, s));
        Assert.True(clutch.Update(0.45, s));   // still above release point (0.4)
        Assert.False(clutch.Update(0.4, s));
    }

    [Fact]
    public void Curve_exponent_shapes_progressive_brake_feel()
    {
        var s = new PedalSettings { CurveExponent = 2.0 };
        Assert.Equal(0.25, PedalProcessor.Shape(0.5, s), 3);
        Assert.Equal(1.0, PedalProcessor.Shape(1.0, s), 3);
    }
}
