using KalganBridge.Core.Config;

namespace KalganBridge.Core.UsbIp;

/// <summary>
/// Generates USB HID Report Descriptors for simulated Logitech wheels in either:
/// 1. <see cref="UsbHidMode.LogitechNative"/>: clean joystick + 7-byte Logitech FFB vendor output.
/// 2. <see cref="UsbHidMode.StandardHidPid"/>: full USB HID PID 1.01 descriptor recognized by Windows native pid.dll.
/// </summary>
public static class HidReportDescriptors
{
    public const int LogitechNativeInputLength = 9;
    public const int StandardHidPidInputLength = 10;

    public static byte[] Build(UsbHidMode mode) => mode switch
    {
        UsbHidMode.LogitechNative => BuildLogitechNativeDescriptor(),
        UsbHidMode.StandardHidPid => BuildStandardHidPidDescriptor(),
        _ => BuildStandardHidPidDescriptor(),
    };

    public static byte[] BuildLogitechNativeDescriptor() => new byte[]
    {
        0x05, 0x01,       // Usage Page (Generic Desktop)
        0x09, 0x04,       // Usage (Joystick)
        0xA1, 0x01,       // Collection (Application)

        // Steering X (16-bit 0..65535)
        0x05, 0x01,       //   Usage Page (Generic Desktop)
        0x09, 0x30,       //   Usage (X)
        0x15, 0x00,       //   Logical Minimum (0)
        0x27, 0xFF, 0xFF, 0x00, 0x00, // Logical Maximum (65535)
        0x75, 0x10,       //   Report Size (16)
        0x95, 0x01,       //   Report Count (1)
        0x81, 0x02,       //   Input (Data,Var,Abs)

        // Throttle / Clutch (Y), Pedal 2 (Z), Brake (Rz) - separate Report Count (1) items
        // so Windows hidparse.sys preserves exact ValueCaps axis order [0=X, 1=Y, 2=Z, 3=Rz].
        0x09, 0x31,       //   Usage (Y) -> Axis 1
        0x15, 0x00,       //   Logical Minimum (0)
        0x26, 0xFF, 0x00, //   Logical Maximum (255)
        0x75, 0x08,       //   Report Size (8)
        0x95, 0x01,       //   Report Count (1)
        0x81, 0x02,       //   Input (Data,Var,Abs)

        0x09, 0x32,       //   Usage (Z) -> Axis 2
        0x75, 0x08,       //   Report Size (8)
        0x95, 0x01,       //   Report Count (1)
        0x81, 0x02,       //   Input (Data,Var,Abs)

        0x09, 0x35,       //   Usage (Rz) -> Axis 3
        0x75, 0x08,       //   Report Size (8)
        0x95, 0x01,       //   Report Count (1)
        0x81, 0x02,       //   Input (Data,Var,Abs)

        // Hat Switch (4 bits, 0..7)
        0x09, 0x39,       //   Usage (Hat switch)
        0x15, 0x00,       //   Logical Minimum (0)
        0x25, 0x07,       //   Logical Maximum (7)
        0x35, 0x00,       //   Physical Minimum (0)
        0x46, 0x3B, 0x01, //   Physical Maximum (315)
        0x65, 0x14,       //   Unit (Eng Rot:Angular Pos)
        0x75, 0x04,       //   Report Size (4)
        0x95, 0x01,       //   Report Count (1)
        0x81, 0x42,       //   Input (Data,Var,Abs,Null)

        // 28 Buttons (28 bits -> completes byte 5 high nibble + bytes 6..8)
        0x05, 0x09,       //   Usage Page (Button)
        0x19, 0x01,       //   Usage Minimum (Button 1)
        0x29, 0x1C,       //   Usage Maximum (Button 28)
        0x15, 0x00,       //   Logical Minimum (0)
        0x25, 0x01,       //   Logical Maximum (1)
        0x65, 0x00,       //   Unit (None)
        0x75, 0x01,       //   Report Size (1)
        0x95, 0x1C,       //   Report Count (28)
        0x81, 0x02,       //   Input (Data,Var,Abs)

        // Logitech 7-byte Vendor Output Report (FFB + 0xF8 Extended commands)
        0x06, 0x00, 0xFF, //   Usage Page (Vendor Defined 0xFF00)
        0x09, 0x01,       //   Usage (0x01)
        0x15, 0x00,       //   Logical Minimum (0)
        0x26, 0xFF, 0x00, //   Logical Maximum (255)
        0x75, 0x08,       //   Report Size (8)
        0x95, 0x07,       //   Report Count (7)
        0x91, 0x02,       //   Output (Data,Var,Abs)

        0xC0              // End Collection
    };

    public static byte[] BuildStandardHidPidDescriptor()
    {
        return new byte[]
        {
            0x05, 0x01,                   // Usage Page (Generic Desktop)
            0x09, 0x04,                   // Usage (Joystick)
            0xA1, 0x01,                   // Collection (Application) -> Col 0
            0x85, 0x01,                   //   Report ID (1)

            // Col 1: Pointer Physical Collection (Steering X + Throttle Y)
            0x09, 0x01,                   //   Usage (Pointer)
            0xA1, 0x00,                   //   Collection (Physical) -> Col 1
            // Steering X (16-bit 0..65535)
            0x09, 0x30,                   //     Usage (X)
            0x15, 0x00,                   //     Logical Minimum (0)
            0x27, 0xFF, 0xFF, 0x00, 0x00, //     Logical Maximum (65535)
            0x35, 0x00,                   //     Physical Minimum (0)
            0x47, 0xFF, 0xFF, 0x00, 0x00, //     Physical Maximum (65535)
            0x75, 0x10,                   //     Report Size (16)
            0x95, 0x01,                   //     Report Count (1)
            0x81, 0x02,                   //     Input (Data,Var,Abs)
            // Throttle Y (8-bit 0..255)
            0x09, 0x31,                   //     Usage (Y)
            0x26, 0xFF, 0x00,             //     Logical Maximum (255)
            0x46, 0xFF, 0x00,             //     Physical Maximum (255)
            0x75, 0x08,                   //     Report Size (8)
            0x95, 0x01,                   //     Report Count (1)
            0x81, 0x02,                   //     Input (Data,Var,Abs)
            0xC0,                         //   End Collection (Physical)

            // Pedal 2 (Z -> Axis 2) and Brake (Rz -> Axis 3) as separate Report Count (1) items
            // so Windows hidparse.sys preserves exact ValueCaps axis order [0=X, 1=Y, 2=Z, 3=Rz].
            0x09, 0x32,                   //   Usage (Z) -> Axis 2
            0x15, 0x00,
            0x26, 0xFF, 0x00,
            0x35, 0x00,
            0x46, 0xFF, 0x00,
            0x75, 0x08,
            0x95, 0x01,
            0x81, 0x02,                   //   Input (Data,Var,Abs)

            0x09, 0x35,                   //   Usage (Rz) -> Axis 3
            0x75, 0x08,
            0x95, 0x01,
            0x81, 0x02,                   //   Input (Data,Var,Abs)

            // Hat switch (4-bit 0..7, Null=8)
            0x09, 0x39,                   //   Usage (Hat switch)
            0x15, 0x00,
            0x25, 0x07,
            0x35, 0x00,
            0x46, 0x3B, 0x01,
            0x65, 0x14,
            0x75, 0x04,
            0x95, 0x01,
            0x81, 0x42,                   //   Input (Data,Var,Abs,Null)

            // 28 Buttons (28 bits)
            0x65, 0x00,
            0x05, 0x09,                   //   Usage Page (Button)
            0x19, 0x01,                   //   Usage Minimum (Button 1)
            0x29, 0x1C,                   //   Usage Maximum (Button 28)
            0x15, 0x00,
            0x25, 0x01,
            0x35, 0x00,
            0x45, 0x01,
            0x75, 0x01,
            0x95, 0x1C,
            0x81, 0x02,                   //   Input (Data,Var,Abs)

            // =========================================================================
            // USB HID PID 1.01 Force Feedback Descriptor (Direct child of Col 0)
            // Matches Microsoft pid.dll / KalkanG500 validated descriptor
            // =========================================================================
            0x05, 0x0F,                   //   Usage Page (Physical Interface Device 0x0F)

            // Col 2: PID State Report (Input Report ID 2)
            0x09, 0x92,                   //   Usage (PID State Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 2
            0x85, 0x02,                   //     Report ID (2)
            0x09, 0x9F,                   //     Usage (Device Paused)
            0x09, 0xA0,                   //     Usage (Actuators Enabled)
            0x09, 0xA4,                   //     Usage (Safety Switch)
            0x09, 0xA5,                   //     Usage (Actuator Override Switch)
            0x09, 0xA6,                   //     Usage (Actuator Power)
            0x15, 0x00, 0x25, 0x01,
            0x35, 0x00, 0x45, 0x01,
            0x75, 0x01, 0x95, 0x05,
            0x81, 0x02,                   //     Input (Data,Var,Abs)
            0x95, 0x03,
            0x81, 0x03,                   //     Input (Const) - 3 bits pad
            0x09, 0x94,                   //     Usage (Effect Playing)
            0x95, 0x01,
            0x81, 0x02,                   //     Input (Data,Var,Abs)
            0x09, 0x22,                   //     Usage (Effect Block Index)
            0x15, 0x01, 0x25, 0x28,
            0x35, 0x01, 0x45, 0x28,
            0x75, 0x07, 0x95, 0x01,
            0x81, 0x02,                   //     Input (Data,Var,Abs)
            0xC0,                         //   End Collection (PID State Report)

            // Col 3: Set Effect Report (Output Report ID 1)
            0x09, 0x21,                   //   Usage (Set Effect Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 3
            0x85, 0x01,                   //     Report ID (1)
            0x09, 0x22,                   //     Usage (Effect Block Index)
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,                   //     Output (Data,Var,Abs) -> Byte 1
            0x09, 0x25,                   //     Usage (Effect Type)
            0xA1, 0x02,                   //     Collection (Logical) -> Col 4
            0x09, 0x26,                   //       ET Constant Force (1)
            0x09, 0x27,                   //       ET Ramp (2)
            0x09, 0x30,                   //       ET Square (3)
            0x09, 0x31,                   //       ET Sine (4)
            0x09, 0x32,                   //       ET Triangle (5)
            0x09, 0x33,                   //       ET Sawtooth Up (6)
            0x09, 0x34,                   //       ET Sawtooth Down (7)
            0x09, 0x40,                   //       ET Spring (8)
            0x09, 0x41,                   //       ET Damper (9)
            0x09, 0x42,                   //       ET Inertia (10)
            0x09, 0x43,                   //       ET Friction (11)
            0x09, 0x28,                   //       ET Custom Force Data (12)
            0x25, 0x0C,
            0x15, 0x01,
            0x35, 0x01, 0x45, 0x0C,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x00,                   //       Output (Data,Array,Abs) -> Byte 2
            0xC0,                         //     End Collection (Effect Type)
            0x09, 0x50,                   //     Usage (Duration)
            0x09, 0x54,                   //     Usage (Trigger Repeat Interval)
            0x09, 0x51,                   //     Usage (Sample Period)
            0x15, 0x00, 0x26, 0xFF, 0x7F,
            0x35, 0x00, 0x46, 0xFF, 0x7F,
            0x66, 0x03, 0x10,             //     Unit (Eng Lin:Time)
            0x55, 0xFD,                   //     Unit Exponent (-3)
            0x75, 0x10, 0x95, 0x03,
            0x91, 0x02,                   //     Output (Data,Var,Abs) -> Bytes 3..8
            0x55, 0x00, 0x65, 0x00,
            0x09, 0x52,                   //     Usage (Gain)
            0x15, 0x00, 0x26, 0xFF, 0x00,
            0x35, 0x00, 0x46, 0x10, 0x27,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,                   //     Output (Data,Var,Abs) -> Byte 9
            0x09, 0x53,                   //     Usage (Trigger Button)
            0x15, 0x01, 0x25, 0x1C,
            0x35, 0x01, 0x45, 0x1C,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,                   //     Output (Data,Var,Abs) -> Byte 10
            0x09, 0x55,                   //     Usage (Axes Enable)
            0xA1, 0x02,                   //     Collection (Logical) -> Col 5 (CRITICAL FOR ForceFeedbackActuator!)
            0x05, 0x01,                   //       Usage Page (Generic Desktop)
            0x09, 0x30,                   //       Usage (X)
            0x09, 0x31,                   //       Usage (Y)
            0x15, 0x00, 0x25, 0x01,
            0x75, 0x01, 0x95, 0x02,
            0x91, 0x02,                   //       Output (Data,Var,Abs) - 2 bits (X, Y)
            0xC0,                         //     End Collection (Axes Enable)
            0x05, 0x0F,                   //     Usage Page (PID)
            0x09, 0x56,                   //     Usage (Direction Enable)
            0x95, 0x01,
            0x91, 0x02,                   //     Output (Data,Var,Abs) - 1 bit
            0x95, 0x05,
            0x91, 0x03,                   //     Output (Const) - 5 bits pad -> Byte 11
            0x09, 0x57,                   //     Usage (Direction)
            0xA1, 0x02,                   //     Collection (Logical) -> Col 6
            0x05, 0x0A,                   //       Usage Page (Ordinal)
            0x09, 0x01,                   //       Usage (Instance 1)
            0x09, 0x02,                   //       Usage (Instance 2)
            0x65, 0x14,                   //       Unit (Eng Rot:Angular Pos)
            0x55, 0xFE,                   //       Unit Exponent (-2)
            0x15, 0x00, 0x26, 0xFF, 0x00,
            0x35, 0x00, 0x47, 0x9F, 0x8C, 0x00, 0x00,
            0x75, 0x08, 0x95, 0x02,
            0x91, 0x02,                   //       Output (Data,Var,Abs) -> Bytes 12..13
            0x55, 0x00, 0x65, 0x00,
            0xC0,                         //     End Collection (Direction)
            0x05, 0x0F,                   //     Usage Page (PID)
            0x09, 0x58,                   //     Usage (Type Specific Block Offset)
            0xA1, 0x02,                   //     Collection (Logical) -> Col 7
            0x05, 0x0A,                   //       Usage Page (Ordinal)
            0x09, 0x01,                   //       Usage (Instance 1)
            0x09, 0x02,                   //       Usage (Instance 2)
            0x15, 0x00, 0x26, 0xFD, 0x7F,
            0x35, 0x00, 0x46, 0xFD, 0x7F,
            0x75, 0x10, 0x95, 0x02,
            0x91, 0x02,                   //       Output (Data,Var,Abs) -> Bytes 14..17
            0xC0,                         //     End Collection (Type Specific Block Offset)
            0xC0,                         //   End Collection (Set Effect Report)

            // Col 8: Set Envelope Report (Output Report ID 2)
            0x05, 0x0F,
            0x09, 0x5A,                   //   Usage (Set Envelope Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 8
            0x85, 0x02,                   //     Report ID (2)
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,
            0x09, 0x5B,                   //     Usage (Attack Level)
            0x09, 0x5D,                   //     Usage (Fade Level)
            0x15, 0x00, 0x26, 0x10, 0x27,
            0x35, 0x00, 0x46, 0x10, 0x27,
            0x75, 0x10, 0x95, 0x02,
            0x91, 0x02,
            0x09, 0x5C,                   //     Usage (Attack Time)
            0x09, 0x5E,                   //     Usage (Fade Time)
            0x66, 0x03, 0x10, 0x55, 0xFD,
            0x26, 0xFF, 0x7F,
            0x46, 0xFF, 0x7F,
            0x75, 0x20, 0x95, 0x02,
            0x91, 0x02,
            0x55, 0x00, 0x65, 0x00,
            0xC0,

            // Col 9: Set Condition Report (Output Report ID 3)
            0x09, 0x5F,                   //   Usage (Set Condition Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 9
            0x85, 0x03,                   //     Report ID (3)
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,                   //     Byte 1: Effect Block Index
            0x09, 0x23,                   //     Usage (Parameter Block Offset)
            0x15, 0x00, 0x25, 0x03,
            0x35, 0x00, 0x45, 0x03,
            0x75, 0x04, 0x95, 0x01,
            0x91, 0x02,
            0x09, 0x58,                   //     Usage (Type Specific Block Offset)
            0xA1, 0x02,                   //     Collection (Logical) -> Col 10
            0x05, 0x0A,
            0x09, 0x01, 0x09, 0x02,
            0x75, 0x02, 0x95, 0x02,
            0x91, 0x02,                   //     Completes Byte 2
            0xC0,
            0x05, 0x0F,
            0x09, 0x60,                   //     CP Offset
            0x09, 0x61,                   //     Positive Coefficient
            0x09, 0x62,                   //     Negative Coefficient
            0x16, 0xF0, 0xD8, 0x26, 0x10, 0x27, // -10000..10000
            0x36, 0xF0, 0xD8, 0x46, 0x10, 0x27,
            0x75, 0x10, 0x95, 0x03,
            0x91, 0x02,                   //     Bytes 3..8
            0x09, 0x63,                   //     Positive Saturation
            0x09, 0x64,                   //     Negative Saturation
            0x09, 0x65,                   //     Dead Band
            0x15, 0x00, 0x26, 0x10, 0x27, // 0..10000
            0x35, 0x00, 0x46, 0x10, 0x27,
            0x75, 0x10, 0x95, 0x03,
            0x91, 0x02,                   //     Bytes 9..14
            0xC0,

            // Col 11: Set Periodic Report (Output Report ID 4)
            0x09, 0x6E,                   //   Usage (Set Periodic Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 11
            0x85, 0x04,                   //     Report ID (4)
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,                   //     Byte 1
            0x09, 0x70,                   //     Magnitude (0..10000)
            0x15, 0x00, 0x26, 0x10, 0x27,
            0x35, 0x00, 0x46, 0x10, 0x27,
            0x75, 0x10, 0x95, 0x01,
            0x91, 0x02,                   //     Bytes 2..3
            0x09, 0x6F,                   //     Offset (-10000..10000)
            0x16, 0xF0, 0xD8, 0x26, 0x10, 0x27,
            0x36, 0xF0, 0xD8, 0x46, 0x10, 0x27,
            0x75, 0x10, 0x95, 0x01,
            0x91, 0x02,                   //     Bytes 4..5
            0x09, 0x71,                   //     Phase (0..35999)
            0x65, 0x14, 0x55, 0xFE,
            0x15, 0x00, 0x27, 0x9F, 0x8C, 0x00, 0x00,
            0x35, 0x00, 0x47, 0x9F, 0x8C, 0x00, 0x00,
            0x75, 0x10, 0x95, 0x01,
            0x91, 0x02,                   //     Bytes 6..7
            0x09, 0x72,                   //     Period (32-bit)
            0x66, 0x03, 0x10, 0x55, 0xFD,
            0x26, 0xFF, 0x7F,
            0x46, 0xFF, 0x7F,
            0x75, 0x20, 0x95, 0x01,
            0x91, 0x02,                   //     Bytes 8..11
            0x55, 0x00, 0x65, 0x00,
            0xC0,

            // Col 12: Set Constant Force Report (Output Report ID 5)
            0x09, 0x73,                   //   Usage (Set Constant Force Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 12
            0x85, 0x05,                   //     Report ID (5)
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,                   //     Byte 1
            0x09, 0x70,                   //     Magnitude (-10000..10000)
            0x16, 0xF0, 0xD8, 0x26, 0x10, 0x27,
            0x36, 0xF0, 0xD8, 0x46, 0x10, 0x27,
            0x75, 0x10, 0x95, 0x01,
            0x91, 0x02,                   //     Bytes 2..3
            0xC0,

            // Col 13: Set Ramp Force Report (Output Report ID 6)
            0x09, 0x74,                   //   Usage (Set Ramp Force Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 13
            0x85, 0x06,                   //     Report ID (6)
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,
            0x09, 0x75,                   //     Ramp Start
            0x09, 0x76,                   //     Ramp End
            0x16, 0xF0, 0xD8, 0x26, 0x10, 0x27,
            0x36, 0xF0, 0xD8, 0x46, 0x10, 0x27,
            0x75, 0x10, 0x95, 0x02,
            0x91, 0x02,
            0xC0,

            // Col 14: Custom Force Data Report (Output Report ID 7)
            0x09, 0x68,
            0xA1, 0x02,
            0x85, 0x07,
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,
            0x09, 0x6C,
            0x15, 0x00, 0x26, 0x10, 0x27,
            0x35, 0x00, 0x46, 0x10, 0x27,
            0x75, 0x10, 0x95, 0x01,
            0x91, 0x02,
            0x09, 0x69,
            0x15, 0x81, 0x25, 0x7F,
            0x35, 0x00, 0x46, 0xFF, 0x00,
            0x75, 0x08, 0x95, 0x0C,
            0x92, 0x02, 0x01,
            0xC0,

            // Col 15: Download Force Sample (Output Report ID 8)
            0x09, 0x66,
            0xA1, 0x02,
            0x85, 0x08,
            0x05, 0x01,
            0x09, 0x30, 0x09, 0x31,
            0x15, 0x81, 0x25, 0x7F,
            0x35, 0x00, 0x46, 0xFF, 0x00,
            0x75, 0x08, 0x95, 0x02,
            0x91, 0x02,
            0xC0,

            // Col 16: Effect Operation Report (Output Report ID 10)
            0x05, 0x0F,
            0x09, 0x77,                   //   Usage (Effect Operation Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 16
            0x85, 0x0A,                   //     Report ID (10)
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,                   //     Byte 1: Effect Block Index
            0x09, 0x78,                   //     Usage (Effect Operation)
            0xA1, 0x02,                   //     Collection (Logical) -> Col 17
            0x09, 0x79,                   //       Op Effect Start (1)
            0x09, 0x7A,                   //       Op Effect Start Solo (2)
            0x09, 0x7B,                   //       Op Effect Stop (3)
            0x15, 0x01, 0x25, 0x03,
            0x35, 0x01, 0x45, 0x03,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x00,                   //     Byte 2: Array
            0xC0,
            0x09, 0x7C,                   //     Usage (Loop Count)
            0x15, 0x00, 0x26, 0xFF, 0x00,
            0x35, 0x00, 0x46, 0xFF, 0x00,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,                   //     Byte 3
            0xC0,

            // Col 18: PID Block Free Report (Output Report ID 11)
            0x09, 0x90,                   //   Usage (PID Block Free Report)
            0xA1, 0x02,
            0x85, 0x0B,                   //     Report ID (11)
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,
            0xC0,

            // Col 19: PID Device Control (Output Report ID 12)
            0x09, 0x96,                   //   Usage (PID Device Control)
            0xA1, 0x02,
            0x85, 0x0C,                   //     Report ID (12)
            0x09, 0x97,                   //     DC Enable Actuators (1)
            0x09, 0x98,                   //     DC Disable Actuators (2)
            0x09, 0x99,                   //     DC Stop All Effects (3)
            0x09, 0x9A,                   //     DC Device Reset (4)
            0x09, 0x9B,                   //     DC Device Pause (5)
            0x09, 0x9C,                   //     DC Device Continue (6)
            0x15, 0x01, 0x25, 0x06,
            0x35, 0x01, 0x45, 0x06,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x00,
            0xC0,

            // Col 20: Device Gain Report (Output Report ID 13)
            0x09, 0x7D,                   //   Usage (Device Gain Report)
            0xA1, 0x02,
            0x85, 0x0D,                   //     Report ID (13)
            0x09, 0x7E,                   //     Usage (Device Gain)
            0x15, 0x00, 0x26, 0xFF, 0x00,
            0x35, 0x00, 0x46, 0x10, 0x27,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,
            0xC0,

            // Col 21: Set Custom Force Report (Output Report ID 14)
            0x09, 0x6B,
            0xA1, 0x02,
            0x85, 0x0E,
            0x09, 0x22,
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,
            0x09, 0x6D,
            0x15, 0x00, 0x26, 0xFF, 0x00,
            0x35, 0x00, 0x46, 0xFF, 0x00,
            0x75, 0x08, 0x95, 0x01,
            0x91, 0x02,
            0x09, 0x51,
            0x66, 0x03, 0x10, 0x55, 0xFD,
            0x15, 0x00, 0x26, 0xFF, 0x7F,
            0x35, 0x00, 0x46, 0xFF, 0x7F,
            0x75, 0x10, 0x95, 0x01,
            0x91, 0x02,
            0x55, 0x00, 0x65, 0x00,
            0xC0,

            // Col 22: Create New Effect Report (Feature Report ID 5)
            0x09, 0xAB,                   //   Usage (Create New Effect Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 22
            0x85, 0x05,                   //     Report ID (5)
            0x09, 0x25,                   //     Usage (Effect Type)
            0xA1, 0x02,                   //     Collection (Logical) -> Col 23
            0x09, 0x26, 0x09, 0x27, 0x09, 0x30, 0x09, 0x31, 0x09, 0x32,
            0x09, 0x33, 0x09, 0x34, 0x09, 0x40, 0x09, 0x41, 0x09, 0x42,
            0x09, 0x43, 0x09, 0x28,
            0x25, 0x0C,
            0x15, 0x01,
            0x35, 0x01, 0x45, 0x0C,
            0x75, 0x08, 0x95, 0x01,
            0xB1, 0x00,                   //     Feature (Data,Array,Abs)
            0xC0,
            0x05, 0x01,
            0x09, 0x3B,                   //     Usage (Byte Count)
            0x15, 0x00, 0x26, 0xFF, 0x01,
            0x35, 0x00, 0x46, 0xFF, 0x01,
            0x75, 0x0A, 0x95, 0x01,
            0xB1, 0x02,                   //     Feature (Data,Var,Abs) - 10 bits
            0x75, 0x06,
            0xB1, 0x03,                   //     Feature (Const) - 6 bits pad
            0xC0,

            // Col 24: PID Block Load Report (Feature Report ID 6)
            0x05, 0x0F,
            0x09, 0x89,                   //   Usage (PID Block Load Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 24
            0x85, 0x06,                   //     Report ID (6)
            0x09, 0x22,                   //     Usage (Effect Block Index)
            0x15, 0x01, 0x25, 0x0E,
            0x35, 0x01, 0x45, 0x0E,
            0x75, 0x08, 0x95, 0x01,
            0xB1, 0x02,
            0x09, 0x8B,                   //     Usage (Block Load Status)
            0xA1, 0x02,                   //     Collection (Logical) -> Col 25
            0x09, 0x8C,                   //       Block Load Success (1)
            0x09, 0x8D,                   //       Block Load Full (2)
            0x09, 0x8E,                   //       Block Load Error (3)
            0x25, 0x03,
            0x15, 0x01,
            0x35, 0x01, 0x45, 0x03,
            0x75, 0x08, 0x95, 0x01,
            0xB1, 0x00,
            0xC0,
            0x09, 0xAC,                   //     Usage (RAM Pool Available)
            0x15, 0x00,
            0x27, 0xFF, 0xFF, 0x00, 0x00,
            0x35, 0x00,
            0x47, 0xFF, 0xFF, 0x00, 0x00,
            0x75, 0x10, 0x95, 0x01,
            0xB1, 0x00,
            0xC0,

            // Col 26: PID Pool Report (Feature Report ID 7)
            0x09, 0x7F,                   //   Usage (PID Pool Report)
            0xA1, 0x02,                   //   Collection (Logical) -> Col 26
            0x85, 0x07,                   //     Report ID (7)
            0x09, 0x80,                   //     Usage (RAM Pool Size)
            0x15, 0x00,
            0x27, 0xFF, 0xFF, 0x00, 0x00,
            0x35, 0x00,
            0x47, 0xFF, 0xFF, 0x00, 0x00,
            0x75, 0x10, 0x95, 0x01,
            0xB1, 0x02,
            0x09, 0x83,                   //     Usage (Simultaneous Effects Max)
            0x26, 0xFF, 0x00,
            0x46, 0xFF, 0x00,
            0x75, 0x08, 0x95, 0x01,
            0xB1, 0x02,
            0x09, 0xA9,                   //     Usage (Device Managed Pool)
            0x09, 0xAA,                   //     Usage (Shared Parameter Blocks)
            0x75, 0x01, 0x95, 0x02,
            0xB1, 0x02,
            0x75, 0x06, 0x95, 0x01,
            0xB1, 0x03,
            0xC0,

            0xC0                          // End Collection (Application)
        };
    }
}
