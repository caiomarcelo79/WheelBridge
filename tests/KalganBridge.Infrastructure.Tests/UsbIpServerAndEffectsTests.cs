using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using KalganBridge.Core.Config;
using KalganBridge.Core.Output;
using KalganBridge.Core.UsbIp;
using KalganBridge.Infrastructure.Effects;
using KalganBridge.Infrastructure.Input;
using KalganBridge.Infrastructure.Output;
using KalganBridge.Infrastructure.SystemTools;
using SharpDX.DirectInput;

namespace KalganBridge.Infrastructure.Tests;

public class UsbIpServerAndEffectsTests
{
    private static int GetFreeTcpPort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int count)
    {
        var buf = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int n = await stream.ReadAsync(buf.AsMemory(offset, count - offset));
            if (n <= 0)
                throw new EndOfStreamException($"Stream ended at {offset}/{count}");
            offset += n;
        }
        return buf;
    }

    [Fact]
    public async Task UsbIpServerServesDevListAndImportAndDeviceDescriptorOverLoopback()
    {
        int port = GetFreeTcpPort();
        var vdev = new VirtualLogitechUsbDevice(WheelModel.LogitechG29, UsbHidMode.StandardHidPid);
        using var server = new UsbIpServer(vdev, port);
        server.Start();

        // 1. OP_REQ_DEVLIST -> OP_REP_DEVLIST (046D:C24F)
        using (var c1 = new TcpClient())
        {
            await c1.ConnectAsync(IPAddress.Loopback, port);
            await using var s1 = c1.GetStream();

            var req = new byte[8];
            BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(0, 2), UsbIpProtocol.Version);
            BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(2, 2), UsbIpProtocol.OpReqDevList);
            await s1.WriteAsync(req);

            byte[] rep = await ReadExactAsync(s1, 8 + 4 + UsbIpProtocol.UsbDeviceStructSize + UsbIpProtocol.UsbInterfaceStructSize);
            Assert.Equal(UsbIpProtocol.OpRepDevList, BinaryPrimitives.ReadUInt16BigEndian(rep.AsSpan(2, 2)));
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(rep.AsSpan(8, 4)));
            Assert.Equal((ushort)0x046D, BinaryPrimitives.ReadUInt16BigEndian(rep.AsSpan(12 + 300, 2)));
            Assert.Equal((ushort)0xC24F, BinaryPrimitives.ReadUInt16BigEndian(rep.AsSpan(12 + 302, 2)));
        }

        // 2. OP_REQ_IMPORT ("1-1") -> OP_REP_IMPORT + EP0 GET_DESCRIPTOR (Device)
        using (var c2 = new TcpClient())
        {
            await c2.ConnectAsync(IPAddress.Loopback, port);
            await using var s2 = c2.GetStream();

            var importReq = new byte[8 + 32];
            BinaryPrimitives.WriteUInt16BigEndian(importReq.AsSpan(0, 2), UsbIpProtocol.Version);
            BinaryPrimitives.WriteUInt16BigEndian(importReq.AsSpan(2, 2), UsbIpProtocol.OpReqImport);
            System.Text.Encoding.ASCII.GetBytes(UsbIpProtocol.DefaultBusId).CopyTo(importReq, 8);
            await s2.WriteAsync(importReq);

            byte[] importRep = await ReadExactAsync(s2, 8 + UsbIpProtocol.UsbDeviceStructSize);
            Assert.Equal(UsbIpProtocol.OpRepImport, BinaryPrimitives.ReadUInt16BigEndian(importRep.AsSpan(2, 2)));
            Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(importRep.AsSpan(4, 4)));

            // Send USBIP_CMD_SUBMIT for EP0 GET_DESCRIPTOR (Device, 18 bytes)
            var cmd = new byte[UsbIpProtocol.UrbHeaderSize];
            BinaryPrimitives.WriteUInt32BigEndian(cmd.AsSpan(0, 4), UsbIpProtocol.CmdSubmit);
            BinaryPrimitives.WriteUInt32BigEndian(cmd.AsSpan(4, 4), 1); // seqnum
            BinaryPrimitives.WriteUInt32BigEndian(cmd.AsSpan(8, 4), (UsbIpProtocol.BusNum << 16) | UsbIpProtocol.DevNum);
            BinaryPrimitives.WriteUInt32BigEndian(cmd.AsSpan(12, 4), UsbIpProtocol.DirIn);
            BinaryPrimitives.WriteUInt32BigEndian(cmd.AsSpan(16, 4), 0); // EP0
            BinaryPrimitives.WriteInt32BigEndian(cmd.AsSpan(24, 4), 18); // transfer_buffer_length
            // Setup packet: bmRequestType=0x80, bRequest=0x06, wValue=0x0100, wIndex=0, wLength=18
            new byte[] { 0x80, 0x06, 0x00, 0x01, 0x00, 0x00, 18, 0x00 }.CopyTo(cmd, 40);
            await s2.WriteAsync(cmd);

            byte[] urbHdr = await ReadExactAsync(s2, UsbIpProtocol.UrbHeaderSize);
            var parsed = UsbIpProtocol.ParseUrbHeader(urbHdr);
            Assert.Equal(UsbIpProtocol.RetSubmit, parsed.Command);
            Assert.Equal(1u, parsed.SeqNum);
            int actualLen = BinaryPrimitives.ReadInt32BigEndian(urbHdr.AsSpan(24, 4));
            Assert.Equal(18, actualLen);

            byte[] devDesc = await ReadExactAsync(s2, 18);
            Assert.Equal(0x046D, devDesc[8] | (devDesc[9] << 8));
            Assert.Equal(0xC24F, devDesc[10] | (devDesc[11] << 8));
        }
    }

    [Fact]
    public void SoftLockAppliesEndStopTorqueBeyondEffectiveAngle()
    {
        var steer = new SteeringSettings
        {
            WheelRotationDegrees = 900,
            EffectiveAngleDegrees = 270, // Lock threshold at 0.30 of 900°
            SoftLockEnabled = true,
        };
        var fx = new EffectsSettings { SoftLockStrength = 1.0 };

        Assert.Equal(0.0, WheelEffects.ComputeSoftLockForce(0.25, steer, fx));
        double rightPushBack = WheelEffects.ComputeSoftLockForce(0.60, steer, fx);
        double leftPushBack = WheelEffects.ComputeSoftLockForce(-0.60, steer, fx);

        Assert.True(rightPushBack < -0.1, $"Expected negative push-back when hitting right lock, got {rightPushBack}");
        Assert.True(leftPushBack > 0.1, $"Expected positive push-back when hitting left lock, got {leftPushBack}");
    }

    [Fact]
    public void HardLockReachesFullStallTorqueWithinFiveDegreesOn1080Wheel()
    {
        var steer270 = new SteeringSettings
        {
            WheelRotationDegrees = 1080,
            EffectiveAngleDegrees = 270, // Half-limit = 135°
            SoftLockEnabled = true,
            LockMode = RotationLockMode.Hard,
        };
        var fx = new EffectsSettings { SoftLockStrength = 1.0, MasterFfbGain = 0.3 };

        // 130° on 1080° wheel (norm = 130/540): completely free
        var free = WheelEffects.ComputeEndStop(130.0 / 540.0, 0, steer270, fx);
        Assert.Equal(0.0, free.WallTorque);
        Assert.False(free.IsLocked);

        // 137° on 1080° wheel (2° past limit): strong opposing wall
        var inside = WheelEffects.ComputeEndStop(137.0 / 540.0, 0, steer270, fx);
        Assert.True(inside.IsLocked);
        Assert.True(inside.WallTorque < -0.5, $"Expected strong wall torque at 137°, got {inside.WallTorque}");

        // 140° on 1080° wheel (5° past limit): 100% stall torque
        var stall = WheelEffects.ComputeEndStop(140.0 / 540.0, 0, steer270, fx);
        Assert.True(stall.IsLocked);
        Assert.Equal(-1.0, stall.WallTorque, 3);
        Assert.Equal(1.0, stall.WallEngagement, 3);

        // Also works for 1080° -> 900° (half-limit = 450°)
        var steer900 = new SteeringSettings
        {
            WheelRotationDegrees = 1080,
            EffectiveAngleDegrees = 900,
            SoftLockEnabled = true,
            LockMode = RotationLockMode.Hard,
        };
        Assert.Equal(0.0, WheelEffects.ComputeEndStop(445.0 / 540.0, 0, steer900, fx).WallTorque);
        var stall900 = WheelEffects.ComputeEndStop(455.0 / 540.0, 0, steer900, fx);
        Assert.True(stall900.IsLocked);
        Assert.Equal(-1.0, stall900.WallTorque, 3);
    }

    [Fact]
    public void HardLockOverridesOutwardGameFfbAndDampsRebound()
    {
        var steer = new SteeringSettings
        {
            WheelRotationDegrees = 1080,
            EffectiveAngleDegrees = 270,
            SoftLockEnabled = true,
            LockMode = RotationLockMode.Hard,
        };
        var fx = new EffectsSettings { SoftLockStrength = 1.0, MasterFfbGain = 0.25 };

        // Predictive cushion braking when spinning rapidly outward at 134.5°
        var cushion = WheelEffects.ComputeEndStop(134.5 / 540.0, 0.8, steer, fx);
        Assert.True(cushion.WallTorque < -0.2, $"Expected predictive braking torque, got {cushion.WallTorque}");

        // Rebound damping reduces opposing wall kick when wheel is already moving back toward center
        var stationary = WheelEffects.ComputeEndStop(137.0 / 540.0, 0, steer, fx);
        var rebounding = WheelEffects.ComputeEndStop(137.0 / 540.0, -0.35, steer, fx);
        Assert.True(Math.Abs(rebounding.WallTorque) < Math.Abs(stationary.WallTorque));
    }

    [Fact]
    public void DriverDiagnosticsDetectsKalkanModesProperly()
    {
        var pcWheel = new WheelDeviceInfo(Guid.NewGuid(), MakeProductGuid(0x11FF, 0x2355), "KalkanG500", "KalkanG500", DeviceType.Driving);
        var xpadWheel = new WheelDeviceInfo(Guid.NewGuid(), MakeProductGuid(0x11FF, 0xF201), "KalkanG500", "KalkanG500", DeviceType.Gamepad);

        var okReport = DriverDiagnostics.Inspect(new[] { pcWheel });
        Assert.False(okReport.IsKalkanInNoFfbGamepadMode);
        Assert.Contains("2355", okReport.KalkanModeSummary);

        var badReport = DriverDiagnostics.Inspect(new[] { xpadWheel });
        Assert.True(badReport.IsKalkanInNoFfbGamepadMode);
        Assert.Contains("F201", badReport.KalkanModeSummary);
    }

    [Fact]
    public void WheelDeviceInfoDistinguishesXboxPadsFromXboxBrandedDrivingWheels()
    {
        var realXboxPad = new WheelDeviceInfo(Guid.NewGuid(), MakeProductGuid(0x045E, 0x028E), "Controller (XBOX 360 For Windows)", "Controller (XBOX 360 For Windows)", DeviceType.Gamepad);
        var g920Wheel = new WheelDeviceInfo(Guid.NewGuid(), MakeProductGuid(0x046D, 0xC262), "Logitech G920 Driving Force Racing Wheel for Xbox One", "Logitech G920", DeviceType.Driving);
        var tmxWheel = new WheelDeviceInfo(Guid.NewGuid(), MakeProductGuid(0x044F, 0xB67F), "Thrustmaster TMX Racing Wheel for Xbox", "Thrustmaster TMX", DeviceType.Driving);

        Assert.True(realXboxPad.IsXboxPad);
        Assert.False(g920Wheel.IsXboxPad);
        Assert.False(tmxWheel.IsXboxPad);
    }

    [Fact]
    public void DirectInputResolveSupportsNonKalkanWheelsAndExcludesActiveVirtualWheel()
    {
        var virtualG29 = new WheelDeviceInfo(Guid.NewGuid(), MakeProductGuid(0x046D, 0xC24F), "G29 Driving Force Racing Wheel", "G29", DeviceType.Driving);
        var physicalT300 = new WheelDeviceInfo(Guid.NewGuid(), MakeProductGuid(0x044F, 0xB66E), "Thrustmaster T300RS Racing Wheel", "T300RS", DeviceType.Driving);

        var picked = DirectInputWheelReader.ResolveFromList(
            new[] { virtualG29, physicalT300 },
            new DeviceSelector(),
            excludeVirtualVid: 0x046D,
            excludeVirtualPid: 0xC24F);

        Assert.NotNull(picked);
        Assert.Equal(physicalT300.InstanceGuid, picked!.InstanceGuid);
    }

    [Fact]
    public void UsbIpWheelOutputInitializesCleanly()
    {
        using var output = new UsbIpWheelOutput();
        Assert.Equal(OutputBackendKind.UsbIpLogitech, output.Kind);
        Assert.False(output.IsConnected);
        Assert.Contains("usbip-win2", output.DownloadUrl, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(VirtualDriverKind.ViGEmBus, "ViGEmBus_1.22.0_x64_x86_arm64.exe")]
    [InlineData(VirtualDriverKind.HidHide, "HidHide_1.5.230_Machine_X64_exe_en-US.exe")]
    [InlineData(VirtualDriverKind.UsbIpWin2, "USBip_0.9.7.8_Machine_X64_inno_en-US.exe")]
    [InlineData(VirtualDriverKind.VJoy, "vJoySetup-2.2.1-signed.exe")]
    public void DriverInstallerMatchesAllFourBundledDrivers(VirtualDriverKind kind, string expectedFileName)
    {
        var pkg = DriverInstallerService.GetPackage(kind);
        Assert.True(DriverInstallerService.MatchesWildcard(expectedFileName, pkg.LocalSearchPattern));
        Assert.False(string.IsNullOrWhiteSpace(pkg.DownloadUrl));
        Assert.False(string.IsNullOrWhiteSpace(pkg.SilentArgs));
    }

    [Fact]
    public void FindEmbeddedResourceNameDetectsEmbeddedDriversFromAssembly()
    {
        var asm = typeof(UsbIpServerAndEffectsTests).Assembly;
        // Verify graceful fallback when assembly has no embedded drivers
        Assert.Null(DriverInstallerService.FindEmbeddedResourceName(VirtualDriverKind.ViGEmBus, asm));
    }

    private static Guid MakeProductGuid(ushort vid, ushort pid)
    {
        byte[] bytes = new byte[16];
        BitConverter.GetBytes((uint)(vid | (pid << 16))).CopyTo(bytes, 0);
        return new Guid(bytes);
    }
}
