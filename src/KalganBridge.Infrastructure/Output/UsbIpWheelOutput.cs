using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Output;
using KalganBridge.Core.UsbIp;
using KalganBridge.Infrastructure.SystemTools;
using Microsoft.Win32;

namespace KalganBridge.Infrastructure.Output;

/// <summary>
/// Virtual USB Logitech steering wheel backend powered by the embedded USB/IP v1.1.1 TCP server
/// and usbip-win2 client driver.
/// </summary>
public sealed class UsbIpWheelOutput : IOutputBackend
{
    private VirtualLogitechUsbDevice? _device;
    private UsbIpServer? _server;
    private WheelModel _activeModel;
    private UsbHidMode _activeHidMode;
    private bool _didAttach;
    private bool _lastAttachedState;

    public OutputBackendKind Kind => OutputBackendKind.UsbIpLogitech;
    public bool IsConnected => _server is { IsListening: true } && !IsDriverMissing;
    public bool IsDriverMissing { get; private set; }
    public string StatusText { get; private set; } = "Desconectado";
    public string DownloadUrl => UsbIpCliHelper.DownloadUrl;

    public void Connect(BridgeProfile profile)
    {
        WheelModel model = profile.TargetWheel is WheelModel.Xbox360 or WheelModel.DirectInputGenericWheel
            ? WheelModel.LogitechG29
            : profile.TargetWheel;
        UsbHidMode effectiveHidMode = WheelCatalog.IsThrustmaster(model)
            ? UsbHidMode.StandardHidPid
            : profile.UsbHidMode;
        var spec = WheelCatalog.Get(model);

        if (_server is { IsListening: true }
            && _device is not null
            && _activeModel == model
            && _activeHidMode == effectiveHidMode)
        {
            IsDriverMissing = !UsbIpCliHelper.IsInstalled();
            if (!IsDriverMissing && !_server.IsClientAttached && profile.AutoAttachUsbIp)
            {
                TryAttach(spec, effectiveHidMode);
            }
            else
            {
                UpdateStatusText(spec, effectiveHidMode);
            }
            return;
        }

        Disconnect();

        try
        {
            EnsureDirectInputFfbRegistry(spec);

            _device = new VirtualLogitechUsbDevice(model, effectiveHidMode);
            _server = new UsbIpServer(_device, UsbIpProtocol.DefaultPort);
            _server.Start();
            _activeModel = model;
            _activeHidMode = effectiveHidMode;
            _lastAttachedState = false;

            if (!UsbIpCliHelper.IsInstalled())
            {
                IsDriverMissing = true;
                StatusText = "usbip-win2 não instalado (servidor USB/IP ouvindo em 127.0.0.1:3240)";
                return;
            }

            IsDriverMissing = false;
            if (profile.AutoAttachUsbIp)
            {
                TryAttach(spec, effectiveHidMode);
            }
            else
            {
                StatusText = $"Servidor USB/IP pronto ({spec.ShortName}) — clique em Conectar USB/IP";
            }
        }
        catch (Exception ex)
        {
            IsDriverMissing = !UsbIpCliHelper.IsInstalled();
            StatusText = $"Erro USB/IP: {ex.Message}";
            DisconnectServerOnly();
        }
    }

    public void Disconnect()
    {
        if ((_didAttach || _server is { IsClientAttached: true }) && UsbIpCliHelper.IsInstalled())
        {
            try { UsbIpCliHelper.DetachAll(); } catch { }
        }

        DisconnectServerOnly();
        _didAttach = false;
        _lastAttachedState = false;
        StatusText = "Desconectado";
    }

    public void Send(in WheelOutputState state, BridgeProfile profile)
    {
        _device?.UpdateInput(state);
        if (_server is not null && _server.IsClientAttached != _lastAttachedState)
        {
            _lastAttachedState = _server.IsClientAttached;
            WheelModel model = profile.TargetWheel is WheelModel.Xbox360 or WheelModel.DirectInputGenericWheel
                ? WheelModel.LogitechG29
                : profile.TargetWheel;
            UpdateStatusText(WheelCatalog.Get(model), _activeHidMode);
        }
    }

    public FfbTelemetry SampleFfb() => _device?.FfbState.Sample() ?? default;

    public void Dispose() => Disconnect();

    private void TryAttach(WheelModelSpec spec, UsbHidMode hidMode)
    {
        var (ok, output) = UsbIpCliHelper.AttachLocal(UsbIpProtocol.DefaultBusId);
        if (ok)
        {
            _didAttach = true;
            for (int i = 0; i < 24 && _server is { IsClientAttached: false }; i++)
                Thread.Sleep(50);
        }

        _lastAttachedState = _server is { IsClientAttached: true };
        if (_lastAttachedState)
        {
            StatusText = FormatActiveStatus(spec, hidMode);
        }
        else
        {
            string reason = string.IsNullOrWhiteSpace(output) ? (ok ? "aguardando enumeração" : "falha no attach") : output;
            StatusText = $"Servidor USB/IP ativo na porta 3240 (attach: {reason})";
        }
    }

    private void UpdateStatusText(WheelModelSpec spec, UsbHidMode hidMode)
    {
        if (IsDriverMissing)
        {
            StatusText = "usbip-win2 não instalado (servidor USB/IP ouvindo em 127.0.0.1:3240)";
            return;
        }

        _lastAttachedState = _server is { IsClientAttached: true };
        StatusText = _lastAttachedState
            ? FormatActiveStatus(spec, hidMode)
            : $"Servidor USB/IP pronto ({spec.ShortName}) — clique em Conectar USB/IP";
    }

    private static string FormatActiveStatus(WheelModelSpec spec, UsbHidMode hidMode)
    {
        string modeLabel = hidMode == UsbHidMode.StandardHidPid ? "FFB PID" : "Logitech Native";
        return $"USB/IP Ativo: {spec.ShortName} (VID {spec.VendorId:X4}/PID {spec.ProductId:X4} • {modeLabel})";
    }

    private void DisconnectServerOnly()
    {
        try { _server?.Dispose(); } catch { }
        _server = null;
        _device = null;
    }

    public static void EnsureDirectInputFfbRegistry(WheelModelSpec spec)
    {
        WriteOemFfbKey(Registry.CurrentUser, spec);
        WriteOemFfbKey(Registry.LocalMachine, spec);
    }

    private static void WriteOemFfbKey(RegistryKey root, WheelModelSpec spec)
    {
        try
        {
            string basePath = $@"SYSTEM\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_{spec.VendorId:X4}&PID_{spec.ProductId:X4}";
            using var oemKey = root.CreateSubKey(basePath, writable: true);
            if (oemKey is null)
                return;

            oemKey.SetValue("OEMName", spec.ProductString, RegistryValueKind.String);
            oemKey.SetValue("OEMData", new byte[] { 0x04, 0x00, 0x88, 0x11, 0x20, 0x00, 0x00, 0x00 }, RegistryValueKind.Binary);

            using var ffbKey = oemKey.CreateSubKey("OEMForceFeedback", writable: true);
            if (ffbKey is null)
                return;

            ffbKey.SetValue("CLSID", "{EEC6993A-B3FD-11D2-A916-00C04FB98638}", RegistryValueKind.String);
            ffbKey.SetValue("CreatedBy", new byte[] { 0x00, 0x08, 0x00, 0x00 }, RegistryValueKind.Binary);
            ffbKey.SetValue("Attributes", new byte[] { 0x00, 0x00, 0x00, 0x00, 0x40, 0x42, 0x0F, 0x00, 0x40, 0x42, 0x0F, 0x00 }, RegistryValueKind.Binary);

            using var effectsKey = ffbKey.CreateSubKey("Effects", writable: true);
            if (effectsKey is null)
                return;

            (string Guid, string Name, byte[] Attr)[] effects =
            {
                ("{13541C20-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_ConstantForce", new byte[] { 0x26,0x00,0x0F,0x00, 0x01,0x06,0x00,0x00, 0xFD,0x01,0x00,0x00, 0xFD,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C21-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_RampForce",     new byte[] { 0x27,0x00,0x0F,0x00, 0x02,0x06,0x00,0x00, 0xFD,0x01,0x00,0x00, 0xFD,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C22-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_Square",        new byte[] { 0x30,0x00,0x0F,0x00, 0x03,0x06,0x00,0x00, 0xFD,0x01,0x00,0x00, 0xFD,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C23-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_Sine",          new byte[] { 0x31,0x00,0x0F,0x00, 0x03,0x06,0x00,0x00, 0xFD,0x01,0x00,0x00, 0xFD,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C24-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_Triangle",      new byte[] { 0x32,0x00,0x0F,0x00, 0x03,0x06,0x00,0x00, 0xFD,0x01,0x00,0x00, 0xFD,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C25-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_SawtoothUp",    new byte[] { 0x33,0x00,0x0F,0x00, 0x03,0x06,0x00,0x00, 0xFD,0x01,0x00,0x00, 0xFD,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C26-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_SawtoothDown",  new byte[] { 0x34,0x00,0x0F,0x00, 0x03,0x06,0x00,0x00, 0xFD,0x01,0x00,0x00, 0xFD,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C27-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_Spring",        new byte[] { 0x40,0x00,0x0F,0x00, 0x04,0x48,0x00,0x00, 0x65,0x01,0x00,0x00, 0x65,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C28-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_Damper",        new byte[] { 0x41,0x00,0x0F,0x00, 0x04,0x48,0x00,0x00, 0x65,0x01,0x00,0x00, 0x65,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C29-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_Inertia",       new byte[] { 0x42,0x00,0x0F,0x00, 0x04,0x48,0x00,0x00, 0x65,0x01,0x00,0x00, 0x65,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C2A-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_Friction",      new byte[] { 0x43,0x00,0x0F,0x00, 0x04,0x48,0x00,0x00, 0x65,0x01,0x00,0x00, 0x65,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
                ("{13541C2B-8E33-11D0-9AD0-00A0C9A06E35}", "GUID_CustomForce",   new byte[] { 0x28,0x00,0x0F,0x00, 0x05,0x48,0x00,0x00, 0xFD,0x01,0x00,0x00, 0xFD,0x01,0x00,0x00, 0x20,0x00,0x00,0x00 }),
            };

            foreach (var fx in effects)
            {
                using var fxKey = effectsKey.CreateSubKey(fx.Guid, writable: true);
                fxKey?.SetValue(null, fx.Name, RegistryValueKind.String);
                fxKey?.SetValue("Attributes", fx.Attr, RegistryValueKind.Binary);
            }
        }
        catch { }
    }
}
