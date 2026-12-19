using KalganBridge.Core.Config;
using KalganBridge.Core.Input;
using KalganBridge.Core.Mapping;
using KalganBridge.Core.Output;
using KalganBridge.Core.Wizard;

namespace KalganBridge.Core.Tests;

public class MapperAndWizardTests
{
    private static RawInputState Rest()
    {
        var s = new RawInputState();
        s.Axes[(int)AxisId.X] = 32768;      // wheel centered
        s.Axes[(int)AxisId.Y] = 65535;      // throttle released (inverted)
        s.Axes[(int)AxisId.RotationZ] = 65535;
        s.Axes[(int)AxisId.Slider0] = 65535;
        return s;
    }

    [Fact]
    public void Wizard_detects_axes_and_buttons_and_mapper_uses_them()
    {
        var profile = new BridgeProfile();
        var wizard = new MappingWizard(profile);
        var input = Rest();

        wizard.Update(input);
        Assert.True(wizard.Confirm(input)); // baseline

        input.Axes[(int)AxisId.X] = 0;
        wizard.Update(input);
        Assert.True(wizard.Confirm(input)); // left
        input.Axes[(int)AxisId.X] = 65535;
        Assert.True(wizard.Confirm(input)); // right
        input.Axes[(int)AxisId.X] = 32768;

        input.Axes[(int)AxisId.Y] = 0;
        Assert.True(wizard.Confirm(input)); // throttle
        input.Axes[(int)AxisId.Y] = 65535;

        input.Axes[(int)AxisId.RotationZ] = 0;
        Assert.True(wizard.Confirm(input)); // brake
        input.Axes[(int)AxisId.RotationZ] = 65535;

        Assert.False(wizard.Confirm(input)); // clutch not moved → rejected
        input.Axes[(int)AxisId.Slider0] = 0;
        Assert.True(wizard.Confirm(input));
        input.Axes[(int)AxisId.Slider0] = 65535;

        PressButton(wizard, input, 4);  // paddle up
        PressButton(wizard, input, 5);  // paddle down

        // Gears 1..6 on buttons 8..13, skip 7th, reverse on 14
        for (int g = 0; g < 6; g++)
            PressButton(wizard, input, 8 + g);
        wizard.Skip();
        PressButton(wizard, input, 14);

        PressButton(wizard, input, 20); // resync
        PressButton(wizard, input, 0);  // A
        while (!wizard.IsFinished)
            wizard.Skip();

        Assert.Equal(AxisId.X, profile.Steering.Axis.Axis);
        Assert.Equal(AxisId.Y, profile.Throttle.Axis.Axis);
        Assert.Equal(AxisId.RotationZ, profile.Brake.Axis.Axis);
        Assert.True(profile.Clutch.Enabled);
        Assert.Equal(4, profile.Paddles.ShiftUpButton);
        Assert.True(profile.HShifter.Enabled);
        Assert.Equal(7, profile.HShifter.Gears.Count);
        Assert.Equal(6, profile.HShifter.MaxGear);
        Assert.Equal(20, profile.HShifter.ResyncButton);
        Assert.Single(profile.Buttons);

        // Mapper with the detected profile
        var mapper = new InputMapper();
        var raw = Rest();
        raw.Axes[(int)AxisId.X] = 65535;
        raw.Axes[(int)AxisId.Y] = 0;
        raw.Buttons[0] = true;
        raw.Buttons[4] = true;
        raw.Povs[0] = 9000;
        var x = mapper.Map(raw, profile, 0);

        Assert.Equal(short.MaxValue, x.LeftX);
        Assert.Equal(255, x.RightTrigger);
        Assert.Equal(0, x.LeftTrigger);
        Assert.True(x.Has(XboxButtons.A));
        Assert.True(x.Has(XboxButtons.B));      // paddle up
        Assert.True(x.Has(XboxButtons.DpadRight));
        Assert.False(x.Has(XboxButtons.LeftShoulder));
    }

    private static void PressButton(MappingWizard wizard, RawInputState input, int button)
    {
        wizard.Update(input); // entry snapshot
        input.Buttons[button] = true;
        Assert.True(wizard.Update(input));
        input.Buttons[button] = false;
    }

    [Theory]
    [InlineData(-1, XboxButtons.None)]
    [InlineData(0, XboxButtons.DpadUp)]
    [InlineData(4500, XboxButtons.DpadUp | XboxButtons.DpadRight)]
    [InlineData(18000, XboxButtons.DpadDown)]
    [InlineData(27000, XboxButtons.DpadLeft)]
    [InlineData(35900, XboxButtons.DpadUp)]
    public void Pov_to_dpad(int pov, XboxButtons expected)
    {
        Assert.Equal(expected, InputMapper.PovToDpad(pov));
    }

    [Fact]
    public void Profile_roundtrips_through_json()
    {
        var p = new BridgeProfile();
        p.Steering.EffectiveAngleDegrees = 360;
        p.Buttons.Add(new ButtonBinding { PhysicalButton = 3, Target = XboxButtons.Y });
        p.HShifter.Gears.Add(new GearBinding { Gear = 2, Button = 9 });

        var copy = ProfileSerializer.Clone(p);

        Assert.Equal(360, copy.Steering.EffectiveAngleDegrees);
        Assert.Equal(XboxButtons.Y, copy.Buttons[0].Target);
        Assert.Equal(9, copy.HShifter.Gears[0].Button);
        Assert.Contains("\"Y\"", ProfileSerializer.Serialize(p));
    }

    [Fact]
    public void Store_saves_and_loads()
    {
        string dir = Path.Combine(Path.GetTempPath(), "kalgan-test-" + Guid.NewGuid());
        try
        {
            var store = new ProfileStore(dir);
            var p = new BridgeProfile { Name = "Teste" };
            store.Save(p);
            Assert.Equal("Teste", store.Load().Name);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Wizard_supports_combined_pedal_axis_for_multilaser_and_hori()
    {
        var profile = new BridgeProfile();
        var wizard = new KalganBridge.Core.Wizard.MappingWizard(profile);
        var input = new RawInputState();
        input.Axes[(int)AxisId.X] = 32768;
        input.Axes[(int)AxisId.Y] = 32768;

        wizard.Update(input);
        Assert.True(wizard.Confirm(input)); // baseline

        input.Axes[(int)AxisId.X] = 0;
        Assert.True(wizard.Confirm(input)); // steer left
        input.Axes[(int)AxisId.X] = 65535;
        Assert.True(wizard.Confirm(input)); // steer right
        input.Axes[(int)AxisId.X] = 32768;

        // Throttle pushes Y toward 0
        input.Axes[(int)AxisId.Y] = 0;
        Assert.True(wizard.Confirm(input));

        // Brake pushes SAME Y axis toward 65535
        input.Axes[(int)AxisId.Y] = 65535;
        Assert.True(wizard.Confirm(input));

        Assert.Equal(AxisId.Y, profile.Throttle.Axis.Axis);
        Assert.Equal(32768, profile.Throttle.Axis.Released);
        Assert.Equal(0, profile.Throttle.Axis.Pressed);
        Assert.Equal(AxisId.Y, profile.Brake.Axis.Axis);
        Assert.Equal(32768, profile.Brake.Axis.Released);
        Assert.Equal(65535, profile.Brake.Axis.Pressed);
    }
}
