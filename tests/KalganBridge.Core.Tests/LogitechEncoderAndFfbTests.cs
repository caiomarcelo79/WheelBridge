using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Output;
using KalganBridge.Core.UsbIp;

namespace KalganBridge.Core.Tests;

public class LogitechEncoderAndFfbTests
{
    [Theory]
    [InlineData(WheelModel.LogitechG29, UsbHidMode.StandardHidPid, 10)]
    [InlineData(WheelModel.LogitechG923, UsbHidMode.StandardHidPid, 10)]
    [InlineData(WheelModel.LogitechG29, UsbHidMode.LogitechNative, 9)]
    [InlineData(WheelModel.LogitechG27, UsbHidMode.StandardHidPid, 10)]
    [InlineData(WheelModel.LogitechG25, UsbHidMode.StandardHidPid, 10)]
    [InlineData(WheelModel.LogitechDrivingForceGT, UsbHidMode.StandardHidPid, 10)]
    public void EncoderProducesExactReportLengthAndPedalsAndSteering(
        WheelModel model, UsbHidMode hidMode, int expectedLength)
    {
        var state = new WheelOutputState
        {
            SteeringU16 = 0x1234,
            Throttle = 1.0, // pressed -> 0 in Logitech HID
            Brake = 0.0,    // released -> 255 in Logitech HID
            Clutch = 0.5,   // half -> ~128
            Pov = -1,       // centered -> 8
            EmitDirectGears = true,
            EngagedGear = 1,
            Buttons = WheelLogicalButtons.Primary,
        };

        byte[] report = LogitechReportEncoder.Encode(state, model, hidMode);
        Assert.Equal(expectedLength, report.Length);

        int offset = 0;
        if (hidMode == UsbHidMode.StandardHidPid)
            Assert.Equal(0x01, report[offset++]);

        Assert.Equal(0x34, report[offset + 0]); // LSB
        Assert.Equal(0x12, report[offset + 1]); // MSB
        if (model is WheelModel.LogitechG29 or WheelModel.LogitechG923)
        {
            // G29/G923 Windows.Gaming.Input axis layout: Y=Clutch, Z=Throttle, Rz=Brake
            Assert.InRange(report[offset + 2], 127, 128); // clutch 50%
            Assert.Equal(0, report[offset + 3]);          // full throttle pressed
            Assert.Equal(255, report[offset + 4]);        // brake released
        }
        else
        {
            // G27 / G25 / DFGT layout: Y=Throttle, Z=Brake, Rz=Clutch
            Assert.Equal(0, report[offset + 2]);          // full throttle pressed
            Assert.Equal(255, report[offset + 3]);        // brake released
            Assert.InRange(report[offset + 4], 127, 128); // clutch 50%
        }
        Assert.Equal(8, report[offset + 5] & 0x0F); // neutral POV hat

        // Primary button (bit 0) -> high nibble bit 4 set in byte offset+5
        Assert.NotEqual(0, report[offset + 5] & 0x10);

        // Verify direct gear bit positions per model
        uint mask = LogitechReportEncoder.BuildModelButtonMask(state, model);
        if (model is WheelModel.LogitechG29 or WheelModel.LogitechG923)
            Assert.True((mask & (1u << 12)) != 0);
        else if (model == WheelModel.LogitechG27)
            Assert.True((mask & (1u << 8)) != 0);
        else if (model == WheelModel.LogitechG25)
            Assert.True((mask & (1u << 8)) != 0);
    }

    [Fact]
    public void LogitechFfbDecoderHandlesRangeRpmLedsAndForces()
    {
        var ffb = new FfbDeviceState();

        // Extended 0xF8 0x81: set 900 degrees (0x0384 = 900 -> lo=0x84, hi=0x03)
        LogitechFfbDecoder.ProcessReport(new byte[] { 0xF8, 0x81, 0x84, 0x03, 0, 0, 0 }, ffb);
        Assert.Equal(900, ffb.Sample().RequestedWheelRangeDegrees);

        // Extended 0xF8 0x12: RPM LEDs lower 5 bits
        LogitechFfbDecoder.ProcessReport(new byte[] { 0xF8, 0x12, 0x1F, 0, 0, 0, 0 }, ffb);
        Assert.Equal(0x1F, ffb.Sample().RpmLedsMask);

        // Download and play Constant Force (0x11) on F0, force type 0x00, value = 192 (~50% right)
        LogitechFfbDecoder.ProcessReport(new byte[] { 0x11, 0x00, 192, 0, 0, 0, 0 }, ffb);
        var t = ffb.Sample();
        Assert.True(t.ConstantForce > 0.45 && t.ConstantForce < 0.55);

        // Stop F0 (0x13)
        LogitechFfbDecoder.ProcessReport(new byte[] { 0x13, 0x00, 0, 0, 0, 0, 0 }, ffb);
        Assert.Equal(0.0, ffb.Sample().ConstantForce, 3);
    }

    [Fact]
    public void HidPidFfbDecoderAllocatesPlaysConstantAndConditions()
    {
        var decoder = new HidPidFfbDecoder();
        var state = new FfbDeviceState();

        // Allocate constant force block via Feature 0x01
        decoder.ProcessFeatureSetReport(HidPidFfbDecoder.FeatureCreateNewEffect, new byte[] { 0x01, 0x01 }, state);
        byte[] blockLoad = decoder.GetFeatureReport(HidPidFfbDecoder.FeaturePidBlockLoad);
        Assert.Equal(HidPidFfbDecoder.FeaturePidBlockLoad, blockLoad[0]);
        int blockIdx = blockLoad[1];
        Assert.True(blockIdx >= 1);
        Assert.Equal(1, blockLoad[2]); // Success

        // SetEffect (ID 1): ConstantForce (1), Full Gain (255), DirX=0 (1.0)
        byte[] setFx = new byte[14];
        setFx[0] = HidPidFfbDecoder.ReportIdSetEffect;
        setFx[1] = (byte)blockIdx;
        setFx[2] = 0x01; // Constant
        setFx[9] = 0xFF; // Gain 255
        decoder.ProcessOutputReport(setFx, state);

        // SetConstantForce (ID 5): Magnitude = +5000 (0x1388 LE)
        decoder.ProcessOutputReport(new byte[]
        {
            HidPidFfbDecoder.ReportIdSetConstantForce, (byte)blockIdx, 0x88, 0x13
        }, state);

        // EffectOperation Start (ID 10): Op=1 (Start), Loop=1
        decoder.ProcessOutputReport(new byte[]
        {
            HidPidFfbDecoder.ReportIdEffectOperation, (byte)blockIdx, 0x01, 0x01
        }, state);

        var t = state.Sample();
        Assert.Equal(0.5, t.ConstantForce, 2);

        // Master DeviceGain 50% (127/255)
        decoder.ProcessOutputReport(new byte[] { HidPidFfbDecoder.ReportIdDeviceGain, 128 }, state);
        var scaled = state.Sample();
        Assert.InRange(scaled.ConstantForce, 0.24, 0.26);
    }

    [Fact]
    public void HidReportDescriptorsBuildCleanlyForBothModes()
    {
        byte[] pidDesc = HidReportDescriptors.Build(UsbHidMode.StandardHidPid);
        byte[] logiDesc = HidReportDescriptors.Build(UsbHidMode.LogitechNative);

        Assert.True(pidDesc.Length > 100);
        Assert.True(logiDesc.Length > 40);
        Assert.Equal(0xC0, pidDesc[^1]); // End Collection
        Assert.Equal(0xC0, logiDesc[^1]);
    }

    [Fact]
    public void ShifterExtraButtonsAndThrustmasterMappingsAreDistinctAndBindable()
    {
        var extra1 = new WheelOutputState { Buttons = WheelLogicalButtons.ShifterExtra1 };
        var extra2 = new WheelOutputState { Buttons = WheelLogicalButtons.ShifterExtra2 };

        // G29: ShifterExtra1 -> bit 21 (Btn 22, Forza OK), ShifterExtra2 -> bit 22 (Btn 23, Forza OK)
        Assert.Equal(1u << 21, LogitechReportEncoder.BuildModelButtonMask(extra1, WheelModel.LogitechG29));
        Assert.Equal(1u << 22, LogitechReportEncoder.BuildModelButtonMask(extra2, WheelModel.LogitechG29));
        Assert.Contains("Forza OK", LogitechReportEncoder.DescribeVirtualButtonForLogical(WheelLogicalButtons.ShifterExtra1, WheelModel.LogitechG29));
        Assert.Contains("Btn 23", LogitechReportEncoder.DescribeVirtualButtonForLogical(WheelLogicalButtons.ShifterExtra2, WheelModel.LogitechG29));

        // G920 / G27 / G25 / DFGT / T300RS / vJoy: distinct bits for both extra shifter buttons
        foreach (var model in new[]
        {
            WheelModel.LogitechG920,
            WheelModel.LogitechG27,
            WheelModel.LogitechG25,
            WheelModel.LogitechDrivingForceGT,
            WheelModel.ThrustmasterT300RS,
            WheelModel.ThrustmasterT150,
            WheelModel.DirectInputGenericWheel,
        })
        {
            uint m1 = LogitechReportEncoder.BuildModelButtonMask(extra1, model);
            uint m2 = LogitechReportEncoder.BuildModelButtonMask(extra2, model);
            Assert.NotEqual(0u, m1);
            Assert.NotEqual(0u, m2);
            Assert.NotEqual(m1, m2);
        }

        // Thrustmaster T300RS exact paddle positions: Btn 1 (bit 0) = Left, Btn 2 (bit 1) = Right
        var leftPaddle = new WheelOutputState { Buttons = WheelLogicalButtons.LeftPaddle };
        var rightPaddle = new WheelOutputState { Buttons = WheelLogicalButtons.RightPaddle };
        Assert.Equal(1u << 0, LogitechReportEncoder.BuildModelButtonMask(leftPaddle, WheelModel.ThrustmasterT300RS));
        Assert.Equal(1u << 1, LogitechReportEncoder.BuildModelButtonMask(rightPaddle, WheelModel.ThrustmasterT300RS));
    }
}
