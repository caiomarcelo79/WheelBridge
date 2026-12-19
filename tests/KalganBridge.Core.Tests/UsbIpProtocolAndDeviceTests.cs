using System.Buffers.Binary;
using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Output;
using KalganBridge.Core.UsbIp;

namespace KalganBridge.Core.Tests;

public class UsbIpProtocolAndDeviceTests
{
    [Fact]
    public void OpRepDevListAndImportEncodeCorrectVidPidBigEndian()
    {
        var g29 = WheelCatalog.Get(WheelModel.LogitechG29);

        byte[] devList = UsbIpProtocol.BuildOpRepDevList(g29);
        Assert.Equal(8 + 4 + 312 + 4, devList.Length);
        Assert.Equal(UsbIpProtocol.Version, BinaryPrimitives.ReadUInt16BigEndian(devList.AsSpan(0, 2)));
        Assert.Equal(UsbIpProtocol.OpRepDevList, BinaryPrimitives.ReadUInt16BigEndian(devList.AsSpan(2, 2)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(devList.AsSpan(8, 4)));
        Assert.Equal((ushort)0x046D, BinaryPrimitives.ReadUInt16BigEndian(devList.AsSpan(12 + 300, 2)));
        Assert.Equal((ushort)0xC24F, BinaryPrimitives.ReadUInt16BigEndian(devList.AsSpan(12 + 302, 2)));

        byte[] importRep = UsbIpProtocol.BuildOpRepImportSuccess(g29);
        Assert.Equal(8 + 312, importRep.Length);
        Assert.Equal(UsbIpProtocol.OpRepImport, BinaryPrimitives.ReadUInt16BigEndian(importRep.AsSpan(2, 2)));
        Assert.Equal((ushort)0x046D, BinaryPrimitives.ReadUInt16BigEndian(importRep.AsSpan(8 + 300, 2)));
        Assert.Equal((ushort)0xC24F, BinaryPrimitives.ReadUInt16BigEndian(importRep.AsSpan(8 + 302, 2)));
    }

    [Fact]
    public void UrbRetSubmitAndUnlinkHeadersRoundTripBigEndian()
    {
        byte[] payload = { 0xAA, 0xBB, 0xCC };
        byte[] ret = UsbIpProtocol.BuildRetSubmit(42, 0x00010002, UsbIpProtocol.DirIn, 1, 0, payload);
        Assert.Equal(48 + 3, ret.Length);

        var parsed = UsbIpProtocol.ParseUrbHeader(ret.AsSpan(0, 48));
        Assert.Equal(UsbIpProtocol.RetSubmit, parsed.Command);
        Assert.Equal(42u, parsed.SeqNum);
        Assert.Equal(UsbIpProtocol.DirIn, parsed.Direction);
        Assert.Equal(1u, parsed.Ep);
        Assert.Equal(payload, ret.AsSpan(48).ToArray());

        byte[] unlink = UsbIpProtocol.BuildRetUnlink(99, 0x00010002, UsbIpProtocol.DirIn, 1, -104);
        Assert.Equal(48, unlink.Length);
        Assert.Equal(UsbIpProtocol.RetUnlink, BinaryPrimitives.ReadUInt32BigEndian(unlink.AsSpan(0, 4)));
    }

    [Fact]
    public void VirtualLogitechDeviceHandlesDescriptorsAndFfbReports()
    {
        var dev = new VirtualLogitechUsbDevice(WheelModel.LogitechG27, UsbHidMode.StandardHidPid);

        // GET_DESCRIPTOR (Device)
        var (statusDev, descDev) = dev.HandleControlTransfer(
            new byte[] { 0x80, 0x06, 0x00, 0x01, 0x00, 0x00, 18, 0x00 },
            ReadOnlySpan<byte>.Empty);
        Assert.Equal(0, statusDev);
        Assert.Equal(18, descDev.Length);
        Assert.Equal(0x046D, descDev[8] | (descDev[9] << 8));
        Assert.Equal(0xC29B, descDev[10] | (descDev[11] << 8));

        // GET_DESCRIPTOR (HID Report Descriptor)
        var (statusRep, descRep) = dev.HandleControlTransfer(
            new byte[] { 0x81, 0x06, 0x00, 0x22, 0x00, 0x00, 0x00, 0x08 },
            ReadOnlySpan<byte>.Empty);
        Assert.Equal(0, statusRep);
        Assert.Equal(dev.ReportDescriptor.Length, descRep.Length);

        // Update input and GET_REPORT Input
        dev.UpdateInput(new WheelOutputState { SteeringU16 = 50000, Throttle = 0.5, Pov = 9000 });
        var (statusIn, inReport) = dev.HandleControlTransfer(
            new byte[] { 0xA1, 0x01, 0x00, 0x01, 0x00, 0x00, 10, 0x00 },
            ReadOnlySpan<byte>.Empty);
        Assert.Equal(0, statusIn);
        Assert.Equal(0x01, inReport[0]);
        Assert.Equal(50000, inReport[1] | (inReport[2] << 8));

        // SET_REPORT Output -> HID PID Device Gain = 200
        var (statusOut, _) = dev.HandleControlTransfer(
            new byte[] { 0x21, 0x09, HidPidFfbDecoder.ReportIdDeviceGain, 0x02, 0x00, 0x00, 2, 0x00 },
            new byte[] { HidPidFfbDecoder.ReportIdDeviceGain, 200 });
        Assert.Equal(0, statusOut);
    }
}
