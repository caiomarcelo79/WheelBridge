using System.Runtime.InteropServices;
using KalganBridge.Core.Config;
using KalganBridge.Core.Input;
using SharpDX;
using SharpDX.DirectInput;

namespace KalganBridge.Infrastructure.Input;

public sealed record WheelDeviceInfo(
    Guid InstanceGuid,
    Guid ProductGuid,
    string InstanceName,
    string ProductName,
    DeviceType Type)
{
    /// <summary>DirectInput encodes PID in the high word and VID in the low word of Data1.</summary>
    public ushort VendorId => (ushort)(BitConverter.ToUInt32(ProductGuid.ToByteArray(), 0) & 0xFFFF);
    public ushort ProductId => (ushort)(BitConverter.ToUInt32(ProductGuid.ToByteArray(), 0) >> 16);

    /// <summary>True for XInput pads (including our own ViGEm virtual pad), while preserving Xbox-branded Driving wheels like G920/TMX/Hori.</summary>
    public bool IsXboxPad =>
        (VendorId == 0x045E && ProductId is 0x028E or 0x02FF or 0x02EA or 0x0B12 or 0x0B13)
        || (Type != DeviceType.Driving && VendorId is 0x045E or 0x0000
            && InstanceName.Contains("XBOX", StringComparison.OrdinalIgnoreCase));

    /// <summary>True for vJoy virtual devices so we never capture our own virtual output.</summary>
    public bool IsVJoyDevice =>
        VendorId == 0x1234 && ProductId == 0xBEAD
        || InstanceName.Contains("vJoy", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when this is a physical Kalkan G500 (PID 2355 FFB mode or PID F201 gamepad mode).</summary>
    public bool IsKalkanG500 => VendorId == 0x11FF && ProductId is 0x2355 or 0xF201;

    public override string ToString() => $"{InstanceName} (VID {VendorId:X4} / PID {ProductId:X4}, {Type})";
}

/// <summary>Reads a DirectInput wheel by polling. Not thread-safe: use from the bridge thread.</summary>
public sealed class DirectInputWheelReader : IDisposable
{
    private readonly DirectInput _directInput = new();
    private Joystick? _joystick;
    private IntPtr _fallbackFfbHwnd;

    public WheelDeviceInfo? Device { get; private set; }
    public Joystick? Joystick => _joystick;
    public bool IsOpen => _joystick is not null;
    public bool IsExclusive { get; private set; }
    public bool WasReacquired { get; set; }

    public IReadOnlyList<WheelDeviceInfo> ListDevices(bool excludeVirtual = true)
    {
        return _directInput
            .GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
            .Select(d => new WheelDeviceInfo(d.InstanceGuid, d.ProductGuid, d.InstanceName, d.ProductName, d.Type))
            .Where(d => !d.IsXboxPad && (!excludeVirtual || !d.IsVJoyDevice))
            .ToList();
    }

    public IReadOnlyList<WheelDeviceInfo> ListDevices(
        bool excludeVirtual,
        ushort? excludeVirtualVid,
        ushort? excludeVirtualPid,
        Guid? keepInstanceGuid = null)
    {
        var list = ListDevices(excludeVirtual);
        if (excludeVirtual && excludeVirtualVid is ushort vVid && excludeVirtualPid is ushort vPid && vVid != 0 && vPid != 0)
        {
            list = list
                .Where(d => !(d.VendorId == vVid && d.ProductId == vPid && d.InstanceGuid != keepInstanceGuid))
                .ToList();
        }
        return list;
    }

    /// <summary>Picks the configured device, preferring explicit InstanceGuid, then ProductGuid/VID:PID, Kalkan G500, Driving, or any physical device.</summary>
    public WheelDeviceInfo? Resolve(DeviceSelector selector, ushort? excludeVirtualVid = null, ushort? excludeVirtualPid = null)
    {
        var devices = ListDevices();
        return ResolveFromList(devices, selector, excludeVirtualVid, excludeVirtualPid);
    }

    /// <summary>Backward-compatible overload when USB/IP active status is passed as bool.</summary>
    public WheelDeviceInfo? Resolve(DeviceSelector selector, bool usbIpActive)
    {
        var devices = ListDevices();
        if (usbIpActive)
        {
            devices = devices
                .Where(d => d.IsKalkanG500 || d.VendorId != 0x046D || d.InstanceGuid == selector.InstanceGuid)
                .ToList();
        }
        return ResolveFromList(devices, selector, null, null);
    }

    public static WheelDeviceInfo? ResolveFromList(
        IReadOnlyList<WheelDeviceInfo> devices,
        DeviceSelector selector,
        ushort? excludeVirtualVid = null,
        ushort? excludeVirtualPid = null)
    {
        var filtered = devices;
        if (excludeVirtualVid is ushort vVid && excludeVirtualPid is ushort vPid && vVid != 0 && vPid != 0)
        {
            // Never grab our own currently attached USB/IP virtual wheel, while still allowing physical Logitech wheels of a different PID
            // or explicitly selected InstanceGuid.
            filtered = devices
                .Where(d => !(d.VendorId == vVid && d.ProductId == vPid && d.InstanceGuid != selector.InstanceGuid))
                .ToList();
        }

        if (selector.InstanceGuid is Guid ig && ig != Guid.Empty)
        {
            var exact = filtered.FirstOrDefault(d => d.InstanceGuid == ig);
            if (exact is not null)
                return exact;
        }

        if (selector.ProductGuid is Guid pg && pg != Guid.Empty)
        {
            var match = filtered.FirstOrDefault(d => d.ProductGuid == pg)
                        ?? filtered.FirstOrDefault(d => !string.IsNullOrWhiteSpace(selector.InstanceName) && d.InstanceName == selector.InstanceName);
            if (match is not null)
                return match;
        }

        if (selector.VendorId is ushort vid && selector.ProductId is ushort pid && vid != 0 && pid != 0)
        {
            var vidPidMatch = filtered.FirstOrDefault(d => d.VendorId == vid && d.ProductId == pid);
            if (vidPidMatch is not null)
                return vidPidMatch;
        }

        // Prefer physical Kalkan G500 in PC FFB mode (VID 11FF / PID 2355)
        return filtered.FirstOrDefault(d => d.VendorId == 0x11FF && d.ProductId == 0x2355)
            ?? filtered.FirstOrDefault(d => !string.IsNullOrEmpty(selector.InstanceName) &&
                                           d.InstanceName.Contains(selector.InstanceName, StringComparison.OrdinalIgnoreCase))
            ?? filtered.FirstOrDefault(d => d.Type == DeviceType.Driving)
            ?? filtered.FirstOrDefault(d => d.IsKalkanG500)
            ?? filtered.FirstOrDefault();
    }

    /// <param name="windowHandle">Top-level window; required for exclusive mode (force feedback).</param>
    public bool TryOpen(WheelDeviceInfo device, IntPtr windowHandle)
    {
        Close();
        try
        {
            var joystick = new Joystick(_directInput, device.InstanceGuid);
            IsExclusive = false;

            IntPtr ffbHwnd = EnsureFallbackFfbWindow();
            IntPtr primaryHwnd = windowHandle != IntPtr.Zero ? windowHandle : ffbHwnd;

            if (primaryHwnd != IntPtr.Zero)
            {
                try
                {
                    joystick.SetCooperativeLevel(primaryHwnd, CooperativeLevel.Exclusive | CooperativeLevel.Background);
                    joystick.Acquire();
                    IsExclusive = true;
                }
                catch (SharpDXException)
                {
                    if (ffbHwnd != IntPtr.Zero && ffbHwnd != primaryHwnd)
                    {
                        try
                        {
                            joystick.SetCooperativeLevel(ffbHwnd, CooperativeLevel.Exclusive | CooperativeLevel.Background);
                            joystick.Acquire();
                            IsExclusive = true;
                        }
                        catch (SharpDXException)
                        {
                            joystick.SetCooperativeLevel(primaryHwnd, CooperativeLevel.NonExclusive | CooperativeLevel.Background);
                            joystick.Acquire();
                            IsExclusive = false;
                        }
                    }
                    else
                    {
                        joystick.SetCooperativeLevel(primaryHwnd, CooperativeLevel.NonExclusive | CooperativeLevel.Background);
                        joystick.Acquire();
                        IsExclusive = false;
                    }
                }
            }
            else
            {
                joystick.Acquire();
            }

            try { joystick.Properties.DeadZone = 0; } catch (SharpDXException) { }
            try { joystick.Properties.Saturation = 10000; } catch (SharpDXException) { }
            _joystick = joystick;
            Device = device;
            return true;
        }
        catch (SharpDXException)
        {
            Close();
            return false;
        }
    }

    private IntPtr EnsureFallbackFfbWindow()
    {
        if (_fallbackFfbHwnd != IntPtr.Zero)
            return _fallbackFfbHwnd;
        try
        {
            // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE (0x08000080), WS_POPUP | WS_VISIBLE (0x90000000) offscreen
            _fallbackFfbHwnd = CreateWindowEx(
                0x08000080, "STATIC", "KalganBridgeFfbHost",
                unchecked((int)0x90000000), -32000, -32000, 1, 1,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            _fallbackFfbHwnd = IntPtr.Zero;
        }
        return _fallbackFfbHwnd;
    }

    /// <summary>Polls the device into <paramref name="state"/>. Returns false if the device was lost.</summary>
    public bool TryRead(RawInputState state)
    {
        if (_joystick is null)
            return false;
        try
        {
            _joystick.Poll();
            var js = _joystick.GetCurrentState();
            state.Axes[(int)AxisId.X] = js.X;
            state.Axes[(int)AxisId.Y] = js.Y;
            state.Axes[(int)AxisId.Z] = js.Z;
            state.Axes[(int)AxisId.RotationX] = js.RotationX;
            state.Axes[(int)AxisId.RotationY] = js.RotationY;
            state.Axes[(int)AxisId.RotationZ] = js.RotationZ;
            state.Axes[(int)AxisId.Slider0] = js.Sliders.Length > 0 ? js.Sliders[0] : 0;
            state.Axes[(int)AxisId.Slider1] = js.Sliders.Length > 1 ? js.Sliders[1] : 0;
            Array.Copy(js.Buttons, state.Buttons, Math.Min(js.Buttons.Length, state.Buttons.Length));
            for (int i = 0; i < state.Povs.Length && i < js.PointOfViewControllers.Length; i++)
                state.Povs[i] = js.PointOfViewControllers[i];
            return true;
        }
        catch (SharpDXException)
        {
            try
            {
                _joystick.Acquire();
                WasReacquired = true;
                return true;
            }
            catch (SharpDXException)
            {
                Close();
                return false;
            }
        }
    }

    public void Close()
    {
        if (_joystick is not null)
        {
            try { _joystick.Unacquire(); } catch (SharpDXException) { }
            _joystick.Dispose();
            _joystick = null;
        }
        Device = null;
        IsExclusive = false;
    }

    public void Dispose()
    {
        Close();
        if (_fallbackFfbHwnd != IntPtr.Zero)
        {
            try { DestroyWindow(_fallbackFfbHwnd); } catch { }
            _fallbackFfbHwnd = IntPtr.Zero;
        }
        _directInput.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int exStyle, string className, string windowName, int style,
        int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);
}
