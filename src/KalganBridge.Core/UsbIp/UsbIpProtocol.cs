using System.Buffers.Binary;
using System.Text;
using KalganBridge.Core.Config;

namespace KalganBridge.Core.UsbIp;

/// <summary>
/// Pure C# USB/IP v1.1.1 wire protocol constants, headers, and Big-Endian serialization helpers.
/// </summary>
public static class UsbIpProtocol
{
    public const ushort Version = 0x0111;
    public const int DefaultPort = 3240;
    public const string DefaultBusId = "1-1";
    public const uint BusNum = 1;
    public const uint DevNum = 2;
    public const uint UsbSpeedFull = 2; // 12 Mbps

    public const ushort OpReqDevList = 0x8005;
    public const ushort OpRepDevList = 0x0005;
    public const ushort OpReqImport = 0x8003;
    public const ushort OpRepImport = 0x0003;

    public const uint CmdSubmit = 0x00000001;
    public const uint CmdUnlink = 0x00000002;
    public const uint RetSubmit = 0x00000003;
    public const uint RetUnlink = 0x00000004;

    public const uint DirOut = 0;
    public const uint DirIn = 1;

    public const int UsbDeviceStructSize = 312;
    public const int UsbInterfaceStructSize = 4;
    public const int UrbHeaderSize = 48;

    public static byte[] BuildOpRepDevList(WheelModelSpec spec)
    {
        var buf = new byte[8 + 4 + UsbDeviceStructSize + UsbInterfaceStructSize];
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), Version);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), OpRepDevList);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4, 4), 0); // status = OK
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8, 4), 1); // ndev = 1

        WriteUsbDevice(buf.AsSpan(12, UsbDeviceStructSize), spec);

        int ifaceOff = 12 + UsbDeviceStructSize;
        buf[ifaceOff + 0] = 0x03; // bInterfaceClass = HID
        buf[ifaceOff + 1] = 0x00; // bInterfaceSubClass
        buf[ifaceOff + 2] = 0x00; // bInterfaceProtocol
        buf[ifaceOff + 3] = 0x00; // padding
        return buf;
    }

    public static byte[] BuildOpRepImportSuccess(WheelModelSpec spec)
    {
        var buf = new byte[8 + UsbDeviceStructSize];
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), Version);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), OpRepImport);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4, 4), 0); // status = OK
        WriteUsbDevice(buf.AsSpan(8, UsbDeviceStructSize), spec);
        return buf;
    }

    public static byte[] BuildOpRepImportError(uint status = 1)
    {
        var buf = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), Version);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), OpRepImport);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4, 4), status);
        return buf;
    }

    public static void WriteUsbDevice(Span<byte> dest, WheelModelSpec spec)
    {
        dest.Clear();
        WriteFixedAscii(dest[..256], $"/sys/devices/pci0000:00/0000:00:14.0/usb1/{DefaultBusId}");
        WriteFixedAscii(dest.Slice(256, 32), DefaultBusId);
        BinaryPrimitives.WriteUInt32BigEndian(dest.Slice(288, 4), BusNum);
        BinaryPrimitives.WriteUInt32BigEndian(dest.Slice(292, 4), DevNum);
        BinaryPrimitives.WriteUInt32BigEndian(dest.Slice(296, 4), UsbSpeedFull);
        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(300, 2), spec.VendorId);
        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(302, 2), spec.ProductId);
        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(304, 2), spec.BcdDevice);
        dest[306] = 0x00; // bDeviceClass
        dest[307] = 0x00; // bDeviceSubClass
        dest[308] = 0x00; // bDeviceProtocol
        dest[309] = 0x01; // bConfigurationValue
        dest[310] = 0x01; // bNumConfigurations
        dest[311] = 0x01; // bNumInterfaces
    }

    public static byte[] BuildRetSubmit(uint seqnum, uint devid, uint direction, uint ep, int status, ReadOnlySpan<byte> data, int actualLengthOverride = -1)
    {
        int actualLen = actualLengthOverride >= 0 ? actualLengthOverride : data.Length;
        int totalLen = UrbHeaderSize + (direction == DirIn ? data.Length : 0);
        var pkt = new byte[totalLen];
        var span = pkt.AsSpan();

        // usbip_header_basic (20 bytes)
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(0, 4), RetSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(4, 4), seqnum);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(8, 4), devid);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(12, 4), direction);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(16, 4), ep);

        // usbip_header_ret_submit (20 bytes + 8 bytes zero padding)
        BinaryPrimitives.WriteInt32BigEndian(span.Slice(20, 4), status);
        BinaryPrimitives.WriteInt32BigEndian(span.Slice(24, 4), actualLen);
        BinaryPrimitives.WriteInt32BigEndian(span.Slice(28, 4), 0); // start_frame
        BinaryPrimitives.WriteInt32BigEndian(span.Slice(32, 4), 0); // number_of_packets
        BinaryPrimitives.WriteInt32BigEndian(span.Slice(36, 4), 0); // error_count

        if (direction == DirIn && data.Length > 0)
            data.CopyTo(span.Slice(UrbHeaderSize));

        return pkt;
    }

    public static byte[] BuildRetUnlink(uint seqnum, uint devid, uint direction, uint ep, int status)
    {
        var pkt = new byte[UrbHeaderSize];
        var span = pkt.AsSpan();
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(0, 4), RetUnlink);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(4, 4), seqnum);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(8, 4), devid);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(12, 4), direction);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(16, 4), ep);
        BinaryPrimitives.WriteInt32BigEndian(span.Slice(20, 4), status);
        return pkt;
    }

    public static UsbIpUrbHeader ParseUrbHeader(ReadOnlySpan<byte> header48)
    {
        return new UsbIpUrbHeader(
            Command: BinaryPrimitives.ReadUInt32BigEndian(header48.Slice(0, 4)),
            SeqNum: BinaryPrimitives.ReadUInt32BigEndian(header48.Slice(4, 4)),
            DevId: BinaryPrimitives.ReadUInt32BigEndian(header48.Slice(8, 4)),
            Direction: BinaryPrimitives.ReadUInt32BigEndian(header48.Slice(12, 4)),
            Ep: BinaryPrimitives.ReadUInt32BigEndian(header48.Slice(16, 4)),
            TransferFlags: BinaryPrimitives.ReadUInt32BigEndian(header48.Slice(20, 4)),
            TransferBufferLength: BinaryPrimitives.ReadInt32BigEndian(header48.Slice(24, 4)),
            StartFrame: BinaryPrimitives.ReadInt32BigEndian(header48.Slice(28, 4)),
            NumberOfPackets: BinaryPrimitives.ReadInt32BigEndian(header48.Slice(32, 4)),
            Interval: BinaryPrimitives.ReadInt32BigEndian(header48.Slice(36, 4)),
            Setup: header48.Slice(40, 8).ToArray(),
            UnlinkSeqNum: BinaryPrimitives.ReadUInt32BigEndian(header48.Slice(20, 4)));
    }

    private static void WriteFixedAscii(Span<byte> dest, string value)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        int len = Math.Min(bytes.Length, dest.Length - 1);
        bytes.AsSpan(0, len).CopyTo(dest);
    }
}

public readonly record struct UsbIpUrbHeader(
    uint Command,
    uint SeqNum,
    uint DevId,
    uint Direction,
    uint Ep,
    uint TransferFlags,
    int TransferBufferLength,
    int StartFrame,
    int NumberOfPackets,
    int Interval,
    byte[] Setup,
    uint UnlinkSeqNum);
