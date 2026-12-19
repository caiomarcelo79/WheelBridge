using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using KalganBridge.App.Services;
using KalganBridge.Core.Config;
using KalganBridge.Core.Input;
using KalganBridge.Core.Mapping;
using KalganBridge.Core.Output;
using KalganBridge.Core.UsbIp;
using KalganBridge.Core.Wizard;
using KalganBridge.Infrastructure;
using KalganBridge.Infrastructure.Input;
using KalganBridge.Infrastructure.Output;
using KalganBridge.Infrastructure.SystemTools;

namespace KalganBridge.App;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _uiTimer;
    private MappingWizard? _wizard;
    private BridgeProfile? _wizardProfile;
    private BridgeProfile? _selectedListProfile;
    private bool _loadingUi;
    private bool _isInstallingDriver;
    private Guid? _lastAutoMatchedDeviceGuid;

    // Interactive Button Mapper state
    private readonly List<VirtualButtonSlot> _virtualSlots = new();
    private readonly Button[] _physicalButtonCards = new Button[32];
    private readonly TextBlock[] _physicalButtonSubtitles = new TextBlock[32];
    private VirtualButtonSlot? _capturingSlot;
    private int? _selectedPhysicalButton;
    private readonly bool[] _captureBaseline = new bool[RawInputState.ButtonCount];
    private bool _captureBaselinePending;
    private readonly StringBuilder _liveBtnSb = new(64);
    private readonly StringBuilder _pressedNamesSb = new(64);

    // Pre-allocated frozen brushes to avoid per-tick WPF allocations
    private static readonly SolidColorBrush StatusErrorBrush = Frozen(0xE5, 0x5B, 0x4A);
    private static readonly SolidColorBrush KalkanWarnFgBrush = Frozen(0xFF, 0x7A, 0x6B);
    private static readonly SolidColorBrush LockActiveBgBrush = Frozen(0x6B, 0x26, 0x1D);
    private static readonly SolidColorBrush LockIdleBgBrush = Frozen(0x25, 0x28, 0x34);
    private static readonly SolidColorBrush LockActiveFgBrush = Frozen(0xFF, 0xB7, 0x4D);
    private static readonly SolidColorBrush RpmOffBrush = Frozen(0x2A, 0x2D, 0x39);
    private static readonly SolidColorBrush[] RpmOnBrushes =
    {
        Frozen(0x4C, 0xAF, 0x50),
        Frozen(0x4C, 0xAF, 0x50),
        Frozen(0xF5, 0xB8, 0x41),
        Frozen(0xF5, 0x7C, 0x00),
        Frozen(0xE5, 0x39, 0x35),
    };
    private static readonly SolidColorBrush MapperActiveBg = Frozen(0x1A, 0x3A, 0x2A);
    private static readonly SolidColorBrush MapperNormalVirtBg = Frozen(0x1E, 0x21, 0x2B);
    private static readonly SolidColorBrush MapperCapturingBg = Frozen(0x28, 0x24, 0x16);
    private static readonly SolidColorBrush MapperIdleDot = Frozen(0x36, 0x3A, 0x4A);
    private static readonly SolidColorBrush MapperNormalPhysBg = Frozen(0x18, 0x1B, 0x24);
    private static readonly SolidColorBrush MapperSelectedPhysBorder = Frozen(0xF5, 0xB8, 0x41);
    private static readonly SolidColorBrush MapperIdlePhysBorder = Frozen(0x2E, 0x33, 0x44);
    private static readonly SolidColorBrush MapperAssignedBlue = Frozen(0x60, 0xA5, 0xFA);
    private static readonly SolidColorBrush MapperUnassignedMuted = Frozen(0x78, 0x7E, 0x91);
    private static readonly SolidColorBrush BannerSuccessBg = Frozen(0x16, 0x2E, 0x22);
    private static readonly SolidColorBrush BannerCaptureBg = Frozen(0x1E, 0x2B, 0x48);
    private static readonly SolidColorBrush BannerDefaultBg = Frozen(0x1B, 0x22, 0x34);

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private App CurrentApp => (App)System.Windows.Application.Current;

    public MainWindow()
    {
        InitializeComponent();
        PopulateModeCombos();
        BuildInteractiveButtonMapperUi();
        SourceInitialized += (_, _) => EnableDarkTitleBar();

        Loaded += (_, _) =>
        {
            CurrentApp.ActiveProfileChanged += OnAppActiveProfileChanged;
            RefreshPhysicalDevicesList();
            RefreshProfilesList();
            LoadActiveProfileToUi();
            RefreshButtonMapperBindings();
            RefreshDriverDiagnostics();
        };

        Closing += OnWindowClosing;

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _uiTimer.Tick += (_, _) => UpdateLiveUi();
        _uiTimer.Start();
    }

    private sealed record ComboChoice<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record PhysicalDeviceChoice(WheelDeviceInfo? Device, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record MacroKeyChoice(ushort VirtualKey, string Label)
    {
        public override string ToString() => Label;
    }

    private void PopulateModeCombos()
    {
        var quickChoices = new[]
        {
            new ComboChoice<WheelModel?>(null, "✨ Automático (Melhor driver + detecção de jogo)"),
            new ComboChoice<WheelModel?>(WheelModel.LogitechG29, "Logitech G29 (046D:C24F) — 900°, Câmbio H, RPM LEDs"),
            new ComboChoice<WheelModel?>(WheelModel.LogitechG923, "Logitech G923 (046D:C266) — 900°, Câmbio H, RPM LEDs"),
            new ComboChoice<WheelModel?>(WheelModel.LogitechG920, "Logitech G920 (046D:C262) — 900°, PC/Xbox, Câmbio H"),
            new ComboChoice<WheelModel?>(WheelModel.LogitechG27, "Logitech G27 (046D:C29B) — 900°, Câmbio H, RPM LEDs"),
            new ComboChoice<WheelModel?>(WheelModel.LogitechG25, "Logitech G25 (046D:C299) — 900°, Câmbio H"),
            new ComboChoice<WheelModel?>(WheelModel.LogitechDrivingForceGT, "Logitech Driving Force GT (046D:C29A) — 900°"),
            new ComboChoice<WheelModel?>(WheelModel.ThrustmasterT300RS, "Thrustmaster T300RS (044F:B66E) — 1080° FFB"),
            new ComboChoice<WheelModel?>(WheelModel.ThrustmasterT150, "Thrustmaster T150 (044F:B677) — 1080° FFB"),
            new ComboChoice<WheelModel?>(WheelModel.ThrustmasterT500RS, "Thrustmaster T500RS (044F:B65E) — 1080° FFB"),
            new ComboChoice<WheelModel?>(WheelModel.ThrustmasterTX, "Thrustmaster TX (044F:B669) — 900° FFB"),
            new ComboChoice<WheelModel?>(WheelModel.DirectInputGenericWheel, "Volante Universal DirectInput (vJoy 32 Botões + FFB)"),
            new ComboChoice<WheelModel?>(WheelModel.Xbox360, "Controle Xbox 360 Plug & Play (ViGEmBus)"),
        };

        var wheelChoices = new[]
        {
            new ComboChoice<WheelModel>(WheelModel.LogitechG29, "Logitech G29 (046D:C24F) — 900°, Embreagem, Câmbio H, RPM LEDs"),
            new ComboChoice<WheelModel>(WheelModel.LogitechG923, "Logitech G923 (046D:C266) — 900°, Embreagem, Câmbio H, RPM LEDs"),
            new ComboChoice<WheelModel>(WheelModel.LogitechG920, "Logitech G920 (046D:C262) — 900°, Embreagem, Câmbio H"),
            new ComboChoice<WheelModel>(WheelModel.LogitechG27, "Logitech G27 (046D:C29B) — 900°, Embreagem, Câmbio H, RPM LEDs"),
            new ComboChoice<WheelModel>(WheelModel.LogitechG25, "Logitech G25 (046D:C299) — 900°, Embreagem, Câmbio H"),
            new ComboChoice<WheelModel>(WheelModel.LogitechDrivingForceGT, "Logitech Driving Force GT (046D:C29A) — 900°, Dial + Botões"),
            new ComboChoice<WheelModel>(WheelModel.ThrustmasterT300RS, "Thrustmaster T300RS (044F:B66E) — 1080° FFB"),
            new ComboChoice<WheelModel>(WheelModel.ThrustmasterT150, "Thrustmaster T150 (044F:B677) — 1080° FFB"),
            new ComboChoice<WheelModel>(WheelModel.ThrustmasterT500RS, "Thrustmaster T500RS (044F:B65E) — 1080° FFB"),
            new ComboChoice<WheelModel>(WheelModel.ThrustmasterTX, "Thrustmaster TX (044F:B669) — 900° FFB"),
            new ComboChoice<WheelModel>(WheelModel.DirectInputGenericWheel, "Volante Universal DirectInput (vJoy 32 Botões + FFB)"),
            new ComboChoice<WheelModel>(WheelModel.Xbox360, "Controle Xbox 360 (045E:028E) — Universal Plug & Play"),
        };

        var backendChoices = new[]
        {
            new ComboChoice<OutputBackendKind>(OutputBackendKind.ViGEmXbox360, "ViGEmBus (Controle Xbox 360 — Sem drivers extras)"),
            new ComboChoice<OutputBackendKind>(OutputBackendKind.UsbIpLogitech, "usbip-win2 (USB Real Logitech / Thrustmaster)"),
            new ComboChoice<OutputBackendKind>(OutputBackendKind.VJoyWheel, "vJoy 2.2.x (DirectInput + Force Feedback)"),
        };

        var hidChoices = new[]
        {
            new ComboChoice<UsbHidMode>(UsbHidMode.StandardHidPid, "Standard HID PID (Windows nativo sem G Hub)"),
            new ComboChoice<UsbHidMode>(UsbHidMode.LogitechNative, "Logitech Native (Para Logitech G Hub / LGS)"),
        };

        var shifterChoices = new[]
        {
            new ComboChoice<ShifterOutputMode>(ShifterOutputMode.AutoByModel, "Automático pelo modelo do volante"),
            new ComboChoice<ShifterOutputMode>(ShifterOutputMode.DirectGearButtons, "Marchas diretas (botões 1..7 + Ré)"),
            new ComboChoice<ShifterOutputMode>(ShifterOutputMode.SequentialPulses, "Conversão sequencial (Shift Up / Shift Down)"),
        };

        var lockChoices = new[]
        {
            new ComboChoice<RotationLockMode>(RotationLockMode.Hard, "Trava Rígida (Hard-Lock • Batente máximo)"),
            new ComboChoice<RotationLockMode>(RotationLockMode.Firm, "Firme (Batente forte e curto)"),
            new ComboChoice<RotationLockMode>(RotationLockMode.Soft, "Progressiva (Soft-Lock suave)"),
            new ComboChoice<RotationLockMode>(RotationLockMode.Off, "Desligada (Livre até fim do curso)"),
        };

        var physicalRotChoices = new[]
        {
            new ComboChoice<double>(1080, "1080° (Kalkan G500 / T300)"),
            new ComboChoice<double>(900, "900° (G29 / G920 / PXN)"),
            new ComboChoice<double>(720, "720°"),
            new ComboChoice<double>(540, "540°"),
            new ComboChoice<double>(360, "360°"),
            new ComboChoice<double>(270, "270° (Hori / Genérico)"),
        };

        var axisChoices = Enum.GetValues<AxisId>()
            .Select(a => new ComboChoice<AxisId>(a, a.ToString()))
            .ToArray();

        var templateChoices = BuiltInPresets.CreateRigTemplates()
            .Select(t => new ComboChoice<string>(t.Id, t.Name))
            .ToArray();

        QuickWheelSelectorCombo.ItemsSource = quickChoices;
        ActiveWheelCombo.ItemsSource = wheelChoices;
        ActiveBackendCombo.ItemsSource = backendChoices;
        ActiveHidModeCombo.ItemsSource = hidChoices;
        ActiveShifterModeCombo.ItemsSource = shifterChoices;
        QuickLockModeCombo.ItemsSource = lockChoices;
        LockModeCombo.ItemsSource = lockChoices;
        QuickPhysicalRotCombo.ItemsSource = physicalRotChoices;

        ProfileWheelCombo.ItemsSource = wheelChoices;
        ProfileBackendCombo.ItemsSource = backendChoices;

        RigTemplateCombo.ItemsSource = templateChoices;
        ManualSteerAxisCombo.ItemsSource = axisChoices;
        ManualThrottleAxisCombo.ItemsSource = axisChoices;
        ManualBrakeAxisCombo.ItemsSource = axisChoices;
        ManualClutchAxisCombo.ItemsSource = axisChoices;

        MacroKeyCombo.ItemsSource = BuildMacroKeyChoices();
        if (MacroKeyCombo.Items.Count > 0)
            MacroKeyCombo.SelectedIndex = 0;
    }

    private static MacroKeyChoice[] BuildMacroKeyChoices()
    {
        var list = new List<MacroKeyChoice>
        {
            new(0x20, "Espaço (Freio de mão)"),
            new(0x48, "H (Buzina / Farol)"),
            new(0x45, "E (Motor / Ignição)"),
            new(0x4C, "L (Faróis)"),
            new(0x43, "C (Câmera)"),
            new(0x4D, "M (Mapa)"),
            new(0x52, "R (Rewind / Reset)"),
            new(0x09, "Tab"),
        };
        for (int i = 1; i <= 12; i++)
            list.Add(new MacroKeyChoice((ushort)(0x6F + i), $"F{i}"));
        for (char c = 'A'; c <= 'Z'; c++)
        {
            if (c is 'H' or 'E' or 'L' or 'C' or 'M' or 'R')
                continue;
            list.Add(new MacroKeyChoice(c, c.ToString()));
        }
        for (char d = '0'; d <= '9'; d++)
            list.Add(new MacroKeyChoice(d, d.ToString()));
        return list.ToArray();
    }

    private void OnAppActiveProfileChanged(BridgeProfile profile)
    {
        Dispatcher.Invoke(() =>
        {
            RefreshProfilesList();
            LoadActiveProfileToUi();
            RefreshButtonMapperBindings();
        });
    }

    private void RefreshPhysicalDevicesList()
    {
        if (CurrentApp.Workspace is null)
            return;

        var active = CurrentApp.Workspace.GetActiveProfile();
        ushort? excludeVid = null;
        ushort? excludePid = null;
        if (CurrentApp.Workspace.VirtualDevicePlugged && active.OutputBackend == OutputBackendKind.UsbIpLogitech)
        {
            var vModel = WheelCatalog.IsUsbWheel(active.TargetWheel) ? active.TargetWheel : WheelModel.LogitechG29;
            var vSpec = WheelCatalog.Get(vModel);
            excludeVid = vSpec.VendorId;
            excludePid = vSpec.ProductId;
        }

        using var reader = new DirectInputWheelReader();
        var devices = reader.ListDevices(excludeVirtual: true, excludeVid, excludePid, active.Device.InstanceGuid);

        var choices = new List<PhysicalDeviceChoice>
        {
            new(null, "Seleção automática (Kalkan / Driving / 1º volante conectado)"),
        };
        choices.AddRange(devices.Select(d =>
            new PhysicalDeviceChoice(d, $"{d.InstanceName} ({d.VendorId:X4}:{d.ProductId:X4} • {d.Type})")));

        _loadingUi = true;
        try
        {
            PhysicalDeviceCombo.ItemsSource = choices;

            var snap = CurrentApp.Bridge?.Snapshot;
            Guid? matchGuid = active.Device.InstanceGuid ?? snap?.DeviceInstanceGuid;
            PhysicalDeviceChoice? selected = matchGuid.HasValue
                ? choices.FirstOrDefault(c => c.Device?.InstanceGuid == matchGuid.Value)
                : null;
            selected ??= active.Device.VendorId is ushort vid && active.Device.ProductId is ushort pid && vid != 0
                ? choices.FirstOrDefault(c => c.Device is not null && c.Device.VendorId == vid && c.Device.ProductId == pid)
                : null;
            PhysicalDeviceCombo.SelectedItem = selected ?? choices[0];
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private void LoadActiveProfileToUi()
    {
        if (CurrentApp.Workspace is null)
            return;

        _loadingUi = true;
        try
        {
            var p = CurrentApp.Workspace.GetActiveProfile();

            SelectComboValue<WheelModel?>(QuickWheelSelectorCombo, p.TargetWheel);
            SelectComboValue(ActiveWheelCombo, p.TargetWheel);
            SelectComboValue(ActiveBackendCombo, p.OutputBackend);
            SelectComboValue(ActiveHidModeCombo, p.UsbHidMode);
            SelectComboValue(ActiveShifterModeCombo, p.ShifterMode);
            SelectComboValue(QuickLockModeCombo, p.Steering.LockMode);
            SelectComboValue(LockModeCombo, p.Steering.LockMode);
            SelectPhysicalRotationCombo(p.Steering.WheelRotationDegrees);

            QuickAngleSlider.Maximum = Math.Max(180, p.Steering.WheelRotationDegrees);
            QuickAngleSlider.Value = Math.Clamp(p.Steering.EffectiveAngleDegrees, QuickAngleSlider.Minimum, QuickAngleSlider.Maximum);
            QuickAngleVal.Text = $"{QuickAngleSlider.Value:0}°";
            UpdateAnglePresetHighlights(p.Steering.EffectiveAngleDegrees);

            QuickAutoClutchPaddlesCheck.IsChecked = p.Paddles.AutoClutchOnPaddles;
            UpdateTransmissionModeUi(p.TransmissionMode, p.Paddles.AutoClutchOnPaddles);
            PassThroughUnmappedCheck.IsChecked = p.PassThroughUnmappedButtons;

            SelectComboValue(ManualSteerAxisCombo, p.Steering.Axis.Axis);
            SelectComboValue(ManualThrottleAxisCombo, p.Throttle.Axis.Axis);
            SelectComboValue(ManualBrakeAxisCombo, p.Brake.Axis.Axis);
            SelectComboValue(ManualClutchAxisCombo, p.Clutch.Axis.Axis);
            ManualClutchEnabledCheck.IsChecked = p.Clutch.Enabled;

            string detectedTemplateId = BuiltInPresets.SelectTemplateIdForDevice(
                p.Device.VendorId ?? 0,
                p.Device.ProductId ?? 0,
                p.Device.InstanceName);
            SelectComboValue(RigTemplateCombo, detectedTemplateId);

            ActiveProfileLabel.Text = $"Perfil ativo: {p.Name}";
            ModeGuidanceText.Text = BuildGuidanceSummary(p);

            AutoSwitchGameCheck.IsChecked = CurrentApp.Workspace.AutoSwitchByGame;
            AutoSelectWheelCheck.IsChecked = CurrentApp.Workspace.AutoSelectPhysicalWheel;
            AutoUncloakCheck.IsChecked = CurrentApp.Workspace.AutoUncloakOnExitOrUnplug;
            CompanionXboxCheck.IsChecked = p.EnableCompanionXboxFallback;

            RotationSlider.Value = p.Steering.WheelRotationDegrees;
            AngleSlider.Maximum = Math.Max(180, p.Steering.WheelRotationDegrees);
            AngleSlider.Value = Math.Clamp(p.Steering.EffectiveAngleDegrees, AngleSlider.Minimum, AngleSlider.Maximum);
            DeadzoneSlider.Value = p.Steering.CenterDeadzone * 100.0;
            AntiDeadzoneSlider.Value = p.Steering.AntiDeadzone * 100.0;
            CurveSlider.Value = p.Steering.CurveExponent;
            SoftLockCheck.IsChecked = p.Steering.SoftLockEnabled;
            InvertSteerCheck.IsChecked = p.Steering.Invert;
            AutoRangeGameCheck.IsChecked = p.Steering.AutoRangeFromGame;

            MasterFfbSlider.Value = p.Effects.MasterFfbGain * 100.0;
            ConstantSlider.Value = p.Effects.ConstantGain * 100.0;
            DamperSlider.Value = p.Effects.DamperGain * 100.0;
            SpringSlider.Value = p.Effects.SpringStrength * 100.0;
            RumbleSlider.Value = p.Effects.RumbleGain * 100.0;
            SoftLockStrengthSlider.Value = p.Effects.SoftLockStrength * 100.0;
            MinForceSlider.Value = p.Effects.MinForceBoost * 100.0;
            SpringCheck.IsChecked = p.Effects.SpringEnabled;
            RumbleCheck.IsChecked = p.Effects.RumbleEnabled;
            InvertFfbCheck.IsChecked = p.Effects.InvertFfb;

            ThrottleDeadzoneSlider.Value = p.Throttle.LowerDeadzone * 100.0;
            BrakeDeadzoneSlider.Value = p.Brake.LowerDeadzone * 100.0;
            BrakeCurveSlider.Value = p.Brake.CurveExponent;

            AutoClutchCheck.IsChecked = p.HShifter.AutoClutch;
            AutoStartCheck.IsChecked = p.App.StartWithWindows;
            StartMinimizedCheck.IsChecked = p.App.StartMinimized;

            VirtualPlugBtn.Content = CurrentApp.Workspace.VirtualDevicePlugged
                ? "Desplugar Virtual"
                : "Plugar Virtual";

            UpdateSliderReadouts();
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private static string BuildGuidanceSummary(BridgeProfile p)
    {
        var spec = WheelCatalog.Get(p.TargetWheel);
        string lockDesc = p.Steering.SoftLockEnabled && p.Steering.LockMode != RotationLockMode.Off
            ? $"{p.Steering.LockMode}"
            : "Livre";
        return p.OutputBackend switch
        {
            OutputBackendKind.ViGEmXbox360 =>
                $"Emulando Xbox 360 via ViGEmBus (045E:028E). Plug & Play • Limite: {p.Steering.EffectiveAngleDegrees:0}° ({lockDesc}).",
            OutputBackendKind.UsbIpLogitech =>
                $"Emulando {spec.DisplayName} ({spec.VendorId:X4}:{spec.ProductId:X4}) via USB/IP • Limite: {p.Steering.EffectiveAngleDegrees:0}° ({lockDesc}).",
            OutputBackendKind.VJoyWheel =>
                $"Emulando DirectInput + FFB no vJoy #{p.VJoyDeviceId} (32 botões) • Limite: {p.Steering.EffectiveAngleDegrees:0}° ({lockDesc}).",
            _ => spec.DisplayName,
        };
    }

    private void SelectPhysicalRotationCombo(double rotationDegrees)
    {
        if (QuickPhysicalRotCombo.ItemsSource is not IEnumerable<ComboChoice<double>> items)
            return;
        var match = items.OrderBy(i => Math.Abs(i.Value - rotationDegrees)).FirstOrDefault();
        if (match is not null)
            QuickPhysicalRotCombo.SelectedItem = match;
    }

    private void UpdateAnglePresetHighlights(double activeDegrees)
    {
        var primary = (System.Windows.Media.Brush)FindResource("PrimaryBtn");
        var normal = (System.Windows.Media.Brush)FindResource("ControlBg");
        var border = (System.Windows.Media.Brush)FindResource("ControlBorder");
        var fg = (System.Windows.Media.Brush)FindResource("Fg");

        (Button Btn, double Deg)[] presets =
        {
            (AngleBtn270, 270),
            (AngleBtn360, 360),
            (AngleBtn540, 540),
            (AngleBtn720, 720),
            (AngleBtn900, 900),
            (AngleBtn1080, 1080),
        };
        foreach (var (btn, deg) in presets)
        {
            bool active = Math.Abs(activeDegrees - deg) < 1.0;
            btn.Background = active ? primary : normal;
            btn.BorderBrush = active ? primary : border;
            btn.Foreground = active ? System.Windows.Media.Brushes.White : fg;
        }
    }

    private void UpdateTransmissionModeUi(TransmissionInputMode mode, bool autoClutchOnPaddles)
    {
        var primary = (System.Windows.Media.Brush)FindResource("PrimaryBtn");
        var normal = (System.Windows.Media.Brush)FindResource("ControlBg");
        var border = (System.Windows.Media.Brush)FindResource("ControlBorder");
        var fg = (System.Windows.Media.Brush)FindResource("Fg");

        (Button Btn, TransmissionInputMode Mode)[] buttons =
        {
            (TransBtnHShifter, TransmissionInputMode.HShifterOnly),
            (TransBtnPaddles, TransmissionInputMode.PaddlesOnly),
            (TransBtnBoth, TransmissionInputMode.Both),
        };
        foreach (var (btn, m) in buttons)
        {
            bool active = mode == m;
            btn.Background = active ? primary : normal;
            btn.BorderBrush = active ? primary : border;
            btn.Foreground = active ? System.Windows.Media.Brushes.White : fg;
        }

        TransmissionModeSummary.Text = mode switch
        {
            TransmissionInputMode.HShifterOnly =>
                "Câmbio H ativo — borboletas silenciadas para não disparar trocas acidentais.",
            TransmissionInputMode.PaddlesOnly =>
                autoClutchOnPaddles
                    ? "Borboletas ativas com auto-embreagem — marchas do Câmbio H silenciadas para o jogo aceitar borboletas imediatamente."
                    : "Borboletas ativas — marchas do Câmbio H silenciadas para não travar o jogo.",
            _ =>
                autoClutchOnPaddles
                    ? "Câmbio H e borboletas ativos simultaneamente (auto-embreagem ligada nas borboletas)."
                    : "Câmbio H e borboletas ativos simultaneamente.",
        };
    }

    private void OnQuickWheelSelectorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || CurrentApp.Workspace is null)
            return;

        var chosen = GetSelectedComboValue<WheelModel?>(QuickWheelSelectorCombo);
        if (chosen is null)
        {
            ApplyAutoConfigure();
            return;
        }

        var model = chosen.Value;
        var p = CurrentApp.Workspace.GetActiveProfile();
        p.TargetWheel = model;
        p.OutputBackend = WheelCatalog.RecommendedBackend(model);
        if (WheelCatalog.IsThrustmaster(model))
            p.UsbHidMode = UsbHidMode.StandardHidPid;

        if (model != WheelModel.Xbox360)
            p.Steering.AntiDeadzone = 0.0;

        // Preserve user's chosen rotation limit (270/540/900/1080) clamped only to physical wheel travel.
        p.Steering.EffectiveAngleDegrees = Math.Clamp(p.Steering.EffectiveAngleDegrees, 90, Math.Max(90, p.Steering.WheelRotationDegrees));

        CurrentApp.SetActiveProfile(p);
        CurrentApp.Bridge.RequestBackendReconnect();
        LoadActiveProfileToUi();
        RefreshButtonMapperBindings();
    }

    private void OnAutoConfigureClick(object sender, RoutedEventArgs e) => ApplyAutoConfigure();

    private void ApplyAutoConfigure()
    {
        if (CurrentApp.Workspace is null)
            return;

        var snap = CurrentApp.Bridge.Snapshot;
        WheelDeviceInfo? detected = null;
        if (snap.DeviceInstanceGuid is Guid ig && ig != Guid.Empty)
        {
            CurrentApp.AutoMatchConnectedDevice(snap);
        }
        else
        {
            using var reader = new DirectInputWheelReader();
            detected = reader.ListDevices(excludeVirtual: true).FirstOrDefault();
            if (detected is not null)
                CurrentApp.SelectPhysicalDevice(detected);
        }

        var p = CurrentApp.Workspace.GetActiveProfile();
        string backendNote;
        if (UsbIpCliHelper.IsInstalled())
        {
            p.OutputBackend = OutputBackendKind.UsbIpLogitech;
            if (p.TargetWheel is WheelModel.Xbox360 or WheelModel.DirectInputGenericWheel)
                p.TargetWheel = WheelModel.LogitechG29;
            p.Steering.AntiDeadzone = 0.0;
            backendNote = $"USB/IP ({WheelCatalog.Get(p.TargetWheel).ShortName})";
        }
        else if (VJoyWheelOutput.IsDriverInstalled())
        {
            p.OutputBackend = OutputBackendKind.VJoyWheel;
            p.TargetWheel = WheelModel.DirectInputGenericWheel;
            p.Steering.AntiDeadzone = 0.0;
            backendNote = "vJoy DirectInput (32 botões + FFB)";
        }
        else
        {
            p.OutputBackend = OutputBackendKind.ViGEmXbox360;
            p.TargetWheel = WheelModel.Xbox360;
            backendNote = "Xbox 360 Plug & Play (ViGEmBus)";
        }

        if (p.Steering.SoftLockEnabled && p.Steering.LockMode == RotationLockMode.Off)
            p.Steering.LockMode = RotationLockMode.Hard;

        CurrentApp.SetActiveProfile(p);
        CurrentApp.Bridge.RequestBackendReconnect();
        LoadActiveProfileToUi();
        RefreshButtonMapperBindings();

        string wheelLabel = !string.IsNullOrWhiteSpace(snap.DeviceName)
            ? snap.DeviceName
            : (detected?.InstanceName ?? "nenhum volante físico detectado ainda");
        ModeGuidanceText.Text = $"Auto-configurado: {wheelLabel} → {backendNote} | Limite: {p.Steering.EffectiveAngleDegrees:0}° ({p.Steering.LockMode}).";
    }

    private void OnAnglePresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !double.TryParse(tag, out double deg))
            return;
        ApplyQuickEffectiveAngle(deg);
    }

    private void OnQuickAngleSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi || !IsLoaded || CurrentApp.Workspace is null)
            return;
        QuickAngleVal.Text = $"{QuickAngleSlider.Value:0}°";
        ApplyQuickEffectiveAngle(QuickAngleSlider.Value);
    }

    private void ApplyQuickEffectiveAngle(double degrees)
    {
        var p = CurrentApp.Workspace.GetActiveProfile();
        double maxRot = Math.Max(90, p.Steering.WheelRotationDegrees);
        double clamped = Math.Clamp(degrees, 90, maxRot);
        p.Steering.EffectiveAngleDegrees = clamped;
        if (clamped < maxRot - 2 && p.Steering.LockMode == RotationLockMode.Off)
            p.Steering.LockMode = RotationLockMode.Hard;

        CurrentApp.SetActiveProfile(p);
        LoadActiveProfileToUi();
    }

    private void OnQuickLockModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || CurrentApp.Workspace is null)
            return;
        var mode = GetSelectedComboValue<RotationLockMode>(QuickLockModeCombo);
        var p = CurrentApp.Workspace.GetActiveProfile();
        p.Steering.LockMode = mode;
        p.Steering.SoftLockEnabled = mode != RotationLockMode.Off;
        CurrentApp.SetActiveProfile(p);
        LoadActiveProfileToUi();
    }

    private void OnQuickPhysicalRotChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || CurrentApp.Workspace is null)
            return;
        double rot = GetSelectedComboValue<double>(QuickPhysicalRotCombo);
        if (rot < 90)
            return;
        var p = CurrentApp.Workspace.GetActiveProfile();
        p.Steering.WheelRotationDegrees = rot;
        p.Steering.EffectiveAngleDegrees = Math.Clamp(p.Steering.EffectiveAngleDegrees, 90, rot);
        CurrentApp.Workspace.SyncRigAcrossProfiles(p);
        CurrentApp.SetActiveProfile(p);
        LoadActiveProfileToUi();
    }

    private void OnTransmissionModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !Enum.TryParse<TransmissionInputMode>(tag, out var mode))
            return;
        CurrentApp.SetTransmissionMode(mode);
        LoadActiveProfileToUi();
    }

    private void OnQuickAutoClutchPaddlesChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || CurrentApp.Workspace is null)
            return;
        var p = CurrentApp.Workspace.GetActiveProfile();
        p.Paddles.AutoClutchOnPaddles = QuickAutoClutchPaddlesCheck.IsChecked == true;
        CurrentApp.SetActiveProfile(p);
        UpdateTransmissionModeUi(p.TransmissionMode, p.Paddles.AutoClutchOnPaddles);
    }

    private void OnPassThroughUnmappedChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || CurrentApp.Workspace is null)
            return;
        var p = CurrentApp.Workspace.GetActiveProfile();
        p.PassThroughUnmappedButtons = PassThroughUnmappedCheck.IsChecked == true;
        CurrentApp.SetActiveProfile(p);
    }

    private void OnMacroAssignClick(object sender, RoutedEventArgs e)
    {
        if (CurrentApp.Workspace is null)
            return;
        if (_selectedPhysicalButton is not int physBtn)
        {
            MacroActiveSummary.Text = "Clique primeiro em um botão físico B0..B31 à direita para vincular a uma tecla.";
            return;
        }
        if (MacroKeyCombo.SelectedItem is not MacroKeyChoice keyChoice)
            return;

        var p = CurrentApp.Workspace.GetActiveProfile();
        p.KeyBindings.RemoveAll(k => k.PhysicalButton == physBtn);
        p.KeyBindings.Add(new KeyButtonBinding { PhysicalButton = physBtn, VirtualKey = keyChoice.VirtualKey, Label = keyChoice.Label });
        CurrentApp.Workspace.SyncRigAcrossProfiles(p);
        CurrentApp.SetActiveProfile(p);
        RefreshButtonMapperBindings();
        UpdateMacroSummary(p);
    }

    private void OnMacroClearClick(object sender, RoutedEventArgs e)
    {
        if (CurrentApp.Workspace is null || _selectedPhysicalButton is not int physBtn)
            return;
        var p = CurrentApp.Workspace.GetActiveProfile();
        p.KeyBindings.RemoveAll(k => k.PhysicalButton == physBtn);
        CurrentApp.Workspace.SyncRigAcrossProfiles(p);
        CurrentApp.SetActiveProfile(p);
        RefreshButtonMapperBindings();
        UpdateMacroSummary(p);
    }

    private void UpdateMacroSummary(BridgeProfile p)
    {
        if (_selectedPhysicalButton is int sel)
        {
            var existing = p.KeyBindings.FirstOrDefault(k => k.PhysicalButton == sel);
            MacroActiveSummary.Text = existing is not null
                ? $"Botão B{sel} → Tecla [{existing.Label}] ativa."
                : $"Botão B{sel} selecionado (sem macro de teclado).";
            return;
        }
        MacroActiveSummary.Text = p.KeyBindings.Count > 0
            ? $"Macros ativas: {string.Join(", ", p.KeyBindings.Select(k => $"B{k.PhysicalButton}→{k.Label}"))}"
            : "Selecione um botão B0..B31 acima para opcionalmente vinculá-lo a uma tecla do PC.";
    }

    private static void SelectComboValue<T>(System.Windows.Controls.ComboBox combo, T value)
    {
        if (combo.ItemsSource is not IEnumerable<ComboChoice<T>> items)
            return;
        foreach (var item in items)
        {
            if (EqualityComparer<T>.Default.Equals(item.Value, value))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private static T? GetSelectedComboValue<T>(System.Windows.Controls.ComboBox combo)
    {
        return combo.SelectedItem is ComboChoice<T> item ? item.Value : default;
    }

    private void OnQuickModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || CurrentApp.Workspace is null)
            return;

        var p = CurrentApp.Workspace.GetActiveProfile();
        p.TargetWheel = GetSelectedComboValue<WheelModel>(ActiveWheelCombo);
        p.OutputBackend = GetSelectedComboValue<OutputBackendKind>(ActiveBackendCombo);
        p.UsbHidMode = GetSelectedComboValue<UsbHidMode>(ActiveHidModeCombo);
        p.ShifterMode = GetSelectedComboValue<ShifterOutputMode>(ActiveShifterModeCombo);

        if (p.TargetWheel == WheelModel.Xbox360 && sender == ActiveWheelCombo)
            p.OutputBackend = OutputBackendKind.ViGEmXbox360;

        if (p.OutputBackend != OutputBackendKind.ViGEmXbox360 && p.TargetWheel != WheelModel.Xbox360)
        {
            p.Steering.AntiDeadzone = 0.0;
        }

        p.Steering.EffectiveAngleDegrees = Math.Clamp(p.Steering.EffectiveAngleDegrees, 90, Math.Max(90, p.Steering.WheelRotationDegrees));

        CurrentApp.SetActiveProfile(p);
        CurrentApp.Bridge.RequestBackendReconnect();
        LoadActiveProfileToUi();
        RefreshButtonMapperBindings();
        ModeGuidanceText.Text = BuildGuidanceSummary(p);
    }

    private void OnActivateG29ZeroDeadzoneClick(object sender, RoutedEventArgs e)
    {
        var g29 = CurrentApp.Workspace.Profiles.FirstOrDefault(p => p.Id == "g29-universal");
        if (g29 is null)
        {
            g29 = BuiltInPresets.CreateDefaultCatalog(CurrentApp.Workspace.Rig).First(p => p.Id == "g29-universal");
            CurrentApp.Workspace.Profiles.Insert(0, g29);
        }

        g29.TargetWheel = WheelModel.LogitechG29;
        g29.OutputBackend = OutputBackendKind.UsbIpLogitech;
        g29.ShifterMode = ShifterOutputMode.DirectGearButtons;
        g29.Steering.CenterDeadzone = 0.0;
        g29.Steering.AntiDeadzone = 0.0;
        g29.Steering.CurveExponent = 1.0;
        g29.Throttle.LowerDeadzone = 0.0;
        g29.Throttle.UpperDeadzone = 0.0;
        g29.Brake.LowerDeadzone = 0.0;
        g29.Brake.UpperDeadzone = 0.0;
        g29.Clutch.LowerDeadzone = 0.0;
        g29.Clutch.UpperDeadzone = 0.0;
        g29.HShifter.PulseMs = 28;
        g29.HShifter.GapMs = 22;
        g29.HShifter.AutoClutchLeadMs = 15;

        CurrentApp.SetActiveProfile(g29);
        CurrentApp.Bridge.RequestBackendReconnect();
        LoadActiveProfileToUi();

        if (!UsbIpCliHelper.IsInstalled())
        {
            Tabs.SelectedItem = DriversTab;
            DriverActionResultText.Text = "Modo G29 ativado! Para o Windows e os jogos reconhecerem o G29 USB (046D:C24F) sem usar controle Xbox, clique em 'Instalar usbip-win2' acima e depois em 'Conectar USB/IP'.";
        }
    }

    private void OnPhysicalDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || CurrentApp.Workspace is null)
            return;
        if (PhysicalDeviceCombo.SelectedItem is not PhysicalDeviceChoice choice)
            return;

        if (choice.Device is null)
        {
            var active = CurrentApp.Workspace.GetActiveProfile();
            active.Device = new DeviceSelector();
            CurrentApp.Workspace.SyncRigAcrossProfiles(active);
            CurrentApp.SetActiveProfile(active);
            CurrentApp.Bridge.RequestReopen();
            return;
        }

        _lastAutoMatchedDeviceGuid = choice.Device.InstanceGuid;
        CurrentApp.SelectPhysicalDevice(choice.Device);
    }

    private void OnRefreshPhysicalDevicesClick(object sender, RoutedEventArgs e)
    {
        RefreshPhysicalDevicesList();
    }

    private void OnApplySelectedTemplateClick(object sender, RoutedEventArgs e)
    {
        string? templateId = GetSelectedComboValue<string>(RigTemplateCombo);
        if (string.IsNullOrWhiteSpace(templateId))
            return;

        CurrentApp.ApplyRigTemplate(templateId);
        RefreshPhysicalDevicesList();
        RefreshButtonMapperBindings();
        System.Windows.MessageBox.Show(
            "Template de calibração aplicado e sincronizado com todos os perfis de jogos!",
            "Kalgan Bridge",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void OnResetActiveRigToTemplateClick(object sender, RoutedEventArgs e)
    {
        var snap = CurrentApp.Bridge.Snapshot;
        var active = CurrentApp.Workspace.GetActiveProfile();
        ushort vid = snap.DeviceVendorId != 0 ? snap.DeviceVendorId : (active.Device.VendorId ?? 0);
        ushort pid = snap.DeviceProductId != 0 ? snap.DeviceProductId : (active.Device.ProductId ?? 0);
        string name = snap.DeviceName ?? active.Device.InstanceName ?? string.Empty;

        string templateId = GetSelectedComboValue<string>(RigTemplateCombo)
            ?? BuiltInPresets.SelectTemplateIdForDevice(vid, pid, name);

        CurrentApp.ApplyRigTemplate(templateId);
        RefreshButtonMapperBindings();
        RefreshDriverDiagnostics();
        System.Windows.MessageBox.Show(
            $"Botões e eixos restaurados para o template '{templateId}' e sincronizados com todos os perfis!",
            "Kalgan Bridge",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void OnOpenWizardTabClick(object sender, RoutedEventArgs e)
    {
        Tabs.SelectedItem = CalibrationTab;
    }

    private void OnToggleVirtualPlugClick(object sender, RoutedEventArgs e)
    {
        bool next = !(CurrentApp.Workspace?.VirtualDevicePlugged ?? CurrentApp.Bridge.VirtualDevicePlugged);
        CurrentApp.SetVirtualPlugged(next);
        LoadActiveProfileToUi();
    }

    private void OnQuickOpenDriversClick(object sender, RoutedEventArgs e)
    {
        RefreshDriverDiagnostics();
        Tabs.SelectedItem = DriversTab;
    }

    private void OnOpenButtonMapperClick(object sender, RoutedEventArgs e)
    {
        RefreshButtonMapperBindings();
        Tabs.SelectedItem = ButtonMapperTab;
    }

    private void OnConfigureVJoyClick(object sender, RoutedEventArgs e)
    {
        var active = CurrentApp.Workspace.GetActiveProfile();
        uint devId = active.VJoyDeviceId == 0 ? 1u : active.VJoyDeviceId;
        var (ok, msg) = VJoyWheelOutput.ConfigureVJoyWheelDevice(devId, allowElevation: true);

        active.OutputBackend = OutputBackendKind.VJoyWheel;
        CurrentApp.SetActiveProfile(active);
        CurrentApp.Bridge.RequestBackendReconnect();
        LoadActiveProfileToUi();
        RefreshDriverDiagnostics();
        DriverActionResultText.Text = msg;
        ModeGuidanceText.Text = msg;
    }

    private void OnZeroCenterClick(object sender, RoutedEventArgs e)
    {
        var raw = CurrentApp.Bridge.Snapshot.Raw;
        var active = CurrentApp.Workspace.GetActiveProfile();
        int currentX = raw.GetAxis(active.Steering.Axis.Axis);

        CurrentApp.Workspace.Rig.SteeringAxis.Center = currentX;
        foreach (var profile in CurrentApp.Workspace.Profiles)
        {
            profile.Steering.Axis.Center = currentX;
            profile.Steering.CenterDeadzone = 0.0;
        }

        CurrentApp.SetActiveProfile(active);
        LoadActiveProfileToUi();
    }

    private void OnApplyKalkanDefaultRigClick(object sender, RoutedEventArgs e)
    {
        var active = CurrentApp.Workspace.GetActiveProfile();
        int keepCenter = active.Steering.Axis.Center;
        int keepLeft = active.Steering.Axis.Left;
        int keepRight = active.Steering.Axis.Right;

        var rig = BuiltInPresets.CreateKalkanG500DefaultRig();
        if (keepRight > keepLeft)
        {
            rig.SteeringAxis.Left = keepLeft;
            rig.SteeringAxis.Center = keepCenter;
            rig.SteeringAxis.Right = keepRight;
        }

        CurrentApp.Workspace.Rig = rig;
        foreach (var profile in CurrentApp.Workspace.Profiles)
            rig.ApplyTo(profile);

        active = CurrentApp.Workspace.GetActiveProfile();
        CurrentApp.SetActiveProfile(active);
        RefreshButtonMapperBindings();
        RefreshDriverDiagnostics();
        System.Windows.MessageBox.Show(
            "Mapa completo de 24 botões (B0..B23) e câmbio H do Kalkan G500 aplicado e sincronizado com todos os perfis!",
            "Kalgan Bridge",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void UpdateLiveUi()
    {
        if (CurrentApp.Bridge is null || !IsVisible || WindowState == WindowState.Minimized)
            return;

        var s = CurrentApp.Bridge.Snapshot;
        var active = CurrentApp.Workspace.GetActiveProfile();
        var spec = WheelCatalog.Get(active.TargetWheel);

        StatusDot.Fill = s.Status switch
        {
            BridgeStatus.Active => (System.Windows.Media.Brush)FindResource("Good"),
            BridgeStatus.WaitingForWheel or BridgeStatus.VirtualUnplugged => (System.Windows.Media.Brush)FindResource("Warn"),
            _ => StatusErrorBrush,
        };

        StatusTitle.Text = s.Status switch
        {
            BridgeStatus.Active => $"Ativo — {spec.ShortName} ({s.BackendStatus})",
            BridgeStatus.WaitingForWheel => "Aguardando volante físico DirectInput...",
            BridgeStatus.VirtualUnplugged => "Volante virtual desplugado (telemetria física ativa)",
            BridgeStatus.BusMissing => $"Driver ausente — {s.BackendStatus}",
            BridgeStatus.Error => $"Erro — {s.LastError}",
            _ => "Parado",
        };
        StatusDetail.Text = string.IsNullOrEmpty(s.DeviceName)
            ? s.EffectsStatus
            : $"{s.DeviceName} | {s.EffectsStatus}";
        QuickInstallDriverBtn.Visibility = s.Status == BridgeStatus.BusMissing ? Visibility.Visible : Visibility.Collapsed;
        PhysicalInputGroup.Header = string.IsNullOrWhiteSpace(s.DeviceName)
            ? "Entrada Física (Nenhum volante)"
            : $"Entrada Física ({s.DeviceName})";

        if (s.DeviceInstanceGuid is Guid devGuid && devGuid != Guid.Empty && _lastAutoMatchedDeviceGuid != devGuid)
        {
            _lastAutoMatchedDeviceGuid = devGuid;
            CurrentApp.AutoMatchConnectedDevice(s);
            RefreshPhysicalDevicesList();
        }

        // Detect Kalkan physical PID 2355 vs F201, or display any other physical steering wheel
        if (s.DeviceVendorId == 0x11FF && s.DeviceProductId == 0x2355)
        {
            HardwareModeText.Text = "Kalkan G500: PC/FFB (11FF:2355)";
            HardwareModeText.Foreground = (System.Windows.Media.Brush)FindResource("Good");
            NoFfbWarningBanner.Visibility = Visibility.Collapsed;
        }
        else if (s.DeviceVendorId == 0x11FF && s.DeviceProductId == 0xF201)
        {
            HardwareModeText.Text = "Kalkan G500: Gamepad SEM FFB (11FF:F201)";
            HardwareModeText.Foreground = KalkanWarnFgBrush;
            NoFfbWarningBanner.Visibility = Visibility.Visible;
        }
        else if (s.DeviceVendorId != 0)
        {
            string devLabel = string.IsNullOrWhiteSpace(s.DeviceName) ? "Volante USB" : s.DeviceName;
            HardwareModeText.Text = $"{devLabel} ({s.DeviceVendorId:X4}:{s.DeviceProductId:X4})";
            HardwareModeText.Foreground = (System.Windows.Media.Brush)FindResource("Good");
            NoFfbWarningBanner.Visibility = Visibility.Collapsed;
        }
        else
        {
            HardwareModeText.Text = "Nenhum volante físico ativo";
            HardwareModeText.Foreground = (System.Windows.Media.Brush)FindResource("Warn");
            NoFfbWarningBanner.Visibility = Visibility.Collapsed;
        }

        // Physical Inputs
        double rawSteer = (s.Raw.GetAxis(active.Steering.Axis.Axis) / 65535.0) * 2.0 - 1.0;
        RawSteerBar.Value = rawSteer;
        RawSteerLabel.Text = $"Volante ({active.Steering.Axis.Axis}): {s.Raw.GetAxis(active.Steering.Axis.Axis)}";

        double rawThrottle = s.Raw.GetAxis(active.Throttle.Axis.Axis) / 65535.0;
        RawThrottleBar.Value = rawThrottle;
        RawThrottleLabel.Text = $"Acelerador ({active.Throttle.Axis.Axis}): {rawThrottle * 100:0}%";

        double rawBrake = s.Raw.GetAxis(active.Brake.Axis.Axis) / 65535.0;
        RawBrakeBar.Value = rawBrake;
        RawBrakeLabel.Text = $"Freio ({active.Brake.Axis.Axis}): {rawBrake * 100:0}%";

        double rawClutch = active.Clutch.Enabled ? s.Raw.GetAxis(active.Clutch.Axis.Axis) / 65535.0 : 0.0;
        RawClutchBar.Value = rawClutch;
        RawClutchLabel.Text = active.Clutch.Enabled
            ? $"Embreagem ({active.Clutch.Axis.Axis}): {rawClutch * 100:0}%"
            : "Embreagem: desativada";

        _liveBtnSb.Clear();
        for (int i = 0; i < 32; i++)
        {
            if (s.Raw.IsPressed(i))
            {
                if (_liveBtnSb.Length > 0) _liveBtnSb.Append(", ");
                _liveBtnSb.Append(i);
            }
        }
        int pov0 = s.Raw.Povs.Length > 0 ? s.Raw.Povs[0] : -1;
        RawButtonsLabel.Text = _liveBtnSb.Length == 0
            ? (pov0 >= 0 ? $"Botões físicos: nenhum | POV {pov0 / 100}°" : "Botões físicos: nenhum")
            : (pov0 >= 0 ? $"Botões físicos: {_liveBtnSb} | POV {pov0 / 100}°" : $"Botões físicos: {_liveBtnSb}");

        // Virtual Output
        var w = s.WheelOutput;
        OutSteerBar.Value = w.Steering;
        OutSteerLabel.Text = $"Direção virtual: {w.Steering:+0.00;-0.00;0.00} (U16: {w.SteeringU16})";
        OutThrottleBar.Value = w.Throttle;
        OutThrottleLabel.Text = $"Acelerador virtual: {w.Throttle * 100:0}%";
        OutBrakeBar.Value = w.Brake;
        OutBrakeLabel.Text = $"Freio virtual: {w.Brake * 100:0}%";

        string gearStr = w.EngagedGear switch
        {
            null => "Neutro",
            0 => "Ré (R)",
            int g => $"{g}ª marcha",
        };
        OutGearLabel.Text = $"Câmbio H: {gearStr} | Virtual estimada: {s.Diagnostics.AssumedGear} | Emissão: {(w.EmitDirectGears ? "Direta" : "Sequencial")}";
        OutButtonsLabel.Text = w.Buttons == WheelLogicalButtons.None
            ? $"Botões ativos: nenhum{(w.ShiftUp ? " [Shift+]" : "")}{(w.ShiftDown ? " [Shift-]" : "")}"
            : $"Botões ativos: {w.Buttons}{(w.ShiftUp ? " [Shift+]" : "")}{(w.ShiftDown ? " [Shift-]" : "")}";

        UpdateRpmLeds(s.Ffb.RpmLedsMask);

        // FFB telemetry
        FfbConstantBar.Value = s.Ffb.ConstantForce;
        FfbConstantLabel.Text = $"Constant Force: {s.Ffb.ConstantForce:+0.00;-0.00;0.00} | Soft-Lock: {s.Ffb.SoftLockForce:+0.00;-0.00;0.00}";
        FfbSpringBar.Value = Math.Clamp(s.Ffb.SpringForce + s.Ffb.DamperForce, 0.0, 1.0);
        FfbSpringLabel.Text = $"Spring: {s.Ffb.SpringForce * 100:0}% | Damper: {s.Ffb.DamperForce * 100:0}% | Friction: {s.Ffb.FrictionForce * 100:0}%";

        double combinedTorque = Math.Abs(s.Ffb.LastAppliedTorque) > 0.001
            ? s.Ffb.LastAppliedTorque
            : Math.Clamp(s.Ffb.ConstantForce + s.Ffb.SoftLockForce, -1.0, 1.0);
        FfbFinalBar.Value = combinedTorque;
        FfbFinalLabel.Text = $"Torque aplicado ao volante: {combinedTorque * 100:+0;-0;0}% (Ângulo pedido pelo jogo: {(s.Ffb.RequestedWheelRangeDegrees > 0 ? $"{s.Ffb.RequestedWheelRangeDegrees}°" : "N/A")})";
        FfbRumbleLabel.Text = $"Periódico: {s.Ffb.PeriodicType} ({s.Ffb.PeriodicMagnitude * 100:0}% @ {s.Ffb.PeriodicPeriodMs}ms) | Rumble L={s.LargeMotor} R={s.SmallMotor}";

        double activeLimitDeg = s.Ffb.ActiveEffectiveAngleDegrees >= 90
            ? s.Ffb.ActiveEffectiveAngleDegrees
            : active.Steering.EffectiveAngleDegrees;
        double physicalAngleDeg = s.Diagnostics.SteeringInput * active.Steering.WheelRotationDegrees * 0.5;
        double virtualAngleDeg = w.Steering * (activeLimitDeg * 0.5);

        bool hardLocked = s.Ffb.IsHardLockEngaged;
        LockStatusText.Text = hardLocked
            ? $"🔒 TRAVA ATIVA (±{activeLimitDeg * 0.5:0}°)"
            : (active.Steering.SoftLockEnabled && active.Steering.LockMode != RotationLockMode.Off
                ? $"Livre (limite ±{activeLimitDeg * 0.5:0}°)"
                : "Trava desligada");
        LockStatusBadge.Background = hardLocked ? LockActiveBgBrush : LockIdleBgBrush;
        LockStatusText.Foreground = hardLocked ? LockActiveFgBrush : (System.Windows.Media.Brush)FindResource("Muted");
        QuickAngleLiveSummary.Text =
            $"Ângulo físico: {physicalAngleDeg:+0.0;-0.0;0.0}° | Limite ativo: {activeLimitDeg:0}° (±{activeLimitDeg * 0.5:0}°) | Saída: {w.Steering * 100:+0;-0;0}%";

        // FFB Self-Test status & Calibration Diagnostic Bench readouts
        string ffbReport = CurrentApp.Bridge.FfbTestReport;
        FfbTestResultLabel.Text = ffbReport;

        bool onCalibrationTab = Equals(Tabs.SelectedItem, CalibrationTab);
        if (onCalibrationTab)
        {
            CalibTabFfbReportLabel.Text = ffbReport;

            int rawAxisVal = s.Raw.GetAxis(active.Steering.Axis.Axis);
            int centerOffset = rawAxisVal - active.Steering.Axis.Center;
            string symmetryStatus = Math.Abs(centerOffset) <= 350 && Math.Abs(s.Diagnostics.SteeringInput) < 0.015
                ? "CENTRALIZADO OK"
                : (s.Diagnostics.SteeringInput < 0 ? $"Virado à Esquerda ({physicalAngleDeg:0.0}°)" : $"Virado à Direita (+{physicalAngleDeg:0.0}°)");

            CalibDiagAngleLabel.Text = $"Ângulo Físico: {physicalAngleDeg:+0.0;-0.0;0.0}° | Virtual: {virtualAngleDeg:+0.0;-0.0;0.0}° (Norm: {w.Steering:+0.000;-0.000;0.000}) | Bruto: {rawAxisVal} (Δ{centerOffset:+0;-0;0}) — {symmetryStatus}";
            CalibDiagSteerBar.Value = w.Steering;
            CalibDiagBoundsLabel.Text = $"Limites Calibrados — Esquerda: {active.Steering.Axis.Left} | Centro: {active.Steering.Axis.Center} | Direita: {active.Steering.Axis.Right} | Rotação: {active.Steering.WheelRotationDegrees:0}° (Útil: {active.Steering.EffectiveAngleDegrees:0}°)";
            CalibDiagPedalsLabel.Text = $"Pedais Calibrados — Acelerador: {w.Throttle * 100:0}% (Bruto {s.Raw.GetAxis(active.Throttle.Axis.Axis)}) | Freio: {w.Brake * 100:0}% (Bruto {s.Raw.GetAxis(active.Brake.Axis.Axis)}) | Embreagem: {w.Clutch * 100:0}% (Bruto {s.Raw.GetAxis(active.Clutch.Axis.Axis)})";
            CalibDiagBackendLabel.Text = $"Saída p/ Jogo ({active.OutputBackend}): U16={w.SteeringU16} | XboxLX={s.Output.LeftX} | Status: {s.BackendStatus}";

            if (_wizard is not null && !_wizard.IsFinished && _wizard.Update(s.Raw))
            {
                FinishWizardIfDone();
                RefreshWizardUi();
            }
        }

        // Interactive Button Mapper capture & live updates
        UpdateInteractiveMapperLive(s.Raw, w, active);
    }

    private void UpdateRpmLeds(byte mask)
    {
        RpmLed0.Fill = (mask & (1 << 0)) != 0 ? RpmOnBrushes[0] : RpmOffBrush;
        RpmLed1.Fill = (mask & (1 << 1)) != 0 ? RpmOnBrushes[1] : RpmOffBrush;
        RpmLed2.Fill = (mask & (1 << 2)) != 0 ? RpmOnBrushes[2] : RpmOffBrush;
        RpmLed3.Fill = (mask & (1 << 3)) != 0 ? RpmOnBrushes[3] : RpmOffBrush;
        RpmLed4.Fill = (mask & (1 << 4)) != 0 ? RpmOnBrushes[4] : RpmOffBrush;
    }

    #region Tab 2: Profiles & Games

    private void RefreshProfilesList()
    {
        if (CurrentApp.Workspace is null)
            return;

        string? keepId = _selectedListProfile?.Id ?? CurrentApp.Workspace.ActiveProfileId;
        ProfilesListBox.ItemsSource = null;
        ProfilesListBox.ItemsSource = CurrentApp.Workspace.Profiles;

        var toSelect = CurrentApp.Workspace.Profiles
            .FirstOrDefault(p => string.Equals(p.Id, keepId, StringComparison.OrdinalIgnoreCase))
            ?? CurrentApp.Workspace.GetActiveProfile();

        ProfilesListBox.SelectedItem = toSelect;
    }

    private void OnProfileListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfilesListBox.SelectedItem is not BridgeProfile profile)
            return;

        _selectedListProfile = profile;
        ProfileNameBox.Text = profile.Name;
        ProfileDescBox.Text = profile.Description;
        ProfileExesBox.Text = string.Join(", ", profile.ProcessNames);
        SelectComboValue(ProfileWheelCombo, profile.TargetWheel);
        SelectComboValue(ProfileBackendCombo, profile.OutputBackend);
    }

    private void OnWorkspaceFlagChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || CurrentApp.Workspace is null)
            return;
        CurrentApp.Workspace.AutoSwitchByGame = AutoSwitchGameCheck.IsChecked == true;
        CurrentApp.Workspace.AutoSelectPhysicalWheel = AutoSelectWheelCheck.IsChecked == true;
        CurrentApp.Workspace.AutoUncloakOnExitOrUnplug = AutoUncloakCheck.IsChecked == true;
        CurrentApp.SaveWorkspace();
    }

    private void OnActivateSelectedProfileClick(object sender, RoutedEventArgs e)
    {
        if (_selectedListProfile is null)
            return;
        SaveMetadataInto(_selectedListProfile);
        CurrentApp.SetActiveProfile(_selectedListProfile);
        CurrentApp.Bridge.RequestBackendReconnect();
        LoadActiveProfileToUi();
    }

    private void OnSaveSelectedProfileMetaClick(object sender, RoutedEventArgs e)
    {
        if (_selectedListProfile is null)
            return;
        SaveMetadataInto(_selectedListProfile);
        CurrentApp.SaveWorkspace();
        RefreshProfilesList();

        if (string.Equals(_selectedListProfile.Id, CurrentApp.Workspace.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
        {
            CurrentApp.SetActiveProfile(_selectedListProfile);
            CurrentApp.Bridge.RequestBackendReconnect();
            LoadActiveProfileToUi();
        }
    }

    private void SaveMetadataInto(BridgeProfile profile)
    {
        profile.Name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? profile.Name : ProfileNameBox.Text.Trim();
        profile.Description = ProfileDescBox.Text.Trim();
        profile.ProcessNames = ProfileExesBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        profile.TargetWheel = GetSelectedComboValue<WheelModel>(ProfileWheelCombo);
        profile.OutputBackend = GetSelectedComboValue<OutputBackendKind>(ProfileBackendCombo);
    }

    private void OnDuplicateProfileClick(object sender, RoutedEventArgs e)
    {
        if (_selectedListProfile is null)
            return;

        var copy = ProfileSerializer.Clone(_selectedListProfile);
        copy.Id = $"custom-{Guid.NewGuid().ToString("N")[..6]}";
        copy.Name = $"{_selectedListProfile.Name} (Cópia)";
        CurrentApp.Workspace.Profiles.Add(copy);
        CurrentApp.SaveWorkspace();
        _selectedListProfile = copy;
        RefreshProfilesList();
    }

    private void OnDeleteProfileClick(object sender, RoutedEventArgs e)
    {
        if (_selectedListProfile is null || CurrentApp.Workspace.Profiles.Count <= 1)
            return;

        bool deletingActive = string.Equals(_selectedListProfile.Id, CurrentApp.Workspace.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
        CurrentApp.Workspace.Profiles.Remove(_selectedListProfile);
        _selectedListProfile = CurrentApp.Workspace.Profiles[0];

        if (deletingActive)
            CurrentApp.SetActiveProfile(_selectedListProfile);
        else
            CurrentApp.SaveWorkspace();

        RefreshProfilesList();
        LoadActiveProfileToUi();
    }

    private void OnRestorePresetsClick(object sender, RoutedEventArgs e)
    {
        var defaults = BuiltInPresets.CreateDefaultCatalog(CurrentApp.Workspace.Rig);
        foreach (var preset in defaults)
        {
            var existingIdx = CurrentApp.Workspace.Profiles
                .FindIndex(p => string.Equals(p.Id, preset.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
                CurrentApp.Workspace.Profiles[existingIdx] = preset;
            else
                CurrentApp.Workspace.Profiles.Add(preset);
        }

        CurrentApp.SaveWorkspace();
        RefreshProfilesList();
        LoadActiveProfileToUi();
    }

    private void OnExportProfileClick(object sender, RoutedEventArgs e)
    {
        if (_selectedListProfile is null)
            return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar Perfil de Jogo",
            Filter = "Perfil KalganBridge (*.json)|*.json",
            FileName = $"{_selectedListProfile.Id}.json",
        };
        if (dlg.ShowDialog() != true)
            return;

        CurrentApp.Store.ExportProfile(_selectedListProfile, dlg.FileName);
        System.Windows.MessageBox.Show(
            $"Perfil '{_selectedListProfile.Name}' exportado com sucesso!",
            "Kalgan Bridge",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void OnImportProfileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar Perfil de Jogo",
            Filter = "Perfil KalganBridge (*.json)|*.json",
        };
        if (dlg.ShowDialog() != true)
            return;

        try
        {
            var imported = CurrentApp.Store.ImportProfile(dlg.FileName);
            int idx = CurrentApp.Workspace.Profiles.FindIndex(p => string.Equals(p.Id, imported.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                imported.Id = $"{imported.Id}-{Guid.NewGuid().ToString("N")[..4]}";
                imported.Name = $"{imported.Name} (Importado)";
            }

            CurrentApp.Workspace.GetActiveRig().ApplyTo(imported);
            CurrentApp.Workspace.Profiles.Add(imported);
            CurrentApp.SetActiveProfile(imported);
            _selectedListProfile = imported;
            RefreshProfilesList();
            LoadActiveProfileToUi();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Falha ao importar perfil: {ex.Message}",
                "Kalgan Bridge",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    #endregion

    #region Tab 3: Calibration Wizard

    private void OnWizardStartClick(object sender, RoutedEventArgs e)
    {
        _wizardProfile = ProfileSerializer.Clone(CurrentApp.Workspace.GetActiveProfile());
        _wizard = new MappingWizard(_wizardProfile);
        CurrentApp.Bridge.OutputSuspended = true;
        WizardConfirmBtn.IsEnabled = true;
        WizardSkipBtn.IsEnabled = true;
        RefreshWizardUi();
    }

    private void OnWizardConfirmClick(object sender, RoutedEventArgs e)
    {
        if (_wizard is null)
            return;
        _wizard.Confirm(CurrentApp.Bridge.Snapshot.Raw);
        FinishWizardIfDone();
        RefreshWizardUi();
    }

    private void OnWizardSkipClick(object sender, RoutedEventArgs e)
    {
        if (_wizard is null)
            return;
        _wizard.Skip();
        FinishWizardIfDone();
        RefreshWizardUi();
    }

    private void FinishWizardIfDone()
    {
        if (_wizard is null || !_wizard.IsFinished || _wizardProfile is null)
            return;

        CurrentApp.Workspace.SyncRigAcrossProfiles(_wizardProfile);
        CurrentApp.SetActiveProfile(_wizardProfile);
        CurrentApp.Bridge.OutputSuspended = false;
        WizardConfirmBtn.IsEnabled = false;
        WizardSkipBtn.IsEnabled = false;
    }

    private void RefreshWizardUi()
    {
        if (_wizard is null)
            return;

        if (_wizard.IsFinished)
        {
            WizardProgress.Value = 100;
            WizardStepCount.Text = $"Concluído ({_wizard.Steps.Count}/{_wizard.Steps.Count})";
            WizardPrompt.Text = "Calibração salva e sincronizada para todos os jogos!";
            WizardFeedback.Text = _wizard.LastMessage ?? "";
            return;
        }

        var cur = _wizard.Current!;
        WizardProgress.Value = (double)_wizard.Index / _wizard.Steps.Count * 100.0;
        WizardStepCount.Text = $"Passo {_wizard.Index + 1}/{_wizard.Steps.Count}";
        WizardPrompt.Text = cur.Prompt;
        WizardFeedback.Text = _wizard.LastMessage ?? "";
        WizardConfirmBtn.IsEnabled = cur.Kind != WizardStepKind.Button;
        WizardSkipBtn.IsEnabled = cur.Skippable;
    }

    private void StartFfbTestFromUi(FfbTestMode mode)
    {
        double intensity = FfbTestIntensitySlider is not null
            ? FfbTestIntensitySlider.Value / 100.0
            : 0.75;
        CurrentApp.Bridge.StartFfbTest(mode, intensity);
    }

    private void OnFfbTestFullSweepClick(object sender, RoutedEventArgs e) => StartFfbTestFromUi(FfbTestMode.FullAutoSweep);
    private void OnFfbTestLockClick(object sender, RoutedEventArgs e) => StartFfbTestFromUi(FfbTestMode.RotationLockTest);
    private void OnFfbTestLeftClick(object sender, RoutedEventArgs e) => StartFfbTestFromUi(FfbTestMode.PullLeft);
    private void OnFfbTestRightClick(object sender, RoutedEventArgs e) => StartFfbTestFromUi(FfbTestMode.PullRight);
    private void OnFfbTestSpringClick(object sender, RoutedEventArgs e) => StartFfbTestFromUi(FfbTestMode.CenterSpring);
    private void OnFfbTestVibrationClick(object sender, RoutedEventArgs e) => StartFfbTestFromUi(FfbTestMode.VibrationSine);

    private void OnFfbTestStopClick(object sender, RoutedEventArgs e)
    {
        CurrentApp.Bridge.StopFfbTest();
    }

    private void OnCalibSetLeftLimitClick(object sender, RoutedEventArgs e)
    {
        var raw = CurrentApp.Bridge.Snapshot.Raw;
        var active = CurrentApp.Workspace.GetActiveProfile();
        int currentX = raw.GetAxis(active.Steering.Axis.Axis);
        CurrentApp.Workspace.Rig.SteeringAxis.Left = currentX;
        foreach (var profile in CurrentApp.Workspace.Profiles)
            profile.Steering.Axis.Left = currentX;
        CurrentApp.SetActiveProfile(active);
    }

    private void OnCalibSetRightLimitClick(object sender, RoutedEventArgs e)
    {
        var raw = CurrentApp.Bridge.Snapshot.Raw;
        var active = CurrentApp.Workspace.GetActiveProfile();
        int currentX = raw.GetAxis(active.Steering.Axis.Axis);
        CurrentApp.Workspace.Rig.SteeringAxis.Right = currentX;
        foreach (var profile in CurrentApp.Workspace.Profiles)
            profile.Steering.Axis.Right = currentX;
        CurrentApp.SetActiveProfile(active);
    }

    private void OnCalibResetBoundsClick(object sender, RoutedEventArgs e)
    {
        var active = CurrentApp.Workspace.GetActiveProfile();
        CurrentApp.Workspace.Rig.SteeringAxis.Left = 0;
        CurrentApp.Workspace.Rig.SteeringAxis.Center = 32767;
        CurrentApp.Workspace.Rig.SteeringAxis.Right = 65535;
        foreach (var profile in CurrentApp.Workspace.Profiles)
        {
            profile.Steering.Axis.Left = 0;
            profile.Steering.Axis.Center = 32767;
            profile.Steering.Axis.Right = 65535;
            profile.Steering.CenterDeadzone = 0.0;
        }
        CurrentApp.SetActiveProfile(active);
        LoadActiveProfileToUi();
    }

    private void OnApplyManualAxesClick(object sender, RoutedEventArgs e)
    {
        if (CurrentApp.Workspace is null)
            return;

        var active = CurrentApp.Workspace.GetActiveProfile();
        active.Steering.Axis.Axis = GetSelectedComboValue<AxisId>(ManualSteerAxisCombo);
        active.Throttle.Axis.Axis = GetSelectedComboValue<AxisId>(ManualThrottleAxisCombo);
        active.Brake.Axis.Axis = GetSelectedComboValue<AxisId>(ManualBrakeAxisCombo);
        active.Clutch.Axis.Axis = GetSelectedComboValue<AxisId>(ManualClutchAxisCombo);
        active.Clutch.Enabled = ManualClutchEnabledCheck.IsChecked == true;

        CurrentApp.Workspace.SyncRigAcrossProfiles(active);
        CurrentApp.SetActiveProfile(active);
        LoadActiveProfileToUi();
    }

    private void OnPedalPresetInvertedClick(object sender, RoutedEventArgs e) => ApplyPedalPolarities(released: RawInputState.AxisMax, pressed: 0, combined: false);
    private void OnPedalPresetNormalClick(object sender, RoutedEventArgs e) => ApplyPedalPolarities(released: 0, pressed: RawInputState.AxisMax, combined: false);
    private void OnPedalPresetCombinedClick(object sender, RoutedEventArgs e) => ApplyPedalPolarities(released: 32768, pressed: 0, combined: true);

    private void ApplyPedalPolarities(int released, int pressed, bool combined)
    {
        if (CurrentApp.Workspace is null)
            return;

        var active = CurrentApp.Workspace.GetActiveProfile();
        active.Steering.Axis.Axis = GetSelectedComboValue<AxisId>(ManualSteerAxisCombo);
        var throttleAxis = GetSelectedComboValue<AxisId>(ManualThrottleAxisCombo);
        var brakeAxis = combined ? throttleAxis : GetSelectedComboValue<AxisId>(ManualBrakeAxisCombo);
        var clutchAxis = GetSelectedComboValue<AxisId>(ManualClutchAxisCombo);

        active.Throttle.Axis = new PedalAxisBinding { Axis = throttleAxis, Released = released, Pressed = pressed };
        active.Brake.Axis = new PedalAxisBinding
        {
            Axis = brakeAxis,
            Released = released,
            Pressed = combined ? RawInputState.AxisMax : pressed,
        };
        active.Clutch.Axis = new PedalAxisBinding
        {
            Axis = clutchAxis,
            Released = combined ? RawInputState.AxisMax : released,
            Pressed = combined ? 0 : pressed,
        };
        active.Clutch.Enabled = ManualClutchEnabledCheck.IsChecked == true;

        CurrentApp.Workspace.SyncRigAcrossProfiles(active);
        CurrentApp.SetActiveProfile(active);
        LoadActiveProfileToUi();
    }

    #endregion

    #region Tab 4: Steering, Pedals & FFB

    private void OnTuneSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loadingUi && IsLoaded)
        {
            UpdateSliderReadouts();
            ApplyTuningLive();
        }
    }

    private void OnTuneCheckChanged(object sender, RoutedEventArgs e)
    {
        if (!_loadingUi && IsLoaded)
            ApplyTuningLive();
    }

    private void OnTuneComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingUi && IsLoaded)
            ApplyTuningLive();
    }

    private void UpdateSliderReadouts()
    {
        if (!IsLoaded || RotationVal is null || RumbleVal is null)
            return;

        RotationVal.Text = $"{RotationSlider.Value:0}°";
        AngleVal.Text = $"{AngleSlider.Value:0}°";
        DeadzoneVal.Text = $"{DeadzoneSlider.Value:0.0}%";
        AntiDeadzoneVal.Text = $"{AntiDeadzoneSlider.Value:0.0}%";
        CurveVal.Text = $"{CurveSlider.Value:0.00}";

        MasterFfbVal.Text = $"{MasterFfbSlider.Value:0}%";
        ConstantVal.Text = $"{ConstantSlider.Value:0}%";
        DamperVal.Text = $"{DamperSlider.Value:0}%";
        SpringVal.Text = $"{SpringSlider.Value:0}%";
        RumbleVal.Text = $"{RumbleSlider.Value:0}%";
        SoftLockStrengthVal.Text = $"{SoftLockStrengthSlider.Value:0}%";
        MinForceVal.Text = $"{MinForceSlider.Value:0}%";

        ThrottleDeadzoneVal.Text = $"{ThrottleDeadzoneSlider.Value:0.0}%";
        BrakeDeadzoneVal.Text = $"{BrakeDeadzoneSlider.Value:0.0}%";
        BrakeCurveVal.Text = $"{BrakeCurveSlider.Value:0.00}";
    }

    private void ApplyTuningLive()
    {
        if (CurrentApp.Workspace is null)
            return;

        var p = CurrentApp.Workspace.GetActiveProfile();

        p.Steering.WheelRotationDegrees = RotationSlider.Value;
        AngleSlider.Maximum = Math.Max(180, RotationSlider.Value);
        p.Steering.EffectiveAngleDegrees = Math.Clamp(AngleSlider.Value, 90, Math.Max(90, RotationSlider.Value));
        p.Steering.CenterDeadzone = DeadzoneSlider.Value / 100.0;
        p.Steering.AntiDeadzone = AntiDeadzoneSlider.Value / 100.0;
        p.Steering.CurveExponent = CurveSlider.Value;
        p.Steering.LockMode = GetSelectedComboValue<RotationLockMode>(LockModeCombo);
        p.Steering.SoftLockEnabled = SoftLockCheck.IsChecked == true && p.Steering.LockMode != RotationLockMode.Off;
        p.Steering.Invert = InvertSteerCheck.IsChecked == true;
        p.Steering.AutoRangeFromGame = AutoRangeGameCheck.IsChecked == true;

        p.Effects.MasterFfbGain = MasterFfbSlider.Value / 100.0;
        p.Effects.ConstantGain = ConstantSlider.Value / 100.0;
        p.Effects.DamperGain = DamperSlider.Value / 100.0;
        p.Effects.SpringStrength = SpringSlider.Value / 100.0;
        p.Effects.RumbleGain = RumbleSlider.Value / 100.0;
        p.Effects.SoftLockStrength = SoftLockStrengthSlider.Value / 100.0;
        p.Effects.MinForceBoost = MinForceSlider.Value / 100.0;
        p.Effects.SpringEnabled = SpringCheck.IsChecked == true;
        p.Effects.RumbleEnabled = RumbleCheck.IsChecked == true;
        p.Effects.InvertFfb = InvertFfbCheck.IsChecked == true;
        p.EnableCompanionXboxFallback = CompanionXboxCheck.IsChecked == true;

        p.Throttle.LowerDeadzone = ThrottleDeadzoneSlider.Value / 100.0;
        p.Brake.LowerDeadzone = BrakeDeadzoneSlider.Value / 100.0;
        p.Brake.CurveExponent = BrakeCurveSlider.Value;

        p.HShifter.AutoClutch = AutoClutchCheck.IsChecked == true;
        p.App.StartWithWindows = AutoStartCheck.IsChecked == true;
        p.App.StartMinimized = StartMinimizedCheck.IsChecked == true;

        CurrentApp.Workspace.SyncRigAcrossProfiles(p);
        CurrentApp.SetActiveProfile(p);
        ModeGuidanceText.Text = BuildGuidanceSummary(p);
    }

    private void OnSaveTuningClick(object sender, RoutedEventArgs e)
    {
        ApplyTuningLive();
    }

    #endregion

    #region Interactive Button Mapper (G29 ↔ Kalgan G500)

    private enum VirtualBindKind
    {
        Logical,
        PaddleUp,
        PaddleDown,
        Gear,
        Resync,
    }

    private sealed class VirtualButtonSlot
    {
        public required string Group { get; init; }
        public required string Title { get; init; }
        public required string ShortLabel { get; init; }
        public required VirtualBindKind Kind { get; init; }
        public WheelLogicalButtons Logical { get; init; }
        public int Gear { get; init; }
        public Button? CardButton { get; set; }
        public TextBlock?AssignedLabel { get; set; }
        public Border? IndicatorDot { get; set; }
    }

    private void BuildInteractiveButtonMapperUi()
    {
        _virtualSlots.Clear();
        VirtualButtonsHost.Children.Clear();
        PhysicalButtonsGrid.Children.Clear();

        var definitions = new List<VirtualButtonSlot>
        {
            // Dedicated extra shifter buttons (2 separate buttons on H-shifter body, Forza-bindable!)
            new() { Group = "Botões Extras do Câmbio (2 Botões Separados — Configuráveis no G29 / Forza / Todos os Jogos)", Title = "Extra 1 do Câmbio — High/Low (G29 Btn 22 • Forza OK)", ShortLabel = "Extra 1 (High/Low)", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.ShifterExtra1 },
            new() { Group = "Botões Extras do Câmbio (2 Botões Separados — Configuráveis no G29 / Forza / Todos os Jogos)", Title = "Extra 2 do Câmbio — Freio de Mão / P (G29 Btn 23 • Forza OK)", ShortLabel = "Extra 2 (Park)", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.ShifterExtra2 },
            new() { Group = "Botões Extras do Câmbio (2 Botões Separados — Configuráveis no G29 / Forza / Todos os Jogos)", Title = "Extra 3 Personalizado (+ Plus / G29 Btn 20 • Forza OK)", ShortLabel = "Extra 3 (+ Plus)", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Extra1 },
            new() { Group = "Botões Extras do Câmbio (2 Botões Separados — Configuráveis no G29 / Forza / Todos os Jogos)", Title = "Extra 4 Personalizado (- Minus / G29 Btn 21 • Forza OK)", ShortLabel = "Extra 4 (- Minus)", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Extra2 },

            // Face buttons
            new() { Group = "Botões de Ação (Face Direita G29 / Xbox)", Title = "✕ Cross / A (G29 Btn 1)", ShortLabel = "✕ Cross (A)", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Primary },
            new() { Group = "Botões de Ação (Face Direita G29 / Xbox)", Title = "▢ Square / X (G29 Btn 2)", ShortLabel = "▢ Square (X)", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Tertiary },
            new() { Group = "Botões de Ação (Face Direita G29 / Xbox)", Title = "◯ Circle / B (G29 Btn 3)", ShortLabel = "◯ Circle (B)", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Secondary },
            new() { Group = "Botões de Ação (Face Direita G29 / Xbox)", Title = "△ Triangle / Y (G29 Btn 4)", ShortLabel = "△ Triangle (Y)", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Quaternary },

            // Paddles & Shoulders
            new() { Group = "Borboletas & Ombros (R1 / L1 / R2 / L2)", Title = "Borboleta Direita — Subir Marcha (R1 / Btn 5)", ShortLabel = "Borboleta Dir (R1)", Kind = VirtualBindKind.PaddleUp, Logical = WheelLogicalButtons.RightPaddle },
            new() { Group = "Borboletas & Ombros (R1 / L1 / R2 / L2)", Title = "Borboleta Esquerda — Descer Marcha (L1 / Btn 6)", ShortLabel = "Borboleta Esq (L1)", Kind = VirtualBindKind.PaddleDown, Logical = WheelLogicalButtons.LeftPaddle },
            new() { Group = "Borboletas & Ombros (R1 / L1 / R2 / L2)", Title = "R2 / RB (G29 Btn 7)", ShortLabel = "R2 / RB", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.R2 },
            new() { Group = "Borboletas & Ombros (R1 / L1 / R2 / L2)", Title = "L2 / LB (G29 Btn 8)", ShortLabel = "L2 / LB", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.L2 },

            // Center / Navigation
            new() { Group = "Centro, Analógicos & Guia (Share / Options / L3 / R3 / PS)", Title = "Share / Back (G29 Btn 9)", ShortLabel = "Share / Back", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Back },
            new() { Group = "Centro, Analógicos & Guia (Share / Options / L3 / R3 / PS)", Title = "Options / Start (G29 Btn 10)", ShortLabel = "Options / Start", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Start },
            new() { Group = "Centro, Analógicos & Guia (Share / Options / L3 / R3 / PS)", Title = "R3 / RS (G29 Btn 11)", ShortLabel = "R3 / RS", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.R3 },
            new() { Group = "Centro, Analógicos & Guia (Share / Options / L3 / R3 / PS)", Title = "L3 / LS (G29 Btn 12)", ShortLabel = "L3 / LS", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.L3 },
            new() { Group = "Centro, Analógicos & Guia (Share / Options / L3 / R3 / PS)", Title = "PS / Guia (G29 Btn 25)", ShortLabel = "PS / Guia", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Guide },

            // Exclusive G29 controls
            new() { Group = "Comandos Exclusivos G29 (+ / - / Dial / Enter / Buzina)", Title = "+ Plus (G29 Btn 20)", ShortLabel = "+ Plus", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Plus },
            new() { Group = "Comandos Exclusivos G29 (+ / - / Dial / Enter / Buzina)", Title = "- Minus (G29 Btn 21)", ShortLabel = "- Minus", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Minus },
            new() { Group = "Comandos Exclusivos G29 (+ / - / Dial / Enter / Buzina)", Title = "Dial ↻ Horário (G29 Btn 22)", ShortLabel = "Dial ↻ CW", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.DialCw },
            new() { Group = "Comandos Exclusivos G29 (+ / - / Dial / Enter / Buzina)", Title = "Dial ↺ Anti-horário (G29 Btn 23)", ShortLabel = "Dial ↺ CCW", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.DialCcw },
            new() { Group = "Comandos Exclusivos G29 (+ / - / Dial / Enter / Buzina)", Title = "Enter do Dial (G29 Btn 24)", ShortLabel = "Enter Dial", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Enter },
            new() { Group = "Comandos Exclusivos G29 (+ / - / Dial / Enter / Buzina)", Title = "Buzina / Horn (G29 Btn 26)", ShortLabel = "Buzina", Kind = VirtualBindKind.Logical, Logical = WheelLogicalButtons.Horn },

            // H-Shifter
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "1ª Marcha (G29 Btn 13)", ShortLabel = "1ª Marcha", Kind = VirtualBindKind.Gear, Gear = 1 },
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "2ª Marcha (G29 Btn 14)", ShortLabel = "2ª Marcha", Kind = VirtualBindKind.Gear, Gear = 2 },
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "3ª Marcha (G29 Btn 15)", ShortLabel = "3ª Marcha", Kind = VirtualBindKind.Gear, Gear = 3 },
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "4ª Marcha (G29 Btn 16)", ShortLabel = "4ª Marcha", Kind = VirtualBindKind.Gear, Gear = 4 },
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "5ª Marcha (G29 Btn 17)", ShortLabel = "5ª Marcha", Kind = VirtualBindKind.Gear, Gear = 5 },
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "6ª Marcha (G29 Btn 18)", ShortLabel = "6ª Marcha", Kind = VirtualBindKind.Gear, Gear = 6 },
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "7ª Marcha", ShortLabel = "7ª Marcha", Kind = VirtualBindKind.Gear, Gear = 7 },
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "Marcha a Ré (G29 Btn 19)", ShortLabel = "Marcha a Ré (R)", Kind = VirtualBindKind.Gear, Gear = 0 },
            new() { Group = "Câmbio H (Marchas 1ª a 7ª + Ré + Ressincronizar)", Title = "Ressincronizar Câmbio H", ShortLabel = "Ressincronizar", Kind = VirtualBindKind.Resync },
        };

        foreach (var grp in definitions.GroupBy(d => d.Group))
        {
            var header = new TextBlock
            {
                Text = grp.Key,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x93, 0x99, 0xAD)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
                Margin = new Thickness(2, 8, 0, 4),
            };
            VirtualButtonsHost.Children.Add(header);

            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (var slot in grp)
            {
                var dot = new Border
                {
                    Width = 9,
                    Height = 9,
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x36, 0x3A, 0x4A)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0),
                };

                var titleBlock = new TextBlock
                {
                    Text = slot.Title,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 11.5,
                    Foreground = (System.Windows.Media.Brush)FindResource("Fg"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };

                var assignedBlock = new TextBlock
                {
                    Text = "Kalgan: —",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x60, 0xA5, 0xFA)),
                    Margin = new Thickness(0, 2, 0, 0),
                };

                var textStack = new StackPanel();
                textStack.Children.Add(titleBlock);
                textStack.Children.Add(assignedBlock);

                var rowGrid = new Grid();
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(dot, 0);
                Grid.SetColumn(textStack, 1);
                rowGrid.Children.Add(dot);
                rowGrid.Children.Add(textStack);

                var btn = new Button
                {
                    Content = rowGrid,
                    HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                    Margin = new Thickness(3),
                    Padding = new Thickness(9, 7, 9, 7),
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1E, 0x21, 0x2B)),
                    BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2E, 0x33, 0x44)),
                    BorderThickness = new Thickness(1),
                    Tag = slot,
                };
                btn.Click += OnVirtualSlotClick;

                slot.CardButton = btn;
                slot.AssignedLabel = assignedBlock;
                slot.IndicatorDot = dot;
                _virtualSlots.Add(slot);
                grid.Children.Add(btn);
            }

            VirtualButtonsHost.Children.Add(grid);
        }

        // Physical buttons B0..B31
        for (int i = 0; i < _physicalButtonCards.Length; i++)
        {
            int physIndex = i;
            var title = new TextBlock
            {
                Text = $"Botão B{physIndex}",
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Foreground = (System.Windows.Media.Brush)FindResource("Fg"),
            };
            var sub = new TextBlock
            {
                Text = "Sem função",
                FontSize = 10.5,
                Foreground = (System.Windows.Media.Brush)FindResource("Muted"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0),
            };
            var sp = new StackPanel();
            sp.Children.Add(title);
            sp.Children.Add(sub);

            var card = new Button
            {
                Content = sp,
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                Margin = new Thickness(3),
                Padding = new Thickness(8, 7, 8, 7),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x18, 0x1B, 0x24)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2E, 0x33, 0x44)),
                BorderThickness = new Thickness(1),
                Tag = physIndex,
            };
            card.Click += OnPhysicalButtonCardClick;

            _physicalButtonCards[i] = card;
            _physicalButtonSubtitles[i] = sub;
            PhysicalButtonsGrid.Children.Add(card);
        }
    }

    private void OnVirtualSlotClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: VirtualButtonSlot slot })
            return;

        // If user already clicked a physical button B0..B31 first, bind immediately!
        if (_selectedPhysicalButton is int preselectedPhys)
        {
            AssignPhysicalButtonToSlot(slot, preselectedPhys);
            _selectedPhysicalButton = null;
            _capturingSlot = null;
            MapperBannerBorder.Background = BannerSuccessBg;
            MapperPromptTitle.Text = $"Mapeado com sucesso: {slot.Title}  ←  Volante B{preselectedPhys}";
            MapperPromptSubtitle.Text = "Configuração salva e aplicada a todos os perfis! Clique em outro botão virtual ou físico para continuar.";
            MapperClearBtn.IsEnabled = false;
            MapperCancelBtn.IsEnabled = false;
            RefreshButtonMapperBindings();
            return;
        }

        _capturingSlot = slot;
        _captureBaselinePending = true;
        MapperBannerBorder.Background = BannerCaptureBg;
        MapperPromptTitle.Text = $"AGUARDANDO BOTÃO DO VOLANTE FÍSICO → {slot.Title}";
        MapperPromptSubtitle.Text = "Aperte agora o botão físico desejado no seu volante/câmbio (ou clique em um dos botões B0..B31 à direita).";
        MapperClearBtn.IsEnabled = true;
        MapperCancelBtn.IsEnabled = true;
        RefreshButtonMapperBindings();
    }

    private void OnPhysicalButtonCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int physBtn })
            return;

        if (_capturingSlot is not null)
        {
            var slot = _capturingSlot;
            AssignPhysicalButtonToSlot(slot, physBtn);
            _capturingSlot = null;
            _selectedPhysicalButton = null;
            MapperBannerBorder.Background = BannerSuccessBg;
            MapperPromptTitle.Text = $"Mapeado com sucesso: {slot.Title}  ←  Volante B{physBtn}";
            MapperPromptSubtitle.Text = "Configuração salva e aplicada a todos os perfis! Clique em outro botão para continuar.";
            MapperClearBtn.IsEnabled = false;
            MapperCancelBtn.IsEnabled = false;
            RefreshButtonMapperBindings();
            return;
        }

        // Select physical button first so user can click a virtual button next
        _selectedPhysicalButton = _selectedPhysicalButton == physBtn ? null : physBtn;
        if (_selectedPhysicalButton is int sel)
        {
            MapperBannerBorder.Background = BannerCaptureBg;
            MapperPromptTitle.Text = $"Botão Físico Volante B{sel} selecionado";
            MapperPromptSubtitle.Text = $"Agora clique em qualquer botão virtual ou marcha do Câmbio H à esquerda para atribuir ao Botão B{sel}.";
            MapperCancelBtn.IsEnabled = true;
        }
        else
        {
            ResetMapperBanner();
        }
        RefreshButtonMapperBindings();
    }

    private void OnMapperClearTargetClick(object sender, RoutedEventArgs e)
    {
        if (_capturingSlot is null)
            return;

        ClearSlotBinding(_capturingSlot);
        string clearedName = _capturingSlot.Title;
        _capturingSlot = null;
        _selectedPhysicalButton = null;
        MapperBannerBorder.Background = BannerDefaultBg;
        MapperPromptTitle.Text = $"Vínculo removido: {clearedName}";
        MapperPromptSubtitle.Text = "Clique em qualquer botão virtual do G29 para mapear novamente.";
        MapperClearBtn.IsEnabled = false;
        MapperCancelBtn.IsEnabled = false;
        RefreshButtonMapperBindings();
    }

    private void OnMapperCancelCaptureClick(object sender, RoutedEventArgs e)
    {
        _capturingSlot = null;
        _selectedPhysicalButton = null;
        ResetMapperBanner();
        RefreshButtonMapperBindings();
    }

    private void ResetMapperBanner()
    {
        MapperBannerBorder.Background = BannerDefaultBg;
        MapperPromptTitle.Text = "Mapeador Interativo: Volante Virtual ↔ Volante Físico";
        MapperPromptSubtitle.Text = "1) Clique em um botão virtual à esquerda  →  2) Aperte o botão real no seu volante/câmbio físico (ou clique em B0..B31 à direita).";
        MapperClearBtn.IsEnabled = false;
        MapperCancelBtn.IsEnabled = false;
    }

    private void ClearSlotBinding(VirtualButtonSlot slot)
    {
        var p = CurrentApp.Workspace.GetActiveProfile();
        switch (slot.Kind)
        {
            case VirtualBindKind.PaddleUp:
                p.Paddles.ShiftUpButton = -1;
                p.LogicalButtons.RemoveAll(b => b.Target == WheelLogicalButtons.RightPaddle);
                break;
            case VirtualBindKind.PaddleDown:
                p.Paddles.ShiftDownButton = -1;
                p.LogicalButtons.RemoveAll(b => b.Target == WheelLogicalButtons.LeftPaddle);
                break;
            case VirtualBindKind.Gear:
                p.HShifter.Gears.RemoveAll(g => g.Gear == slot.Gear);
                break;
            case VirtualBindKind.Resync:
                p.HShifter.ResyncButton = -1;
                break;
            case VirtualBindKind.Logical:
                p.LogicalButtons.RemoveAll(b => b.Target == slot.Logical);
                var xb = UniversalMapper.LogicalToXbox(slot.Logical);
                if (xb != XboxButtons.None)
                    p.Buttons.RemoveAll(b => b.Target == xb);
                break;
        }

        CurrentApp.Workspace.SyncRigAcrossProfiles(p);
        CurrentApp.SetActiveProfile(p);
    }

    private void AssignPhysicalButtonToSlot(VirtualButtonSlot slot, int physBtn)
    {
        var p = CurrentApp.Workspace.GetActiveProfile();

        // Remove stale legacy Xbox bindings attached to this same physical button so they never shadow the new target.
        p.Buttons.RemoveAll(b => b.PhysicalButton == physBtn);

        switch (slot.Kind)
        {
            case VirtualBindKind.PaddleUp:
                p.Paddles.ShiftUpButton = physBtn;
                p.LogicalButtons.RemoveAll(b => b.Target == WheelLogicalButtons.RightPaddle);
                p.LogicalButtons.Add(new WheelButtonBinding { PhysicalButton = physBtn, Target = WheelLogicalButtons.RightPaddle });
                break;

            case VirtualBindKind.PaddleDown:
                p.Paddles.ShiftDownButton = physBtn;
                p.LogicalButtons.RemoveAll(b => b.Target == WheelLogicalButtons.LeftPaddle);
                p.LogicalButtons.Add(new WheelButtonBinding { PhysicalButton = physBtn, Target = WheelLogicalButtons.LeftPaddle });
                break;

            case VirtualBindKind.Gear:
                p.HShifter.Gears.RemoveAll(g => g.Gear == slot.Gear || g.Button == physBtn);
                p.HShifter.Gears.Add(new GearBinding { Gear = slot.Gear, Button = physBtn });
                p.HShifter.Gears = p.HShifter.Gears.OrderBy(g => g.Gear).ToList();
                p.HShifter.Enabled = p.HShifter.Gears.Count > 0;
                if (p.HShifter.Gears.Count > 0)
                    p.HShifter.MaxGear = Math.Max(1, p.HShifter.Gears.Max(g => g.Gear));
                break;

            case VirtualBindKind.Resync:
                p.HShifter.ResyncButton = physBtn;
                break;

            case VirtualBindKind.Logical:
                p.LogicalButtons.RemoveAll(b => b.Target == slot.Logical || b.PhysicalButton == physBtn);
                p.LogicalButtons.Add(new WheelButtonBinding { PhysicalButton = physBtn, Target = slot.Logical });

                var xb = UniversalMapper.LogicalToXbox(slot.Logical);
                if (xb != XboxButtons.None)
                {
                    p.Buttons.RemoveAll(b => b.Target == xb);
                    p.Buttons.Add(new ButtonBinding { PhysicalButton = physBtn, Target = xb });
                }
                break;
        }

        CurrentApp.Workspace.SyncRigAcrossProfiles(p);
        CurrentApp.SetActiveProfile(p);
    }

    private int? GetAssignedPhysicalButton(VirtualButtonSlot slot, BridgeProfile p)
    {
        switch (slot.Kind)
        {
            case VirtualBindKind.PaddleUp:
                if (p.Paddles.ShiftUpButton >= 0)
                    return p.Paddles.ShiftUpButton;
                break;
            case VirtualBindKind.PaddleDown:
                if (p.Paddles.ShiftDownButton >= 0)
                    return p.Paddles.ShiftDownButton;
                break;
            case VirtualBindKind.Gear:
                var g = p.HShifter.Gears.FirstOrDefault(x => x.Gear == slot.Gear);
                if (g is not null && g.Button >= 0)
                    return g.Button;
                break;
            case VirtualBindKind.Resync:
                if (p.HShifter.ResyncButton >= 0)
                    return p.HShifter.ResyncButton;
                break;
            case VirtualBindKind.Logical:
                var lb = p.LogicalButtons.FirstOrDefault(x => x.Target == slot.Logical);
                if (lb is not null && lb.PhysicalButton >= 0)
                    return lb.PhysicalButton;
                var xb = UniversalMapper.LogicalToXbox(slot.Logical);
                if (xb != XboxButtons.None)
                {
                    var bb = p.Buttons.FirstOrDefault(x => x.Target == xb);
                    if (bb is not null && bb.PhysicalButton >= 0)
                        return bb.PhysicalButton;
                }
                break;
        }
        return null;
    }

    private void RefreshButtonMapperBindings()
    {
        if (CurrentApp.Workspace is null || _virtualSlots.Count == 0)
            return;

        var p = CurrentApp.Workspace.GetActiveProfile();
        int cardCount = _physicalButtonCards.Length;
        var perPhysLabels = new List<string>[cardCount];
        for (int i = 0; i < cardCount; i++)
            perPhysLabels[i] = new List<string>();

        foreach (var slot in _virtualSlots)
        {
            int? phys = GetAssignedPhysicalButton(slot, p);
            if (slot.AssignedLabel is not null)
            {
                if (phys is int b)
                {
                    string virtDesc = slot.Kind == VirtualBindKind.Logical
                        ? $"  →  {LogitechReportEncoder.DescribeVirtualButtonForLogical(slot.Logical, p.TargetWheel)}"
                        : "";
                    slot.AssignedLabel.Text = $"Físico: B{b}{virtDesc}";
                }
                else
                {
                    slot.AssignedLabel.Text = "Não mapeado (clique para definir)";
                }
                slot.AssignedLabel.Foreground = phys.HasValue ? MapperAssignedBlue : MapperUnassignedMuted;
            }

            if (phys is int idx && idx >= 0 && idx < cardCount)
                perPhysLabels[idx].Add(slot.ShortLabel);

            if (slot.CardButton is not null)
            {
                bool isCapturing = ReferenceEquals(slot, _capturingSlot);
                slot.CardButton.BorderBrush = isCapturing ? MapperSelectedPhysBorder : MapperIdlePhysBorder;
                slot.CardButton.BorderThickness = isCapturing ? new Thickness(2) : new Thickness(1);
            }
        }

        foreach (var kb in p.KeyBindings)
        {
            if (kb.PhysicalButton >= 0 && kb.PhysicalButton < cardCount)
                perPhysLabels[kb.PhysicalButton].Add($"[Tecla: {kb.Label}]");
        }

        for (int i = 0; i < cardCount; i++)
        {
            _physicalButtonSubtitles[i].Text = perPhysLabels[i].Count > 0
                ? string.Join(" + ", perPhysLabels[i])
                : "Sem função (clique p/ mapear)";
            _physicalButtonSubtitles[i].Foreground = perPhysLabels[i].Count > 0
                ? MapperAssignedBlue
                : (System.Windows.Media.Brush)FindResource("Muted");
        }

        UpdateMacroSummary(p);
    }

    private void UpdateInteractiveMapperLive(RawInputState raw, in WheelOutputState w, BridgeProfile p)
    {
        if (_virtualSlots.Count == 0)
            return;

        // If waiting for a physical button press to capture:
        if (_capturingSlot is not null)
        {
            if (_captureBaselinePending)
            {
                Array.Copy(raw.Buttons, _captureBaseline, _captureBaseline.Length);
                _captureBaselinePending = false;
            }
            else
            {
                int newlyPressed = -1;
                int limit = Math.Min(RawInputState.ButtonCount, raw.Buttons.Length);
                for (int i = 0; i < limit; i++)
                {
                    if (raw.Buttons[i] && !_captureBaseline[i])
                    {
                        newlyPressed = i;
                        break;
                    }
                    if (!raw.Buttons[i])
                        _captureBaseline[i] = false;
                }

                if (newlyPressed >= 0)
                {
                    var slot = _capturingSlot;
                    AssignPhysicalButtonToSlot(slot, newlyPressed);
                    _capturingSlot = null;
                    _selectedPhysicalButton = null;
                    MapperBannerBorder.Background = BannerSuccessBg;
                    MapperPromptTitle.Text = $"Mapeado com sucesso: {slot.Title}  ←  Volante B{newlyPressed}";
                    MapperPromptSubtitle.Text = "Configuração salva e sincronizada para todos os perfis!";
                    MapperClearBtn.IsEnabled = false;
                    MapperCancelBtn.IsEnabled = false;
                    RefreshButtonMapperBindings();
                }
            }
        }

        // Skip redrawing 60+ button cards when the user is on another tab.
        if (!Equals(Tabs.SelectedItem, ButtonMapperTab))
            return;

        var activeDot = (System.Windows.Media.Brush)FindResource("Good");

        foreach (var slot in _virtualSlots)
        {
            bool isActive = slot.Kind switch
            {
                VirtualBindKind.PaddleUp => w.ShiftUp || w.Has(WheelLogicalButtons.RightPaddle),
                VirtualBindKind.PaddleDown => w.ShiftDown || w.Has(WheelLogicalButtons.LeftPaddle),
                VirtualBindKind.Gear => w.EngagedGear == slot.Gear,
                VirtualBindKind.Resync => p.HShifter.ResyncButton >= 0 && raw.IsPressed(p.HShifter.ResyncButton),
                VirtualBindKind.Logical => w.Has(slot.Logical),
                _ => false,
            };

            if (slot.IndicatorDot is not null)
                slot.IndicatorDot.Background = isActive ? activeDot : MapperIdleDot;

            if (slot.CardButton is not null)
            {
                if (ReferenceEquals(slot, _capturingSlot))
                    slot.CardButton.Background = MapperCapturingBg;
                else
                    slot.CardButton.Background = isActive ? MapperActiveBg : MapperNormalVirtBg;
            }
        }

        _pressedNamesSb.Clear();
        for (int i = 0; i < _physicalButtonCards.Length; i++)
        {
            bool pressed = raw.IsPressed(i);
            bool selected = _selectedPhysicalButton == i;
            if (pressed)
            {
                if (_pressedNamesSb.Length > 0) _pressedNamesSb.Append(", ");
                _pressedNamesSb.Append('B').Append(i);
            }

            var card = _physicalButtonCards[i];
            if (card is not null)
            {
                card.Background = pressed ? MapperActiveBg : (selected ? MapperCapturingBg : MapperNormalPhysBg);
                card.BorderBrush = selected ? MapperSelectedPhysBorder : (pressed ? activeDot : MapperIdlePhysBorder);
                card.BorderThickness = (selected || pressed) ? new Thickness(2) : new Thickness(1);
            }
        }

        MapperPhysicalLiveLabel.Text = _pressedNamesSb.Length > 0
            ? $"Botões físicos pressionados agora: {_pressedNamesSb}"
            : "Pressione qualquer botão no volante físico para destacar ao vivo...";

        int pov = raw.Povs.Length > 0 ? raw.Povs[0] : -1;
        MapperPovLiveLabel.Text = pov >= 0
            ? $"D-Pad / POV Físico: {pov / 100}° ({InputMapper.PovToDpad(pov)})"
            : "D-Pad / POV Físico: Centro";
    }

    #endregion

    #region Tab 5: Drivers & Tools

    public void RefreshDriverDiagnosticsPublic() => RefreshDriverDiagnostics();

    private void RefreshDriverDiagnostics()
    {
        using var reader = new DirectInputWheelReader();
        var devices = reader.ListDevices(excludeVirtual: false);
        var health = DriverDiagnostics.Inspect(devices);

        SetDriverText(VigemStatusText, health.ViGEmBusInstalled, "Instalado (Pronto)", "Não instalado");
        SetDriverText(UsbIpStatusText, health.UsbIpInstalled, "Instalado (usbip.exe encontrado)", "Opcional — instale usbip-win2 para emular USB Logitech");

        if (health.VJoyInstalled && VJoyNative.EnsureLoaded())
        {
            int btns = VJoyNative.GetVJDButtonNumber(1);
            bool ffb = VJoyNative.IsDeviceFfb(1);
            bool fullCfg = btns >= 24 && ffb;
            SetDriverText(
                VJoyStatusText,
                fullCfg,
                $"Pronto (vJoy #1: {btns} botões + POV + FFB Ativo)",
                $"Instalado (vJoy #1 com {btns} botões, FFB={(ffb ? "Sim" : "Não")} — clique em 'Configurar vJoy')");
        }
        else
        {
            SetDriverText(VJoyStatusText, false, "", "Opcional — instale njz3/vJoy 2.2.x");
        }

        SetDriverText(HidHideStatusText, health.HidHideInstalled, "Instalado (HidHideCLI pronto)", "Recomendado quando usar USB/IP ou vJoy");
        SetDriverText(LogitechStatusText, health.LogitechSoftwareInstalled, "Instalado", "Opcional (não necessário no modo Standard HID PID)");

        int offlineCount = DriverInstallerService.GetOfflineDriverCount(typeof(MainWindow).Assembly);
        AllInOneBundleStatusText.Text = offlineCount == 4
            ? "Pacote All-in-One offline: 4/4 drivers embutidos/locais prontos"
            : $"Drivers locais/embutidos: {offlineCount}/4 (demais baixam automaticamente)";
    }

    private void SetDriverText(TextBlock target, bool ok, string okText, string missingText)
    {
        target.Text = ok ? okText : missingText;
        target.Foreground = ok
            ? (System.Windows.Media.Brush)FindResource("Good")
            : (System.Windows.Media.Brush)FindResource("Warn");
    }

    private void OnRefreshDriversClick(object sender, RoutedEventArgs e)
    {
        RefreshDriverDiagnostics();
        DriverActionResultText.Text = "Diagnóstico atualizado.";
    }

    private void OnInstallVigemClick(object sender, RoutedEventArgs e) => _ = InstallDriverFromUiAsync(VirtualDriverKind.ViGEmBus);
    private void OnInstallUsbIpClick(object sender, RoutedEventArgs e) => _ = InstallDriverFromUiAsync(VirtualDriverKind.UsbIpWin2);
    private void OnInstallVJoyClick(object sender, RoutedEventArgs e) => _ = InstallDriverFromUiAsync(VirtualDriverKind.VJoy);
    private void OnInstallHidHideClick(object sender, RoutedEventArgs e) => _ = InstallDriverFromUiAsync(VirtualDriverKind.HidHide);
    private void OnInstallAllDriversClick(object sender, RoutedEventArgs e) => _ = InstallAllDriversFromUiAsync();

    private async Task InstallAllDriversFromUiAsync()
    {
        if (_isInstallingDriver)
            return;

        _isInstallingDriver = true;
        SetInstallButtonsEnabled(false);
        DriverInstallProgress.Visibility = Visibility.Visible;
        DriverInstallProgress.Value = 0;

        try
        {
            var progress = new Progress<(string Stage, double Percent)>(update =>
            {
                DriverActionResultText.Text = update.Stage;
                DriverInstallProgress.Value = update.Percent;
            });

            var (ok, summary) = await DriverInstallerService.InstallAllMissingDriversAsync(progress);
            DriverActionResultText.Text = summary;
            RefreshDriverDiagnostics();
            if (ok)
                CurrentApp.Bridge.RequestBackendReconnect();
        }
        finally
        {
            DriverInstallProgress.Visibility = Visibility.Collapsed;
            SetInstallButtonsEnabled(true);
            _isInstallingDriver = false;
        }
    }

    private async Task InstallDriverFromUiAsync(VirtualDriverKind kind)
    {
        if (_isInstallingDriver)
            return;

        _isInstallingDriver = true;
        SetInstallButtonsEnabled(false);
        DriverInstallProgress.Visibility = Visibility.Visible;
        DriverInstallProgress.Value = 0;

        try
        {
            var progress = new Progress<(string Stage, double Percent)>(update =>
            {
                DriverActionResultText.Text = update.Stage;
                DriverInstallProgress.Value = update.Percent;
            });

            var (ok, message) = await DriverInstallerService.InstallDriverAsync(kind, progress);
            DriverActionResultText.Text = message;
            RefreshDriverDiagnostics();
            if (ok)
                CurrentApp.Bridge.RequestBackendReconnect();
        }
        finally
        {
            DriverInstallProgress.Visibility = Visibility.Collapsed;
            SetInstallButtonsEnabled(true);
            _isInstallingDriver = false;
        }
    }

    private void SetInstallButtonsEnabled(bool enabled)
    {
        InstallAllDriversBtn.IsEnabled = enabled;
        InstallVigemBtn.IsEnabled = enabled;
        InstallUsbIpBtn.IsEnabled = enabled;
        InstallVJoyBtn.IsEnabled = enabled;
        InstallHidHideBtn.IsEnabled = enabled;
    }

    private void OnUsbIpAttachClick(object sender, RoutedEventArgs e)
    {
        var res = UsbIpCliHelper.AttachLocal();
        DriverActionResultText.Text = res.Output;
        RefreshDriverDiagnostics();
    }

    private void OnUsbIpDetachClick(object sender, RoutedEventArgs e)
    {
        var res = UsbIpCliHelper.DetachAll();
        DriverActionResultText.Text = res.Output;
    }

    private void OnHidHideOnClick(object sender, RoutedEventArgs e) => ToggleCurrentHardwareHidHide(true);
    private void OnHidHideOffClick(object sender, RoutedEventArgs e) => ToggleCurrentHardwareHidHide(false);

    private void ToggleCurrentHardwareHidHide(bool hide)
    {
        var snap = CurrentApp.Bridge.Snapshot;
        var active = CurrentApp.Workspace.GetActiveProfile();
        ushort vid = snap.DeviceVendorId != 0 ? snap.DeviceVendorId : (active.Device.VendorId ?? 0);
        ushort pid = snap.DeviceProductId != 0 ? snap.DeviceProductId : (active.Device.ProductId ?? 0);

        var res = HidHideService.SetDeviceHiddenForHardware(hide, vid, pid, allowElevation: true);
        DriverActionResultText.Text = res.Message;
    }

    private void OnOpenUrlClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url })
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }

    #endregion

    private void OnReopenWheelClick(object sender, RoutedEventArgs e)
    {
        CurrentApp.Bridge.RequestReopen();
        CurrentApp.Bridge.RequestBackendReconnect();
    }

    private void OnResyncGearClick(object sender, RoutedEventArgs e)
    {
        CurrentApp.Bridge.SetAssumedGear(1);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    private void EnableDarkTitleBar()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
                return;

            int useDark = 1;
            const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
            const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
            if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
        }
        catch { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
