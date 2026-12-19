using System.Diagnostics;
using System.Runtime.InteropServices;
using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Input;
using KalganBridge.Core.Mapping;
using KalganBridge.Core.Output;
using KalganBridge.Infrastructure.Effects;
using KalganBridge.Infrastructure.Input;
using KalganBridge.Infrastructure.Output;
using Nefarius.ViGEm.Client.Exceptions;

namespace KalganBridge.Infrastructure;

public enum BridgeStatus
{
    Stopped,
    WaitingForWheel,
    VirtualUnplugged,
    BusMissing,
    Active,
    Error,
}

public enum FfbTestMode
{
    None,
    PullLeft,
    PullRight,
    CenterSpring,
    VibrationSine,
    FullAutoSweep,
    RotationLockTest,
}

public sealed record BridgeSnapshot(
    BridgeStatus Status,
    string? DeviceName,
    ushort DeviceVendorId,
    ushort DeviceProductId,
    Guid? DeviceInstanceGuid,
    Guid? DeviceProductGuid,
    string EffectsStatus,
    string BackendStatus,
    bool PadConnected,
    bool VirtualPlugged,
    bool CompanionXboxConnected,
    bool OutputSuspended,
    RawInputState Raw,
    WheelOutputState WheelOutput,
    XboxState Output,
    MapperDiagnostics Diagnostics,
    FfbTelemetry Ffb,
    byte LargeMotor,
    byte SmallMotor,
    string? LastError);

/// <summary>
/// Owns the real-time bridge thread: read physical wheel → universal map → emit to active backend
/// (USB/IP Logitech G29/G27/G25/DFGT, vJoy DirectInput FFB, or ViGEm Xbox 360) → translate FFB back to wheel.
/// </summary>
public sealed class BridgeService : IDisposable
{
    private const int ReopenIntervalMs = 1000;
    private const int BackendRetryIntervalMs = 4000;

    private readonly object _snapshotLock = new();
    private readonly UniversalMapper _mapper = new();
    private volatile BridgeProfile _profile;
    private volatile bool _running;
    private volatile bool _reopenRequested;
    private volatile bool _backendReconnectRequested;
    private volatile bool _virtualPlugged;
    private Thread? _thread;
    private IntPtr _windowHandle;
    private Guid? _openInstanceGuid;
    private BridgeSnapshot _snapshot;
    private long _lastPublishMs;

    // Live FFB self-test state
    private volatile FfbTestMode _activeTestMode = FfbTestMode.None;
    private long _testStartMs;
    private double _testIntensity = 0.65;
    private int _testStartX;
    private int _testMinX;
    private int _testMaxX;
    private int _testLeftDelta;
    private double _testMaxAbsAngleDeg;
    private int _gameRequestedRangeDegrees;
    private string _ffbTestReport = "Pronto para testar Force Feedback e calibração.";

    public BridgeService(BridgeProfile profile, bool initialVirtualPlugged = true)
    {
        _profile = profile;
        _virtualPlugged = initialVirtualPlugged;
        _snapshot = new BridgeSnapshot(
            BridgeStatus.Stopped, null, 0, 0, null, null, "", "", false, initialVirtualPlugged, false, false,
            new RawInputState(), default, default, default, default, 0, 0, null);
    }

    /// <summary>While true, the virtual device receives a neutral state (used by the mapping wizard).</summary>
    public bool OutputSuspended { get; set; }

    /// <summary>Controls whether the virtual controller/wheel is plugged into Windows.</summary>
    public bool VirtualDevicePlugged
    {
        get => _virtualPlugged;
        set
        {
            if (_virtualPlugged == value)
                return;
            _virtualPlugged = value;
            _backendReconnectRequested = true;
        }
    }

    public BridgeProfile Profile
    {
        get => _profile;
        set
        {
            var prev = _profile;
            _profile = value;
            if (prev.OutputBackend != value.OutputBackend
                || prev.TargetWheel != value.TargetWheel
                || prev.UsbHidMode != value.UsbHidMode
                || prev.VJoyDeviceId != value.VJoyDeviceId
                || prev.Id != value.Id)
            {
                _gameRequestedRangeDegrees = 0;
            }
            if (prev.OutputBackend != value.OutputBackend
                || prev.TargetWheel != value.TargetWheel
                || prev.UsbHidMode != value.UsbHidMode
                || prev.VJoyDeviceId != value.VJoyDeviceId)
            {
                _backendReconnectRequested = true;
            }
            if (prev.Device.InstanceGuid != value.Device.InstanceGuid
                || prev.Device.ProductGuid != value.Device.ProductGuid
                || prev.Device.VendorId != value.Device.VendorId
                || prev.Device.ProductId != value.Device.ProductId)
            {
                if (_openInstanceGuid is null || value.Device.InstanceGuid != _openInstanceGuid)
                    _reopenRequested = true;
            }
        }
    }

    public BridgeSnapshot Snapshot
    {
        get { lock (_snapshotLock) return _snapshot; }
    }

    public event Action<BridgeStatus>? StatusChanged;

    /// <param name="windowHandle">Top-level window handle enabling exclusive mode (needed for FFB).</param>
    public void Start(IntPtr windowHandle)
    {
        if (_running)
            return;
        _windowHandle = windowHandle;
        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "KalganBridge", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join(2500);
        _thread = null;
        Publish(BridgeStatus.Stopped, null, "", "", false, _virtualPlugged, false, new RawInputState(), default, default, default, null);
    }

    public void RequestReopen() => _reopenRequested = true;
    public void RequestBackendReconnect() => _backendReconnectRequested = true;
    public void SetVirtualPlugged(bool plugged) => VirtualDevicePlugged = plugged;
    public void SwitchPhysicalDevice(DeviceSelector selector)
    {
        _profile.Device = selector;
        _reopenRequested = true;
    }
    public void SetAssumedGear(int gear) => _mapper.Shifter.SetAssumedGear(gear);

    public string FfbTestReport => _ffbTestReport;
    public bool IsFfbTestRunning => _activeTestMode != FfbTestMode.None;

    public void StartFfbTest(FfbTestMode mode, double intensity = 0.65)
    {
        _testIntensity = Math.Clamp(intensity, 0.15, 1.0);
        _testStartMs = 0;
        _activeTestMode = mode;
        _ffbTestReport = mode == FfbTestMode.None
            ? "Teste de Force Feedback interrompido."
            : $"Executando teste de Force Feedback: {mode}...";
    }

    public void StopFfbTest()
    {
        _activeTestMode = FfbTestMode.None;
        _ffbTestReport = "Forças zeradas (teste parado).";
    }

    private void Run()
    {
        TimeBeginPeriod(1);
        var clock = Stopwatch.StartNew();
        var raw = new RawInputState();
        long nextOpenAttempt = 0;
        long nextBackendAttempt = 0;
        bool driverMissing = false;
        string? lastError = null;
        BridgeStatus lastStatus = BridgeStatus.Stopped;

        using var reader = new DirectInputWheelReader();
        using var keyboardMacros = new KeyboardMacroOutput();
        IOutputBackend? backend = null;
        ViGEmXboxOutput? companionXbox = null;
        long nextCompanionAttempt = 0;
        WheelEffects? effects = null;

        try
        {
            while (_running)
            {
                long now = clock.ElapsedMilliseconds;
                var profile = _profile;
                bool virtualPlugged = _virtualPlugged;

                if (_reopenRequested)
                {
                    _reopenRequested = false;
                    effects?.Dispose();
                    effects = null;
                    reader.Close();
                    _openInstanceGuid = null;
                    nextOpenAttempt = 0;
                }

                // 1. Manage virtual output backend lifecycle (independent of whether a physical wheel is attached).
                if (!virtualPlugged)
                {
                    keyboardMacros.ReleaseAll();
                    _backendReconnectRequested = false;
                    if (backend is not null)
                    {
                        backend.Dispose();
                        backend = null;
                    }
                    if (companionXbox is not null)
                    {
                        companionXbox.Dispose();
                        companionXbox = null;
                    }
                    driverMissing = false;
                    lastError = null;
                    nextBackendAttempt = 0;
                }
                else
                {
                    if (backend is not null && backend.Kind != profile.OutputBackend)
                    {
                        _backendReconnectRequested = false;
                        backend.Dispose();
                        backend = null;
                        driverMissing = false;
                        nextBackendAttempt = 0;
                    }
                    else if (_backendReconnectRequested)
                    {
                        _backendReconnectRequested = false;
                        if (backend is not null)
                        {
                            try
                            {
                                backend.Connect(profile);
                                driverMissing = backend.IsDriverMissing;
                                lastError = null;
                            }
                            catch (VigemBusNotFoundException)
                            {
                                driverMissing = true;
                            }
                            catch (Exception ex)
                            {
                                lastError = $"{backend.Kind}: {ex.Message}";
                            }
                        }
                        else
                        {
                            nextBackendAttempt = 0;
                        }
                    }

                    backend ??= CreateBackend(profile.OutputBackend);
                    if (!backend.IsConnected && now >= nextBackendAttempt)
                    {
                        try
                        {
                            backend.Connect(profile);
                            driverMissing = backend.IsDriverMissing;
                            lastError = null;
                            if (!backend.IsConnected)
                                nextBackendAttempt = now + BackendRetryIntervalMs;
                        }
                        catch (VigemBusNotFoundException)
                        {
                            driverMissing = true;
                            nextBackendAttempt = now + BackendRetryIntervalMs;
                        }
                        catch (Exception ex)
                        {
                            lastError = $"{backend.Kind}: {ex.Message}";
                            nextBackendAttempt = now + BackendRetryIntervalMs;
                        }
                    }

                    // Companion Xbox 360 fallback only when explicitly opted-in (never creates a ghost pad by default)
                    if (profile.OutputBackend != OutputBackendKind.ViGEmXbox360 && profile.EnableCompanionXboxFallback)
                    {
                        if (companionXbox is null && now >= nextCompanionAttempt)
                        {
                            nextCompanionAttempt = now + BackendRetryIntervalMs;
                            try
                            {
                                var cx = new ViGEmXboxOutput();
                                cx.Connect();
                                companionXbox = cx;
                            }
                            catch
                            {
                                companionXbox = null;
                            }
                        }
                    }
                    else if (companionXbox is not null)
                    {
                        companionXbox.Dispose();
                        companionXbox = null;
                    }
                }

                // 2. Ensure physical wheel is open.
                if (!reader.IsOpen)
                {
                    if (now >= nextOpenAttempt)
                    {
                        nextOpenAttempt = now + ReopenIntervalMs;
                        ushort? excludeVid = null;
                        ushort? excludePid = null;
                        if (virtualPlugged && profile.OutputBackend == OutputBackendKind.UsbIpLogitech)
                        {
                            var vModel = WheelCatalog.IsUsbWheel(profile.TargetWheel) ? profile.TargetWheel : WheelModel.LogitechG29;
                            var vSpec = WheelCatalog.Get(vModel);
                            excludeVid = vSpec.VendorId;
                            excludePid = vSpec.ProductId;
                        }
                        var device = reader.Resolve(profile.Device, excludeVid, excludePid);
                        if (device is not null && reader.TryOpen(device, _windowHandle))
                        {
                            _openInstanceGuid = device.InstanceGuid;
                            effects = new WheelEffects(reader.Joystick!, reader.IsExclusive);
                        }
                    }
                    if (!reader.IsOpen)
                    {
                        if (virtualPlugged && backend is { IsConnected: true })
                        {
                            var neutralIdle = new WheelOutputState { SteeringU16 = 32768, Pov = -1 };
                            backend.Send(neutralIdle, profile);
                        }

                        var waitingStatus = !virtualPlugged
                            ? BridgeStatus.VirtualUnplugged
                            : (driverMissing ? BridgeStatus.BusMissing : BridgeStatus.WaitingForWheel);
                        string waitingBackendText = virtualPlugged
                            ? (backend?.StatusText ?? "")
                            : "Volante virtual desplugado";

                        lastStatus = Report(
                            lastStatus,
                            waitingStatus,
                            null,
                            "",
                            waitingBackendText,
                            virtualPlugged && (backend?.IsConnected == true),
                            virtualPlugged,
                            companionXbox is { IsConnected: true },
                            raw,
                            default,
                            default,
                            default,
                            lastError);
                        Thread.Sleep(20);
                        continue;
                    }
                }

                // 3. Read physical wheel.
                if (!reader.TryRead(raw))
                {
                    effects?.Dispose();
                    effects = null;
                    _openInstanceGuid = null;
                    continue;
                }

                if (reader.WasReacquired && reader.Joystick is not null)
                {
                    reader.WasReacquired = false;
                    effects?.Dispose();
                    effects = new WheelEffects(reader.Joystick, reader.IsExclusive);
                }

                // 4. Determine active effective angle (supports optional game-requested Logitech range override).
                double? activeRangeOverride = profile.Steering.AutoRangeFromGame && _gameRequestedRangeDegrees >= 90
                    ? Math.Clamp(_gameRequestedRangeDegrees, 90, profile.Steering.WheelRotationDegrees)
                    : null;

                // 5. Map physical -> universal wheel state -> backend output (when plugged) + optional keyboard macros.
                var wheelOut = _mapper.MapWheel(raw, profile, now, activeRangeOverride);
                var xboxOut = UniversalMapper.ToXboxState(wheelOut, profile);
                var neutralWheel = new WheelOutputState { SteeringU16 = 32768, Pov = -1 };
                if (virtualPlugged && backend is { IsConnected: true })
                    backend.Send(OutputSuspended ? neutralWheel : wheelOut, profile);
                keyboardMacros.Update(raw, profile.KeyBindings, virtualPlugged && !OutputSuspended);

                // 6. Translate FFB / rumble (or active FFB self-test) back to physical wheel.
                var ffb = virtualPlugged && backend is not null ? backend.SampleFfb() : default;
                if (ffb.RequestedWheelRangeDegrees >= 90)
                    _gameRequestedRangeDegrees = ffb.RequestedWheelRangeDegrees;

                if (virtualPlugged && companionXbox is { IsConnected: true })
                {
                    bool muteCompanion = OutputSuspended || ffb.HasActiveFfbClient;
                    companionXbox.Send(muteCompanion ? default : xboxOut);
                    byte rL = Math.Max(ffb.RumbleLarge, companionXbox.LargeMotor);
                    byte rS = Math.Max(ffb.RumbleSmall, companionXbox.SmallMotor);
                    if (rL != ffb.RumbleLarge || rS != ffb.RumbleSmall)
                        ffb = ffb with { RumbleLarge = rL, RumbleSmall = rS };
                }

                if (_activeTestMode != FfbTestMode.None)
                    ffb = EvaluateFfbSelfTest(raw, profile, now, activeRangeOverride);

                if (effects is not null)
                    ffb = effects.Update(ffb, _mapper.Diagnostics.SteeringInput, profile.Steering, profile.Effects, activeRangeOverride);

                var status = !virtualPlugged
                    ? BridgeStatus.VirtualUnplugged
                    : (driverMissing
                        ? BridgeStatus.BusMissing
                        : (backend?.IsConnected == true ? BridgeStatus.Active : BridgeStatus.Error));

                string backendStatusText = virtualPlugged
                    ? (backend?.StatusText ?? "")
                    : "Volante virtual desplugado (telemetria física ativa)";

                lastStatus = Report(
                    lastStatus,
                    status,
                    reader.Device,
                    effects?.Status ?? "",
                    backendStatusText,
                    virtualPlugged && (backend?.IsConnected == true),
                    virtualPlugged,
                    companionXbox is { IsConnected: true },
                    raw,
                    wheelOut,
                    xboxOut,
                    ffb,
                    lastError);

                Thread.Sleep(1);
            }
        }
        catch (Exception ex)
        {
            Publish(BridgeStatus.Error, reader.Device, "", backend?.StatusText ?? "", false, _virtualPlugged, false, raw, default, default, default, ex.Message);
            StatusChanged?.Invoke(BridgeStatus.Error);
        }
        finally
        {
            keyboardMacros.ReleaseAll();
            companionXbox?.Dispose();
            backend?.Dispose();
            effects?.Dispose();
            TimeEndPeriod(1);
        }
    }

    private FfbTelemetry EvaluateFfbSelfTest(RawInputState raw, BridgeProfile profile, long nowMs, double? activeRangeOverride)
    {
        int curX = raw.GetAxis(profile.Steering.Axis.Axis);
        double curAngleDeg = _mapper.Diagnostics.SteeringInput * profile.Steering.WheelRotationDegrees * 0.5;
        if (_testStartMs == 0)
        {
            _testStartMs = nowMs;
            _testStartX = curX;
            _testMinX = curX;
            _testMaxX = curX;
            _testLeftDelta = 0;
            _testMaxAbsAngleDeg = Math.Abs(curAngleDeg);
        }
        else
        {
            if (curX < _testMinX) _testMinX = curX;
            if (curX > _testMaxX) _testMaxX = curX;
            if (Math.Abs(curAngleDeg) > _testMaxAbsAngleDeg) _testMaxAbsAngleDeg = Math.Abs(curAngleDeg);
        }

        long elapsed = nowMs - _testStartMs;
        double amp = _testIntensity;

        switch (_activeTestMode)
        {
            case FfbTestMode.PullLeft:
                if (elapsed >= 900)
                {
                    int delta = curX - _testStartX;
                    string polarityHint = delta > 1500
                        ? " Dica: puxou para o lado inverso — alterne 'Inverter polaridade do FFB' na aba Direção, Pedais & FFB."
                        : string.Empty;
                    _ffbTestReport = $"Teste Esquerda concluído: X {_testStartX} → {curX} (Δ={delta:+0;-0;0} pts, mín={_testMinX}).{polarityHint}";
                    _activeTestMode = FfbTestMode.None;
                    return default;
                }
                _ffbTestReport = $"Puxando para a ESQUERDA ({amp * 100:0}%)... X atual = {curX} (Δ={curX - _testStartX:+0;-0;0})";
                return new FfbTelemetry(-amp, 0, 0, 0, 0, 50, FfbEffectType.None, 0, 0, 0, 0x03, 0);

            case FfbTestMode.PullRight:
                if (elapsed >= 900)
                {
                    int delta = curX - _testStartX;
                    string polarityHint = delta < -1500
                        ? " Dica: puxou para o lado inverso — alterne 'Inverter polaridade do FFB' na aba Direção, Pedais & FFB."
                        : string.Empty;
                    _ffbTestReport = $"Teste Direita concluído: X {_testStartX} → {curX} (Δ={delta:+0;-0;0} pts, máx={_testMaxX}).{polarityHint}";
                    _activeTestMode = FfbTestMode.None;
                    return default;
                }
                _ffbTestReport = $"Puxando para a DIREITA ({amp * 100:0}%)... X atual = {curX} (Δ={curX - _testStartX:+0;-0;0})";
                return new FfbTelemetry(amp, 0, 0, 0, 0, 50, FfbEffectType.None, 0, 0, 0, 0x18, 0);

            case FfbTestMode.CenterSpring:
                if (elapsed >= 3000)
                {
                    int err = curX - profile.Steering.Axis.Center;
                    _ffbTestReport = $"Teste de Mola/Centro concluído: X final = {curX} (erro p/ centro = {err:+0;-0;0} pts).";
                    _activeTestMode = FfbTestMode.None;
                    return default;
                }
                double norm = _mapper.Diagnostics.SteeringInput;
                double pullToCenter = Math.Clamp(-norm * 1.4 * amp, -amp, amp);
                _ffbTestReport = $"Mola de Centralização ativa ({3.0 - elapsed / 1000.0:0.0}s) — gire o volante para sentir a resistência! X={curX}";
                return new FfbTelemetry(pullToCenter, amp, 0.35, 0, 0, 50, FfbEffectType.None, 0, 0, 0, 0x04, 0);

            case FfbTestMode.VibrationSine:
                if (elapsed >= 1600)
                {
                    _ffbTestReport = $"Teste de Vibração concluído (oscilação medida: {_testMaxX - _testMinX} pts).";
                    _activeTestMode = FfbTestMode.None;
                    return default;
                }
                double osc = Math.Sin(elapsed / 1000.0 * 24.0 * 2.0 * Math.PI) * amp * 0.75;
                _ffbTestReport = $"Vibrando motor (24 Hz Sine + Rumble)... X={curX}";
                return new FfbTelemetry(osc, 0.2, 0, 0, amp, 40, FfbEffectType.Sine, 0, 220, 220, 0x1F, 0);

            case FfbTestMode.FullAutoSweep:
                if (elapsed < 900)
                {
                    _testLeftDelta = curX - _testStartX;
                    _ffbTestReport = $"[1/4] Puxando para a ESQUERDA... X={curX}";
                    return new FfbTelemetry(-amp, 0, 0, 0, 0, 50, FfbEffectType.None, 0, 0, 0, 0x03, 0);
                }
                if (elapsed < 1800)
                {
                    _ffbTestReport = $"[2/4] Puxando para a DIREITA... X={curX}";
                    return new FfbTelemetry(amp, 0, 0, 0, 0, 50, FfbEffectType.None, 0, 0, 0, 0x18, 0);
                }
                if (elapsed < 2700)
                {
                    double wave = Math.Sin(elapsed / 1000.0 * 22.0 * 2.0 * Math.PI) * amp * 0.7;
                    _ffbTestReport = $"[3/4] Testando Vibração / Zebra (22 Hz)... X={curX}";
                    return new FfbTelemetry(wave, 0.2, 0, 0, amp, 45, FfbEffectType.Sine, 0, 200, 200, 0x1F, 0);
                }
                if (elapsed < 3800)
                {
                    double normSteer = _mapper.Diagnostics.SteeringInput;
                    double centerPull = Math.Clamp(-normSteer * 1.5 * amp, -amp, amp);
                    _ffbTestReport = $"[4/4] Retornando ao CENTRO... X={curX}";
                    return new FfbTelemetry(centerPull, amp, 0.4, 0, 0, 50, FfbEffectType.None, 0, 0, 0, 0x04, 0);
                }
                {
                    int span = _testMaxX - _testMinX;
                    _activeTestMode = FfbTestMode.None;
                    if (span >= 500)
                    {
                        string polarityHint = _testLeftDelta > 1500
                            ? " Atenção: a polaridade parece invertida neste volante — alterne 'Inverter polaridade do FFB' na aba Direção, Pedais & FFB."
                            : string.Empty;
                        _ffbTestReport = $"Auto-Teste FFB APROVADO! Motor moveu o volante de {_testMinX} até {_testMaxX} (amplitude {span} pts) e retornou para {curX}.{polarityHint}";
                    }
                    else
                    {
                        _ffbTestReport = $"Comandos FFB enviados, mas o volante moveu pouco ({span} pts). Verifique se a fonte de energia do volante está ligada e o FFB ativo!";
                    }
                    return default;
                }

            case FfbTestMode.RotationLockTest:
                {
                    double targetRange = activeRangeOverride ?? profile.Steering.EffectiveAngleDegrees;
                    double halfLimit = targetRange * 0.5;
                    double remaining = Math.Max(0, 5.0 - elapsed / 1000.0);
                    if (elapsed >= 5000)
                    {
                        _activeTestMode = FfbTestMode.None;
                        _ffbTestReport = $"Teste de Trava concluído! Limite configurado: {targetRange:0}° (±{halfLimit:0.0}°) | Máximo atingido: ±{_testMaxAbsAngleDeg:0.0}° (modo: {profile.Steering.LockMode}).";
                        return default;
                    }
                    bool atLock = Math.Abs(curAngleDeg) >= halfLimit;
                    _ffbTestReport = atLock
                        ? $"🔒 TRAVA ATIVA em {curAngleDeg:+0.0;-0.0;0.0}° (limite ±{halfLimit:0.0}°) — segure para sentir o batente ({remaining:0.0}s)!"
                        : $"Gire o volante até o limite de ±{halfLimit:0.0}° ({targetRange:0}°) — atual: {curAngleDeg:+0.0;-0.0;0.0}° ({remaining:0.0}s)...";
                    return default;
                }

            default:
                _activeTestMode = FfbTestMode.None;
                return default;
        }
    }

    private static IOutputBackend CreateBackend(OutputBackendKind kind) => kind switch
    {
        OutputBackendKind.VJoyWheel => new VJoyWheelOutput(),
        OutputBackendKind.UsbIpLogitech => new UsbIpWheelOutput(),
        _ => new ViGEmXboxOutput(),
    };

    private BridgeStatus Report(BridgeStatus previous, BridgeStatus status, WheelDeviceInfo? device, string effects,
        string backendStatus, bool padConnected, bool virtualPlugged, bool companionXboxConnected,
        RawInputState raw, WheelOutputState wheelOut, XboxState output,
        FfbTelemetry ffb, string? error)
    {
        long now = Environment.TickCount64;
        if (status != previous || now - _lastPublishMs >= 15)
        {
            _lastPublishMs = now;
            Publish(status, device, effects, backendStatus, padConnected, virtualPlugged, companionXboxConnected, raw, wheelOut, output, ffb, error);
        }
        if (status != previous)
            StatusChanged?.Invoke(status);
        return status;
    }

    private void Publish(BridgeStatus status, WheelDeviceInfo? device, string effects, string backendStatus,
        bool padConnected, bool virtualPlugged, bool companionXboxConnected,
        RawInputState raw, WheelOutputState wheelOut, XboxState output, FfbTelemetry ffb, string? error)
    {
        var snap = new BridgeSnapshot(
            status,
            device?.InstanceName,
            device?.VendorId ?? 0,
            device?.ProductId ?? 0,
            device?.InstanceGuid,
            device?.ProductGuid,
            effects,
            backendStatus,
            padConnected,
            virtualPlugged,
            companionXboxConnected,
            OutputSuspended,
            raw.Clone(),
            wheelOut,
            output,
            _mapper.Diagnostics,
            ffb,
            ffb.RumbleLarge,
            ffb.RumbleSmall,
            error);
        lock (_snapshotLock)
            _snapshot = snap;
    }

    public void Dispose() => Stop();

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint period);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint period);
}
