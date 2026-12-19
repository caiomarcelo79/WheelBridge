using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Output;

namespace KalganBridge.Core.UsbIp;

/// <summary>
/// Stateless/session-scoped USB HID device logic for a virtual Logitech wheel
/// (G29, G27, G25, Driving Force GT) exposed over USB/IP.
/// </summary>
public sealed class VirtualLogitechUsbDevice
{
    private readonly HidPidFfbDecoder _pidDecoder = new();
    private readonly FfbDeviceState _ffbState = new();
    private readonly object _reportLock = new();
    private byte[] _latestInputReport;

    public VirtualLogitechUsbDevice(WheelModel model, UsbHidMode hidMode)
    {
        Model = model;
        HidMode = hidMode;
        Spec = WheelCatalog.Get(model);
        ReportDescriptor = HidReportDescriptors.Build(hidMode);
        DeviceDescriptor = UsbDescriptors.BuildDeviceDescriptor(Spec);
        ConfigurationDescriptor = UsbDescriptors.BuildConfigurationDescriptor((ushort)ReportDescriptor.Length);
        HidDescriptor = UsbDescriptors.BuildHidDescriptor((ushort)ReportDescriptor.Length);

        var neutral = new WheelOutputState
        {
            Steering = 0,
            SteeringU16 = 32768,
            Pov = -1,
        };
        _latestInputReport = LogitechReportEncoder.Encode(neutral, model, hidMode);
    }

    public WheelModel Model { get; }
    public UsbHidMode HidMode { get; }
    public WheelModelSpec Spec { get; }
    public byte[] ReportDescriptor { get; }
    public byte[] DeviceDescriptor { get; }
    public byte[] ConfigurationDescriptor { get; }
    public byte[] HidDescriptor { get; }
    public FfbDeviceState FfbState => _ffbState;

    public event Action? InputUpdated;

    public void UpdateInput(in WheelOutputState state)
    {
        byte[] encoded = LogitechReportEncoder.Encode(state, Model, HidMode);
        bool changed;
        lock (_reportLock)
        {
            changed = !_latestInputReport.AsSpan().SequenceEqual(encoded);
            _latestInputReport = encoded;
        }
        if (changed)
            InputUpdated?.Invoke();
    }

    public byte[] SnapshotInputReport()
    {
        lock (_reportLock)
            return (byte[])_latestInputReport.Clone();
    }

    /// <summary>
    /// Handles a USB Control Transfer (EP0) and returns (status, responseBytes).
    /// Status 0 = success; negative = stall (-32 = -EPIPE).
    /// </summary>
    public (int Status, byte[] Data) HandleControlTransfer(ReadOnlySpan<byte> setup, ReadOnlySpan<byte> outPayload)
    {
        if (setup.Length < 8)
            return (-32, Array.Empty<byte>());

        byte bmRequestType = setup[0];
        byte bRequest = setup[1];
        ushort wValue = (ushort)(setup[2] | (setup[3] << 8));
        ushort wIndex = (ushort)(setup[4] | (setup[5] << 8));
        ushort wLength = (ushort)(setup[6] | (setup[7] << 8));
        _ = wIndex;

        byte reqType = (byte)(bmRequestType & 0x60);
        if (reqType == 0x00) // Standard USB Request
        {
            switch (bRequest)
            {
                case 0x00: // GET_STATUS
                    return (0, Slice(new byte[] { 0x01, 0x00 }, wLength)); // Self-powered

                case 0x06: // GET_DESCRIPTOR
                    byte descType = (byte)(wValue >> 8);
                    byte descIndex = (byte)(wValue & 0xFF);
                    byte[]? desc = descType switch
                    {
                        0x01 => DeviceDescriptor,
                        0x02 => ConfigurationDescriptor,
                        0x03 => UsbDescriptors.BuildStringDescriptor(descIndex, Spec),
                        0x21 => HidDescriptor,
                        0x22 => ReportDescriptor,
                        _ => null,
                    };
                    return desc is not null ? (0, Slice(desc, wLength)) : (-32, Array.Empty<byte>());

                case 0x09: // SET_CONFIGURATION
                case 0x0B: // SET_INTERFACE
                case 0x05: // SET_ADDRESS
                    return (0, Array.Empty<byte>());
            }
        }
        else if (reqType == 0x20) // HID Class Request
        {
            byte reportType = (byte)(wValue >> 8); // 1=Input, 2=Output, 3=Feature
            byte reportId = (byte)(wValue & 0xFF);

            switch (bRequest)
            {
                case 0x01: // GET_REPORT
                    if (reportType == 1)
                    {
                        if (reportId == 0x02) // PID State Report
                            return (0, Slice(new byte[] { 0x02, 0x1E, 0x01 }, wLength));
                        return (0, Slice(SnapshotInputReport(), wLength));
                    }
                    if (reportType == 3)
                        return (0, Slice(_pidDecoder.GetFeatureReport(reportId), wLength));
                    return (0, Slice(new byte[Math.Max(1, Math.Min((int)wLength, 8))], wLength));

                case 0x02: // GET_IDLE
                    return (0, Slice(new byte[] { 0x00 }, wLength));

                case 0x09: // SET_REPORT
                    if (reportType == 3)
                        _pidDecoder.ProcessFeatureSetReport(reportId, outPayload, _ffbState);
                    else if (reportType == 2)
                        HandleOutputReport(outPayload);
                    return (0, Array.Empty<byte>());

                case 0x0A: // SET_IDLE
                case 0x0B: // SET_PROTOCOL
                    return (0, Array.Empty<byte>());
            }
        }

        return (-32, Array.Empty<byte>());
    }

    public void HandleOutputReport(ReadOnlySpan<byte> payload)
    {
        if (payload.Length == 0)
            return;

        // Logitech 7-byte commands always start with slotMask >= 0x10 or extended 0xF0..0xFE (or 0x00 prefix)
        if (payload[0] >= 0x10 || (payload.Length == 8 && payload[0] == 0x00))
        {
            LogitechFfbDecoder.ProcessReport(payload, _ffbState);
            return;
        }

        if (HidMode == UsbHidMode.StandardHidPid || (payload[0] >= 0x01 && payload[0] <= 0x0E))
            _pidDecoder.ProcessOutputReport(payload, _ffbState);
        else
            LogitechFfbDecoder.ProcessReport(payload, _ffbState);
    }

    private static byte[] Slice(byte[] full, int maxLen)
    {
        if (maxLen <= 0 || full.Length <= maxLen)
            return full;
        var res = new byte[maxLen];
        Buffer.BlockCopy(full, 0, res, 0, maxLen);
        return res;
    }
}
