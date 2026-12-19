using System.Diagnostics;
using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Output;
using KalganBridge.Core.UsbIp;
using Microsoft.Win32;

namespace KalganBridge.Infrastructure.Output;

/// <summary>
/// Virtual DirectInput steering wheel output via vJoy (supports njz3/vJoy 2.2.x FFB and vJoy 2.1.x).
/// Feeds axes/buttons/POV to vJoy and decodes incoming DirectInput FFB packets back to Kalkan G500.
/// </summary>
public sealed class VJoyWheelOutput : IOutputBackend
{
    public const string VJoyDownloadUrl = "https://github.com/njz3/vJoy/releases/download/v2.2.1.1/vJoySetup-2.2.1-signed.exe";

    private readonly FfbDeviceState _ffbState = new();
    private VJoyNative.FfbGenCallback? _ffbCallbackKeepAlive;
    private uint _deviceId = 1;
    private bool _acquired;
    private short _vjoyVersion = 0x0221;
    private int _deviceButtonCount = 32;
    private bool _deviceFfbEnabled;
    private static bool _attemptedAutoConfig;

    public OutputBackendKind Kind => OutputBackendKind.VJoyWheel;
    public bool IsConnected => _acquired;
    public bool IsDriverMissing { get; private set; }
    public string StatusText { get; private set; } = "Desconectado";
    public string DownloadUrl => VJoyDownloadUrl;

    public static bool IsDriverInstalled()
    {
        try
        {
            return VJoyNative.EnsureLoaded() && VJoyNative.vJoyEnabled();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Configures vJoy Device #1 with 8 wheel axes, 32 buttons, 1 Continuous POV, and All 12 FFB effects
    /// using vJoyConfig.exe (elevated if necessary).
    /// </summary>
    public static (bool Ok, string Message) ConfigureVJoyWheelDevice(uint deviceId = 1, bool allowElevation = true)
    {
        try
        {
            EnsureVJoyDirectInputFfbRegistry();

            string[] candidates =
            {
                @"C:\Program Files\vJoy\x64\vJoyConfig.exe",
                @"C:\Program Files (x86)\vJoy\x64\vJoyConfig.exe",
                @"C:\Program Files\vJoy\vJoyConfig.exe",
            };

            string? exe = candidates.FirstOrDefault(File.Exists);
            if (exe is null)
                return (false, "vJoyConfig.exe não encontrado em C:\\Program Files\\vJoy.");

            string args = $"{deviceId} -f -a x y z rx ry rz sl0 sl1 -b 32 -p 1 -e all";

            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = allowElevation,
                Verb = allowElevation ? "runas" : "",
                CreateNoWindow = !allowElevation,
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using var proc = Process.Start(psi);
            proc?.WaitForExit(10000);

            int btns = VJoyNative.EnsureLoaded() ? VJoyNative.GetVJDButtonNumber(deviceId) : 0;
            bool ffb = VJoyNative.EnsureLoaded() && VJoyNative.IsDeviceFfb(deviceId);
            if (btns >= 24 && ffb)
                return (true, $"vJoy #{deviceId} configurado com sucesso ({btns} botões, 1 POV, Todos os 12 efeitos FFB ativos)!");

            return (false, $"vJoy #{deviceId} continua com {btns} botões (FFB={ffb}). Confirme a permissão de Administrador (UAC).");
        }
        catch (Exception ex)
        {
            return (false, $"Não foi possível reconfigurar vJoy #{deviceId}: {ex.Message}");
        }
    }

    public static void EnsureVJoyDirectInputFfbRegistry()
    {
        WriteVJoyOemFfbKey(Registry.CurrentUser);
        WriteVJoyOemFfbKey(Registry.LocalMachine);
    }

    private static void WriteVJoyOemFfbKey(RegistryKey root)
    {
        try
        {
            const string basePath = @"SYSTEM\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_1234&PID_BEAD";
            using var oemKey = root.CreateSubKey(basePath, writable: true);
            if (oemKey is null)
                return;

            oemKey.SetValue("OEMName", "vJoy Virtual Racing Wheel", RegistryValueKind.String);
            // Byte 3 = 0x11 sets DIDC_FORCEFEEDBACK | DIDC_ALIAS; Byte 4 = 32 buttons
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

    public void Connect(BridgeProfile profile)
    {
        if (_acquired)
            return;

        _deviceId = profile.VJoyDeviceId == 0 ? 1 : profile.VJoyDeviceId;

        if (!VJoyNative.EnsureLoaded())
        {
            IsDriverMissing = true;
            StatusText = "vJoy não instalado (vJoyInterface.dll não encontrada)";
            return;
        }

        try
        {
            if (!VJoyNative.vJoyEnabled())
            {
                IsDriverMissing = true;
                StatusText = "Driver vJoy desativado ou não instalado";
                return;
            }

            EnsureVJoyDirectInputFfbRegistry();
            _vjoyVersion = VJoyNative.GetvJoyVersion();

            // Try silent config first; user can click 'Configurar vJoy' in UI for elevated 32-button/POV config
            int btnsBefore = VJoyNative.GetVJDButtonNumber(_deviceId);
            bool ffbBefore = VJoyNative.IsDeviceFfb(_deviceId);
            if ((btnsBefore < 24 || !ffbBefore) && !_attemptedAutoConfig)
            {
                _attemptedAutoConfig = true;
                ConfigureVJoyWheelDevice(_deviceId, allowElevation: false);
            }

            var status = VJoyNative.GetVJDStatus(_deviceId);
            if (status != VJoyNative.VjdStat.VJD_STAT_FREE && status != VJoyNative.VjdStat.VJD_STAT_OWN)
            {
                IsDriverMissing = status == VJoyNative.VjdStat.VJD_STAT_MISS;
                StatusText = $"vJoy Device #{_deviceId} indisponível ({status})";
                return;
            }

            if (!VJoyNative.AcquireVJD(_deviceId))
            {
                StatusText = $"Falha ao adquirir vJoy Device #{_deviceId}";
                return;
            }

            VJoyNative.ResetVJD(_deviceId);
            try { VJoyNative.FfbStart(_deviceId); } catch { }
            _ffbCallbackKeepAlive = OnFfbPacket;
            VJoyNative.FfbRegisterGenCB(_ffbCallbackKeepAlive, IntPtr.Zero);

            _deviceButtonCount = Math.Max(8, VJoyNative.GetVJDButtonNumber(_deviceId));
            _deviceFfbEnabled = VJoyNative.IsDeviceFfb(_deviceId);

            _acquired = true;
            IsDriverMissing = false;
            StatusText = _deviceFfbEnabled && _deviceButtonCount >= 24
                ? $"Conectado (vJoy #{_deviceId} • {_deviceButtonCount} Botões + FFB Ativo)"
                : $"Conectado (vJoy #{_deviceId} • {_deviceButtonCount} Botões — clique 'Configurar vJoy' p/ 32 Botões + FFB)";
        }
        catch (Exception ex)
        {
            IsDriverMissing = true;
            StatusText = $"Erro vJoy: {ex.Message}";
        }
    }

    public void Disconnect()
    {
        if (!_acquired)
            return;
        try
        {
            VJoyNative.ResetVJD(_deviceId);
            VJoyNative.RelinquishVJD(_deviceId);
        }
        catch { }
        _acquired = false;
        _ffbState.ResetAll();
        StatusText = "Desconectado";
    }

    public void Send(in WheelOutputState state, BridgeProfile profile)
    {
        if (!_acquired)
            return;

        // vJoy 2.2.x axis range is 0 .. 32767 (or 1 .. 32768); center is 16384
        const int AxisCenter = 16384;
        int ToPedalAxis(double v01) => Math.Clamp((int)Math.Round(v01 * 32767.0), 0, 32767);
        int steer = Math.Clamp((int)Math.Round((state.Steering + 1.0) * 0.5 * 32767.0), 0, 32767);

        int throttle = ToPedalAxis(state.Throttle);
        int brake = ToPedalAxis(state.Brake);
        int clutch = ToPedalAxis(state.Clutch);

        uint buttons = LogitechReportEncoder.BuildModelButtonMask(state, profile.TargetWheel);

        // If the vJoy device is still in default 8-button mode, fold higher buttons (paddles/shifter/start) into bits 0..7
        // so every physical button press still registers inside games even before running vJoyConfig!
        if (_deviceButtonCount <= 8 && buttons > 0xFF)
        {
            uint folded = (buttons & 0xFFu)
                | ((buttons >> 8) & 0xFFu)
                | ((buttons >> 16) & 0xFFu)
                | ((buttons >> 24) & 0xFFu);
            buttons = folded;
        }

        uint pov = state.Pov < 0 || state.Pov > 36000 ? 0xFFFFFFFFu : (uint)state.Pov;

        if (_vjoyVersion >= 0x0220)
        {
            var pos = new VJoyNative.JoystickPositionV2
            {
                bDevice = (byte)_deviceId,
                wThrottle = AxisCenter,
                wRudder = AxisCenter,
                wAileron = AxisCenter,
                wAxisX = steer,
                wAxisY = throttle,
                wAxisZ = brake,
                wAxisXRot = AxisCenter,
                wAxisYRot = AxisCenter,
                wAxisZRot = brake,
                wSlider = clutch,
                wDial = AxisCenter,
                wWheel = steer,
                wAccelerator = throttle,
                wBrake = brake,
                wClutch = clutch,
                wSteering = steer,
                wAxisVX = AxisCenter,
                wAxisVY = AxisCenter,
                lButtons = buttons,
                bHats = pov,
                bHatsEx1 = 0xFFFFFFFFu,
                bHatsEx2 = 0xFFFFFFFFu,
                bHatsEx3 = 0xFFFFFFFFu,
                wAxisVZ = AxisCenter,
                wAxisVBRX = AxisCenter,
                wAxisVBRY = AxisCenter,
                wAxisVBRZ = AxisCenter,
            };

            VJoyNative.UpdateVJD(_deviceId, ref pos);
        }
        else
        {
            var pos = new VJoyNative.JoystickPositionV2Legacy
            {
                bDevice = (byte)_deviceId,
                wThrottle = AxisCenter,
                wRudder = AxisCenter,
                wAileron = AxisCenter,
                wAxisX = steer,
                wAxisY = throttle,
                wAxisZ = brake,
                wAxisXRot = AxisCenter,
                wAxisYRot = AxisCenter,
                wAxisZRot = brake,
                wSlider = clutch,
                wDial = AxisCenter,
                wWheel = steer,
                wAxisVX = AxisCenter,
                wAxisVY = AxisCenter,
                wAxisVZ = AxisCenter,
                wAxisVBRX = AxisCenter,
                wAxisVBRY = AxisCenter,
                wAxisVBRZ = AxisCenter,
                lButtons = buttons,
                bHats = pov,
                bHatsEx1 = 0xFFFFFFFFu,
                bHatsEx2 = 0xFFFFFFFFu,
                bHatsEx3 = 0xFFFFFFFFu,
            };

            VJoyNative.UpdateVJDLegacy(_deviceId, ref pos);
        }
    }

    public FfbTelemetry SampleFfb() => _ffbState.Sample();

    private void OnFfbPacket(IntPtr packet, IntPtr userData)
    {
        try
        {
            int devId = 0;
            if (VJoyNative.Ffb_h_DeviceID(packet, ref devId) == 0 && devId != 0 && devId != _deviceId)
                return;

            VJoyNative.FfbPType ptype = 0;
            if (VJoyNative.Ffb_h_Type(packet, ref ptype) != 0)
                return;

            switch (ptype)
            {
                case VJoyNative.FfbPType.PT_NEWEFREP:
                    {
                        VJoyNative.FfbEffectTypeNative etNative = 0;
                        int ebi = 0;
                        if (VJoyNative.Ffb_h_EffNew(packet, ref etNative) == 0 &&
                            VJoyNative.Ffb_h_EBI(packet, ref ebi) == 0 && ebi > 0)
                        {
                            var et = MapEffectType(etNative);
                            _ffbState.UpdateSlot(ebi, s =>
                            {
                                if (et != FfbEffectType.None)
                                    s.Type = et;
                            });
                        }
                        break;
                    }
                case VJoyNative.FfbPType.PT_EFFREP:
                    {
                        var r = new VJoyNative.FfbEffReport();
                        if (VJoyNative.Ffb_h_Eff_Report(packet, ref r) == 0)
                        {
                            var et = MapEffectType(r.EffectType);
                            _ffbState.UpdateSlot(r.EffectBlockIndex, s =>
                            {
                                if (et != FfbEffectType.None) s.Type = et;
                                s.Gain = r.Gain * 10000 / 255;
                                s.DirectionX = (r.Direction > 64 && r.Direction < 192) ? -1 : 1;
                            });
                        }
                        break;
                    }
                case VJoyNative.FfbPType.PT_CONSTREP:
                    {
                        var c = new VJoyNative.FfbEffConstant();
                        if (VJoyNative.Ffb_h_Eff_Constant(packet, ref c) == 0)
                        {
                            _ffbState.UpdateSlot(c.EffectBlockIndex, s =>
                            {
                                s.Type = FfbEffectType.ConstantForce;
                                s.Magnitude = Math.Clamp((int)c.Magnitude, -10000, 10000);
                            });
                        }
                        break;
                    }
                case VJoyNative.FfbPType.PT_PRIDREP:
                    {
                        var p = new VJoyNative.FfbEffPeriod();
                        if (VJoyNative.Ffb_h_Eff_Period(packet, ref p) == 0)
                        {
                            _ffbState.UpdateSlot(p.EffectBlockIndex, s =>
                            {
                                s.Magnitude = Math.Clamp((int)p.Magnitude, 0, 10000);
                                s.Offset = p.Offset;
                                s.Phase = (int)p.Phase;
                                s.PeriodMs = Math.Max(5, (int)p.Period);
                            });
                        }
                        break;
                    }
                case VJoyNative.FfbPType.PT_CONDREP:
                    {
                        var cond = new VJoyNative.FfbEffCond();
                        if (VJoyNative.Ffb_h_Eff_Cond(packet, ref cond) == 0 && cond.isY == 0)
                        {
                            _ffbState.UpdateSlot(cond.EffectBlockIndex, s =>
                            {
                                s.Offset = cond.CenterPointOffset;
                                s.PositiveCoefficient = cond.PosCoeff;
                                s.NegativeCoefficient = cond.NegCoeff;
                                s.PositiveSaturation = (int)Math.Min(cond.PosSatur, 10000u);
                                s.NegativeSaturation = (int)Math.Min(cond.NegSatur, 10000u);
                                s.DeadBand = cond.DeadBand;
                            });
                        }
                        break;
                    }
                case VJoyNative.FfbPType.PT_RAMPREP:
                    {
                        var ramp = new VJoyNative.FfbEffRamp();
                        if (VJoyNative.Ffb_h_Eff_Ramp(packet, ref ramp) == 0)
                        {
                            _ffbState.UpdateSlot(ramp.EffectBlockIndex, s =>
                            {
                                s.Type = FfbEffectType.RampForce;
                                s.RampStart = ramp.Start;
                                s.RampEnd = ramp.End;
                            });
                        }
                        break;
                    }
                case VJoyNative.FfbPType.PT_EFOPREP:
                    {
                        var op = new VJoyNative.FfbEffOp();
                        if (VJoyNative.Ffb_h_EffOp(packet, ref op) == 0)
                        {
                            if (op.EffectOp == VJoyNative.FfbOp.EFF_START)
                                _ffbState.SetSlotPlaying(op.EffectBlockIndex, true, solo: false);
                            else if (op.EffectOp == VJoyNative.FfbOp.EFF_SOLO)
                                _ffbState.SetSlotPlaying(op.EffectBlockIndex, true, solo: true);
                            else if (op.EffectOp == VJoyNative.FfbOp.EFF_STOP)
                                _ffbState.SetSlotPlaying(op.EffectBlockIndex, false);
                        }
                        break;
                    }
                case VJoyNative.FfbPType.PT_GAINREP:
                    {
                        byte gain = 255;
                        if (VJoyNative.Ffb_h_DevGain(packet, ref gain) == 0)
                            _ffbState.SetMasterGain(gain / 255.0);
                        break;
                    }
                case VJoyNative.FfbPType.PT_CTRLREP:
                    {
                        VJoyNative.FfbCtrl ctrl = 0;
                        if (VJoyNative.Ffb_h_DevCtrl(packet, ref ctrl) == 0)
                        {
                            switch (ctrl)
                            {
                                case VJoyNative.FfbCtrl.CTRL_ENACT: _ffbState.SetActuatorsEnabled(true); break;
                                case VJoyNative.FfbCtrl.CTRL_DISACT: _ffbState.SetActuatorsEnabled(false); break;
                                case VJoyNative.FfbCtrl.CTRL_STOPALL: _ffbState.StopAll(); break;
                                case VJoyNative.FfbCtrl.CTRL_DEVRST: _ffbState.ResetAll(); break;
                                case VJoyNative.FfbCtrl.CTRL_DEVPAUSE: _ffbState.SetPaused(true); break;
                                case VJoyNative.FfbCtrl.CTRL_DEVCONT: _ffbState.SetPaused(false); break;
                            }
                        }
                        break;
                    }
            }
        }
        catch { }
    }

    private static FfbEffectType MapEffectType(VJoyNative.FfbEffectTypeNative et) => et switch
    {
        VJoyNative.FfbEffectTypeNative.ET_CONST => FfbEffectType.ConstantForce,
        VJoyNative.FfbEffectTypeNative.ET_RAMP => FfbEffectType.RampForce,
        VJoyNative.FfbEffectTypeNative.ET_SQR => FfbEffectType.Square,
        VJoyNative.FfbEffectTypeNative.ET_SINE => FfbEffectType.Sine,
        VJoyNative.FfbEffectTypeNative.ET_TRNGL => FfbEffectType.Triangle,
        VJoyNative.FfbEffectTypeNative.ET_STUP => FfbEffectType.SawtoothUp,
        VJoyNative.FfbEffectTypeNative.ET_STDN => FfbEffectType.SawtoothDown,
        VJoyNative.FfbEffectTypeNative.ET_SPRNG => FfbEffectType.Spring,
        VJoyNative.FfbEffectTypeNative.ET_DMPR => FfbEffectType.Damper,
        VJoyNative.FfbEffectTypeNative.ET_INRT => FfbEffectType.Inertia,
        VJoyNative.FfbEffectTypeNative.ET_FRCTN => FfbEffectType.Friction,
        _ => FfbEffectType.None,
    };

    public void Dispose() => Disconnect();
}
