using System.Text;
using KalganBridge.Core.Config;

namespace KalganBridge.Core.UsbIp;

/// <summary>
/// Builds standard USB 2.0 Device, Configuration, Interface, HID, Endpoint, and String Descriptors
/// for simulated Logitech wheels (G29, G27, G25, Driving Force GT).
/// </summary>
public static class UsbDescriptors
{
    public const byte EndpointIn = 0x81;
    public const byte EndpointOut = 0x01;
    public const ushort MaxPacketSize = 64;

    public static byte[] BuildDeviceDescriptor(WheelModelSpec spec) => new byte[]
    {
        18,                         // bLength
        0x01,                       // bDescriptorType = DEVICE
        0x00, 0x02,                 // bcdUSB = 2.00
        0x00,                       // bDeviceClass (defined per interface)
        0x00,                       // bDeviceSubClass
        0x00,                       // bDeviceProtocol
        64,                         // bMaxPacketSize0
        (byte)(spec.VendorId & 0xFF), (byte)(spec.VendorId >> 8),
        (byte)(spec.ProductId & 0xFF), (byte)(spec.ProductId >> 8),
        (byte)(spec.BcdDevice & 0xFF), (byte)(spec.BcdDevice >> 8),
        1,                          // iManufacturer
        2,                          // iProduct
        3,                          // iSerialNumber
        1,                          // bNumConfigurations
    };

    public static byte[] BuildHidDescriptor(ushort reportDescriptorLength) => new byte[]
    {
        9,                          // bLength
        0x21,                       // bDescriptorType = HID
        0x11, 0x01,                 // bcdHID = 1.11
        0x21,                       // bCountryCode = US (33)
        1,                          // bNumDescriptors
        0x22,                       // bDescriptorType = REPORT
        (byte)(reportDescriptorLength & 0xFF),
        (byte)(reportDescriptorLength >> 8),
    };

    public static byte[] BuildConfigurationDescriptor(ushort reportDescriptorLength)
    {
        const ushort totalLength = 9 + 9 + 9 + 7 + 7; // 41 bytes
        var hid = BuildHidDescriptor(reportDescriptorLength);

        return new byte[]
        {
            // Configuration Descriptor (9 bytes)
            9, 0x02,
            (byte)(totalLength & 0xFF), (byte)(totalLength >> 8),
            1,                      // bNumInterfaces
            1,                      // bConfigurationValue
            0,                      // iConfiguration
            0xC0,                   // bmAttributes (Self-powered)
            50,                     // bMaxPower (100 mA)

            // Interface Descriptor (9 bytes)
            9, 0x04,
            0,                      // bInterfaceNumber
            0,                      // bAlternateSetting
            2,                      // bNumEndpoints (IN + OUT)
            0x03,                   // bInterfaceClass = HID
            0x00,                   // bInterfaceSubClass
            0x00,                   // bInterfaceProtocol
            0,                      // iInterface

            // HID Descriptor (9 bytes)
            hid[0], hid[1], hid[2], hid[3], hid[4], hid[5], hid[6], hid[7], hid[8],

            // Endpoint IN Descriptor (7 bytes)
            7, 0x05,
            EndpointIn,             // bEndpointAddress = 0x81 (EP1 IN)
            0x03,                   // bmAttributes = Interrupt
            (byte)(MaxPacketSize & 0xFF), (byte)(MaxPacketSize >> 8),
            2,                      // bInterval = 2 ms (500 Hz)

            // Endpoint OUT Descriptor (7 bytes)
            7, 0x05,
            EndpointOut,            // bEndpointAddress = 0x01 (EP1 OUT)
            0x03,                   // bmAttributes = Interrupt
            (byte)(MaxPacketSize & 0xFF), (byte)(MaxPacketSize >> 8),
            2,                      // bInterval = 2 ms
        };
    }

    public static byte[] BuildStringDescriptor(byte index, WheelModelSpec spec)
    {
        if (index == 0)
            return new byte[] { 4, 0x03, 0x09, 0x04 }; // English (US) 0x0409

        string text = index switch
        {
            1 => spec.Manufacturer,
            2 => spec.ProductString,
            3 => $"WHEELBRIDGE-{spec.ShortName}",
            _ => "WheelBridge",
        };

        byte[] utf16 = Encoding.Unicode.GetBytes(text);
        byte[] result = new byte[2 + utf16.Length];
        result[0] = (byte)result.Length;
        result[1] = 0x03; // STRING
        Buffer.BlockCopy(utf16, 0, result, 2, utf16.Length);
        return result;
    }
}
