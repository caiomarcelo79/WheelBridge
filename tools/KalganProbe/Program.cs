using System.Runtime.InteropServices;
using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Output;
using KalganBridge.Infrastructure.Effects;
using KalganBridge.Infrastructure.Input;
using KalganBridge.Infrastructure.Output;
using KalganBridge.Infrastructure.SystemTools;
using SharpDX.DirectInput;

[DllImport("kernel32.dll")]
static extern IntPtr GetConsoleWindow();

[DllImport("user32.dll")]
static extern IntPtr GetForegroundWindow();

[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

bool quick = args.Contains("--quick", StringComparer.OrdinalIgnoreCase);
bool testFfb = args.Contains("--test-ffb", StringComparer.OrdinalIgnoreCase);
bool testVJoy = args.Contains("--test-vjoy", StringComparer.OrdinalIgnoreCase);

Console.WriteLine("=== Kalgan Probe — Hardware & Universal Drivers ===");
Console.WriteLine();

using var reader = new DirectInputWheelReader();
var attached = reader.ListDevices(excludeVirtual: false);
var diag = DriverDiagnostics.Inspect(attached);

Console.WriteLine("[Drivers Virtuais]");
Console.WriteLine($"  ViGEmBus (Xbox 360)     : {(diag.ViGEmBusInstalled ? "OK (instalado)" : "AUSENTE")}");
Console.WriteLine($"  usbip-win2 (USB Logi)   : {(diag.UsbIpInstalled ? "OK (usbip.exe)" : "Não instalado (opcional para G29/G27/G25/DFGT nativo)")}");
Console.WriteLine($"  vJoy (njz3 2.2.x FFB)   : {(diag.VJoyInstalled ? "OK (vJoyInterface.dll)" : "Não instalado (opcional para DirectInput)")}");
Console.WriteLine($"  HidHide                 : {(diag.HidHideInstalled ? "OK (HidHideCLI.exe)" : "Não instalado (recomendado p/ USB/IP e vJoy)")}");
Console.WriteLine($"  Logitech G Hub / LGS    : {(diag.LogitechSoftwareInstalled ? "Instalado" : "Não instalado (dispensável com Standard HID PID)")}");
Console.WriteLine($"  Modo Kalkan G500        : {diag.KalkanModeSummary}");
Console.WriteLine();

if (diag.IsKalkanInNoFfbGamepadMode)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("AVISO: Kalkan G500 está no modo Gamepad (PID F201) sem Force Feedback.");
    Console.WriteLine("Alterne o volante para o modo PC/DirectInput (PID 2355)!");
    Console.ResetColor();
    Console.WriteLine();
}

if (attached.Count == 0)
{
    Console.WriteLine("Nenhum joystick/volante DirectInput encontrado.");
    return;
}

Console.WriteLine($"Encontrados {attached.Count} dispositivo(s) DirectInput:\n");
using var di = new DirectInput();
DeviceInstance? chosen = null;

foreach (var d in attached)
{
    Console.WriteLine($"Nome:          {d.InstanceName}");
    Console.WriteLine($"Produto:       {d.ProductName}");
    Console.WriteLine($"Tipo:          {d.Type}");
    Console.WriteLine($"VID / PID:     0x{d.VendorId:X4} / 0x{d.ProductId:X4}");
    Console.WriteLine($"InstanceGuid:  {d.InstanceGuid}");
    Console.WriteLine($"ProductGuid:   {d.ProductGuid}");

    using var js = new Joystick(di, d.InstanceGuid);
    var caps = js.Capabilities;
    Console.WriteLine($"Capacidades:   {caps.AxeCount} eixos, {caps.ButtonCount} botões, {caps.PovCount} POV, Flags={caps.Flags}");

    var objs = js.GetObjects();
    Console.WriteLine("Eixos / Atuadores:");
    foreach (var o in objs.Where(o =>
        (o.ObjectId.Flags & DeviceObjectTypeFlags.Axis) != 0 ||
        (o.ObjectId.Flags & DeviceObjectTypeFlags.ForceFeedbackActuator) != 0))
    {
        Console.WriteLine($"  - {o.Name,-24} Type={o.ObjectId.Flags} UsagePage=0x{o.UsagePage:X2} Usage=0x{o.Usage:X2}");
    }

    if ((caps.Flags & DeviceFlags.ForceFeedback) != 0)
    {
        var fx = js.GetEffects();
        Console.WriteLine($"Efeitos FFB suportados ({fx.Count}): {string.Join(", ", fx.Select(e => e.Name))}");
    }

    if (chosen is null && d.IsKalkanG500)
        chosen = di.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
            .FirstOrDefault(x => x.InstanceGuid == d.InstanceGuid);

    Console.WriteLine();
}

chosen ??= di.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly).First();

if (testFfb)
{
    RunFfbTest(di, chosen);
    return;
}

if (testVJoy)
{
    var vjoyDev = di.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
        .FirstOrDefault(x => x.InstanceName.Contains("vJoy", StringComparison.OrdinalIgnoreCase));
    if (vjoyDev is null)
    {
        Console.WriteLine("Dispositivo vJoy não encontrado no DirectInput.");
        return;
    }
    RunVJoyTest(di, vjoyDev);
    return;
}

if (quick)
    return;

using var target = new Joystick(di, chosen.InstanceGuid);
target.Acquire();

Console.WriteLine($"Lendo '{chosen.InstanceName}' ao vivo (30 leituras, Ctrl+C para sair)...");
Console.WriteLine("Mova volante, pedais, borboletas e câmbio H.\n");

for (int n = 0; n < 30; n++)
{
    target.Poll();
    var s = target.GetCurrentState();
    string axes = $"X={s.X,5} Y={s.Y,5} Z={s.Z,5} Rx={s.RotationX,5} Ry={s.RotationY,5} Rz={s.RotationZ,5} S0={s.Sliders[0],5}";
    var pressed = new List<int>();
    for (int i = 0; i < 32; i++)
    {
        if (s.Buttons[i])
            pressed.Add(i);
    }
    string btns = pressed.Count == 0 ? "-" : string.Join(",", pressed);
    Console.WriteLine($"{axes} | POV={s.PointOfViewControllers[0],5} | Btns=[{btns}]");
    Thread.Sleep(100);
}

static void RunFfbTest(DirectInput di, DeviceInstance dev)
{
    IntPtr hwnd = CreateWindowEx(0, "STATIC", "KalganProbeFfb", unchecked((int)0x80000000), 0, 0, 100, 100, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    if (hwnd == IntPtr.Zero)
        hwnd = GetForegroundWindow();
    if (hwnd == IntPtr.Zero)
        hwnd = GetConsoleWindow();
    Console.WriteLine($"Testando FFB em '{dev.InstanceName}' (HWND=0x{hwnd:X})...");

    using var js = new Joystick(di, dev.InstanceGuid);
    try
    {
        js.SetCooperativeLevel(hwnd, CooperativeLevel.Exclusive | CooperativeLevel.Background);
        Console.WriteLine("SetCooperativeLevel(Exclusive | Background) OK.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Falha em SetCooperativeLevel: {ex.Message}");
        return;
    }

    js.Acquire();
    js.Poll();
    int x0 = js.GetCurrentState().X;
    Console.WriteLine($"Acquire() OK. X inicial = {x0}");

    try
    {
        js.SendForceFeedbackCommand(ForceFeedbackCommand.Reset);
        js.SendForceFeedbackCommand(ForceFeedbackCommand.SetActuatorsOn);
        Console.WriteLine("SendForceFeedbackCommand(Reset, SetActuatorsOn) OK.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"SendForceFeedbackCommand erro: {ex.Message}");
    }

    var actuators = js.GetObjects()
        .Where(o => (o.ObjectId.Flags & DeviceObjectTypeFlags.ForceFeedbackActuator) != 0)
        .ToList();
    Console.WriteLine($"Atuadores ({actuators.Count}): {string.Join(", ", actuators.Select(a => $"{a.Name}=0x{(int)a.ObjectId:X}"))}");

    // Test 1: DirectInput ConstantForce on 1 axis vs 2 axes
    try
    {
        var ep = new EffectParameters
        {
            Flags = EffectFlags.Cartesian | EffectFlags.ObjectIds,
            Duration = int.MaxValue,
            SamplePeriod = 0,
            Gain = 10000,
            TriggerButton = -1,
            TriggerRepeatInterval = 0,
            StartDelay = 0,
            Parameters = new ConstantForce { Magnitude = -8000 },
        };
        ep.SetAxes(new[] { (int)actuators[0].ObjectId }, new[] { 1 });
        using var eff = new Effect(js, EffectGuid.ConstantForce, ep);
        eff.Start(1);
        Thread.Sleep(400);
        js.Poll();
        int xLeft = js.GetCurrentState().X;
        Console.WriteLine($"[DI 1-Axis Constant -8000] Status={eff.Status} X={xLeft} (delta={xLeft - x0})");

        ep.Parameters = new ConstantForce { Magnitude = 8000 };
        eff.SetParameters(ep, EffectParameterFlags.TypeSpecificParameters | EffectParameterFlags.Start);
        Thread.Sleep(400);
        js.Poll();
        int xRight = js.GetCurrentState().X;
        Console.WriteLine($"[DI 1-Axis Constant +8000] Status={eff.Status} X={xRight} (delta={xRight - x0})");
        eff.Stop();
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[DI 1-Axis Constant] ERRO: {ex}");
    }

    // Test 3: Using WheelEffects class directly
    using (var we = new WheelEffects(js, exclusive: true))
    {
        Console.WriteLine($"[WheelEffects] Init: {we.Status}");
        var steerCfg = new SteeringSettings();
        var fxCfg = new EffectsSettings { MasterFfbGain = 0.8, ConstantGain = 1.0, SpringEnabled = true, SpringStrength = 0.3 };

        js.Poll();
        int before = js.GetCurrentState().X;
        we.Update(new FfbTelemetry(-0.6, 0.3, 0.2, 0.1, 0, 50, FfbEffectType.None, 0, 0, 0, 0, 0), 0, steerCfg, fxCfg);
        Thread.Sleep(400);
        js.Poll();
        int after1 = js.GetCurrentState().X;
        Console.WriteLine($"[WheelEffects -0.6] Status={we.Status} X: {before} -> {after1} (delta={after1 - before})");

        we.Update(new FfbTelemetry(0.6, 0.3, 0.2, 0.1, 0, 50, FfbEffectType.None, 0, 0, 0, 0, 0), 0, steerCfg, fxCfg);
        Thread.Sleep(400);
        js.Poll();
        int after2 = js.GetCurrentState().X;
        Console.WriteLine($"[WheelEffects +0.6] Status={we.Status} X: {after1} -> {after2} (delta={after2 - after1})");

        we.Update(default, 0, steerCfg, new EffectsSettings { MasterFfbGain = 0, SpringEnabled = false });
    }
}

static void RunVJoyTest(DirectInput di, DeviceInstance vjoyDev)
{
    Console.WriteLine($"=== TESTE END-TO-END vJoy -> DirectInput ({vjoyDev.InstanceName}) ===");
    using var js = new Joystick(di, vjoyDev.InstanceGuid);
    js.Acquire();

    using var vjoyOut = new VJoyWheelOutput();
    var profile = new BridgeProfile { OutputBackend = OutputBackendKind.VJoyWheel, TargetWheel = WheelModel.LogitechG29 };
    vjoyOut.Connect(profile);
    Console.WriteLine($"[VJoyWheelOutput] IsConnected={vjoyOut.IsConnected} Status='{vjoyOut.StatusText}'");

    (string Label, WheelOutputState State)[] samples =
    {
        ("Centro / Neutro", new WheelOutputState { Steering = 0.0, Throttle = 0.0, Brake = 0.0, Clutch = 0.0, Pov = -1, Buttons = WheelLogicalButtons.None }),
        ("Esq -1.0 + Acel 100% + Btn Cross", new WheelOutputState { Steering = -1.0, Throttle = 1.0, Brake = 0.0, Clutch = 0.0, Pov = -1, Buttons = WheelLogicalButtons.Primary }),
        ("Dir +1.0 + Freio 100% + Embreagem 50% + 1ª Marcha", new WheelOutputState { Steering = 1.0, Throttle = 0.0, Brake = 1.0, Clutch = 0.5, Pov = 9000, Buttons = WheelLogicalButtons.Secondary, EngagedGear = 1, EmitDirectGears = true }),
    };

    foreach (var (label, st) in samples)
    {
        vjoyOut.Send(st, profile);
        Thread.Sleep(50);
        js.Poll();
        var ds = js.GetCurrentState();
        var btns = Enumerable.Range(0, 32).Where(i => ds.Buttons[i]).ToArray();
        Console.WriteLine($"  [{label}]");
        Console.WriteLine($"    DirectInput -> X={ds.X} Y={ds.Y} Z={ds.Z} Rx={ds.RotationX} Ry={ds.RotationY} Rz={ds.RotationZ} S0={ds.Sliders[0]} POV={ds.PointOfViewControllers[0]} Btns=[{string.Join(",", btns)}]");
    }
}
