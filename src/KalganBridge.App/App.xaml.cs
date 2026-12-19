using System.Windows;
using System.Windows.Threading;
using KalganBridge.App.Services;
using KalganBridge.Core.Config;
using KalganBridge.Infrastructure;
using KalganBridge.Infrastructure.SystemTools;

namespace KalganBridge.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private TrayIcon? _tray;
    private DispatcherTimer? _gameWatchTimer;

    public ProfileStore Store { get; } = new();
    public WorkspaceConfig Workspace { get; private set; } = null!;
    public BridgeService Bridge { get; private set; } = null!;

    public event Action<BridgeProfile>? ActiveProfileChanged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, "KalganBridge_SingleInstance_Mutex", out bool isNew);
        if (!isNew)
        {
            System.Windows.MessageBox.Show(
                "O Kalgan Bridge já está em execução (verifique a bandeja do sistema).",
                "Kalgan Bridge",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        Workspace = Store.LoadWorkspace();
        var activeProfile = Workspace.GetActiveProfile();

        MainWindow = new MainWindow();
        var helper = new System.Windows.Interop.WindowInteropHelper(MainWindow);
        helper.EnsureHandle();

        bool startedMinimized = e.Args.Contains("--autostart", StringComparer.OrdinalIgnoreCase)
            && activeProfile.App.StartMinimized;

        if (!startedMinimized)
            MainWindow.Show();

        Bridge = new BridgeService(activeProfile, Workspace.VirtualDevicePlugged);
        Bridge.StatusChanged += status => Dispatcher.BeginInvoke(() => _tray?.SetStatus(status));
        Bridge.Start(helper.Handle);

        _tray = new TrayIcon(this);
        AutoStart.Apply(activeProfile.App.StartWithWindows);

        if (MainWindow is MainWindow mw)
            mw.RefreshDriverDiagnosticsPublic();

        _gameWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _gameWatchTimer.Tick += (_, _) => CheckAutoSwitchProfile();
        _gameWatchTimer.Start();
    }

    public void SetActiveProfile(BridgeProfile profile, bool save = true)
    {
        Workspace.ActiveProfileId = profile.Id;
        if (!Workspace.Profiles.Any(p => string.Equals(p.Id, profile.Id, StringComparison.OrdinalIgnoreCase)))
            Workspace.Profiles.Add(profile);

        Bridge.Profile = profile;
        AutoStart.Apply(profile.App.StartWithWindows);

        if (save)
            Store.SaveWorkspace(Workspace);

        ActiveProfileChanged?.Invoke(profile);
    }

    public void SelectPhysicalDevice(Infrastructure.Input.WheelDeviceInfo device)
    {
        Workspace.ActivateOrCreateRigForDevice(
            device.InstanceGuid,
            device.ProductGuid,
            device.VendorId,
            device.ProductId,
            device.InstanceName);

        var active = Workspace.GetActiveProfile();
        Bridge.Profile = active;
        Bridge.SwitchPhysicalDevice(active.Device);
        Store.SaveWorkspace(Workspace);
        ActiveProfileChanged?.Invoke(active);
    }

    public void AutoMatchConnectedDevice(BridgeSnapshot snap)
    {
        if (!Workspace.AutoSelectPhysicalWheel || snap.DeviceInstanceGuid is not Guid guid || guid == Guid.Empty)
            return;

        var activeRig = Workspace.GetActiveRig();
        if (activeRig.Device.InstanceGuid == guid
            && activeRig.Device.VendorId == snap.DeviceVendorId
            && activeRig.Device.ProductId == snap.DeviceProductId)
        {
            return;
        }

        Workspace.ActivateOrCreateRigForDevice(
            guid,
            snap.DeviceProductGuid,
            snap.DeviceVendorId,
            snap.DeviceProductId,
            snap.DeviceName ?? string.Empty);

        var active = Workspace.GetActiveProfile();
        Bridge.Profile = active;
        Store.SaveWorkspace(Workspace);
        ActiveProfileChanged?.Invoke(active);
    }

    public void ApplyRigTemplate(string templateId)
    {
        if (!Workspace.ApplyTemplateToActiveRig(templateId, preserveDeviceSelector: true))
            return;

        var active = Workspace.GetActiveProfile();
        Bridge.Profile = active;
        Store.SaveWorkspace(Workspace);
        ActiveProfileChanged?.Invoke(active);
    }

    public void SetVirtualPlugged(bool plugged)
    {
        Workspace.VirtualDevicePlugged = plugged;
        Bridge.SetVirtualPlugged(plugged);
        if (!plugged && Workspace.AutoUncloakOnExitOrUnplug)
            HidHideService.DisableCloakSafe();
        Store.SaveWorkspace(Workspace);
        ActiveProfileChanged?.Invoke(Workspace.GetActiveProfile());
    }

    public void SetEffectiveAngle(double degrees)
    {
        var p = Workspace.GetActiveProfile();
        double maxRot = Math.Max(90, p.Steering.WheelRotationDegrees);
        p.Steering.EffectiveAngleDegrees = Math.Clamp(degrees, 90, maxRot);
        Bridge.Profile = p;
        Store.SaveWorkspace(Workspace);
        ActiveProfileChanged?.Invoke(p);
    }

    public void SetTransmissionMode(TransmissionInputMode mode)
    {
        var p = Workspace.GetActiveProfile();
        p.TransmissionMode = mode;
        Bridge.Profile = p;
        Store.SaveWorkspace(Workspace);
        ActiveProfileChanged?.Invoke(p);
    }

    public void SaveWorkspace() => Store.SaveWorkspace(Workspace);

    private void CheckAutoSwitchProfile()
    {
        if (!Workspace.AutoSwitchByGame)
            return;

        var matched = GameProcessWatcher.FindMatchingProfile(Workspace, DriverDiagnostics.IsBackendReady);
        if (matched is null)
            return;

        if (!string.Equals(matched.Id, Workspace.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
            SetActiveProfile(matched, save: true);
    }

    public void ShowMain()
    {
        if (MainWindow is null)
            return;

        MainWindow.Show();
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    public void ExitApp()
    {
        _gameWatchTimer?.Stop();
        _tray?.Dispose();
        _tray = null;
        if (Workspace?.AutoUncloakOnExitOrUnplug == true)
            HidHideService.DisableCloakSafe();
        Bridge?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _gameWatchTimer?.Stop();
        _tray?.Dispose();
        if (Workspace?.AutoUncloakOnExitOrUnplug == true)
            HidHideService.DisableCloakSafe();
        Bridge?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
