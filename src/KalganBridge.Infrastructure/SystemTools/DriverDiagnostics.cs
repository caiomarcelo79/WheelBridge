using KalganBridge.Core.Config;
using KalganBridge.Infrastructure.Input;
using KalganBridge.Infrastructure.Output;

namespace KalganBridge.Infrastructure.SystemTools;

public sealed record DriverHealthReport(
    bool ViGEmBusInstalled,
    bool UsbIpInstalled,
    bool VJoyInstalled,
    bool HidHideInstalled,
    bool LogitechSoftwareInstalled,
    string KalkanModeSummary,
    bool IsKalkanInNoFfbGamepadMode);

/// <summary>Probes installed virtual controller drivers and detects Kalkan G500 operating mode.</summary>
public static class DriverDiagnostics
{
    public static DriverHealthReport Inspect(IReadOnlyList<WheelDeviceInfo>? attachedDevices = null)
    {
        bool vigem = ViGEmXboxOutput.IsBusInstalled();
        bool usbip = UsbIpCliHelper.IsInstalled();
        bool vjoy = VJoyWheelOutput.IsDriverInstalled();
        bool hidHide = HidHideService.IsInstalled();
        bool logitech = IsLogitechDriverInstalled();

        string kalkanSummary = "Nenhum volante físico detectado";
        bool noFfbMode = false;

        if (attachedDevices is not null)
        {
            var pcWheel = attachedDevices.FirstOrDefault(d => d.VendorId == 0x11FF && d.ProductId == 0x2355);
            var xpad = attachedDevices.FirstOrDefault(d => d.VendorId == 0x11FF && d.ProductId == 0xF201);
            if (pcWheel is not null)
            {
                kalkanSummary = $"Kalkan G500 em modo Volante FFB (VID 11FF / PID 2355) — FFB completo ativo";
            }
            else if (xpad is not null)
            {
                noFfbMode = true;
                kalkanSummary = "ATENÇÃO: Kalkan G500 está em modo Gamepad (PID F201, SEM Force Feedback). Mude para o modo PC/DirectInput (PID 2355)!";
            }
            else if (attachedDevices.Count > 0)
            {
                kalkanSummary = $"Dispositivo ativo: {attachedDevices[0]}";
            }
        }

        return new DriverHealthReport(vigem, usbip, vjoy, hidHide, logitech, kalkanSummary, noFfbMode);
    }

    public static bool IsBackendReady(OutputBackendKind kind) => kind switch
    {
        OutputBackendKind.ViGEmXbox360 => ViGEmXboxOutput.IsBusInstalled(),
        OutputBackendKind.UsbIpLogitech => UsbIpCliHelper.IsInstalled(),
        OutputBackendKind.VJoyWheel => VJoyWheelOutput.IsDriverInstalled(),
        _ => false,
    };

    public static bool IsLogitechDriverInstalled()
    {
        string[] paths =
        {
            @"C:\Program Files\LGHUB\lghub.exe",
            @"C:\Program Files\Logitech Gaming Software\LCore.exe",
        };
        return paths.Any(File.Exists);
    }
}
