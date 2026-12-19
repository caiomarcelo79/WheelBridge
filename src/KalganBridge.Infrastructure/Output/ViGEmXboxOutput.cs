using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Mapping;
using KalganBridge.Core.Output;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace KalganBridge.Infrastructure.Output;

/// <summary>Virtual Xbox 360 pad backed by the ViGEmBus driver.</summary>
public sealed class ViGEmXboxOutput : IOutputBackend
{
    public const string VigemDownloadUrl = "https://github.com/nefarius/ViGEmBus/releases/latest";

    private static readonly (XboxButtons Flag, Xbox360Button Button)[] ButtonMap =
    {
        (XboxButtons.DpadUp, Xbox360Button.Up),
        (XboxButtons.DpadDown, Xbox360Button.Down),
        (XboxButtons.DpadLeft, Xbox360Button.Left),
        (XboxButtons.DpadRight, Xbox360Button.Right),
        (XboxButtons.Start, Xbox360Button.Start),
        (XboxButtons.Back, Xbox360Button.Back),
        (XboxButtons.LeftThumb, Xbox360Button.LeftThumb),
        (XboxButtons.RightThumb, Xbox360Button.RightThumb),
        (XboxButtons.LeftShoulder, Xbox360Button.LeftShoulder),
        (XboxButtons.RightShoulder, Xbox360Button.RightShoulder),
        (XboxButtons.Guide, Xbox360Button.Guide),
        (XboxButtons.A, Xbox360Button.A),
        (XboxButtons.B, Xbox360Button.B),
        (XboxButtons.X, Xbox360Button.X),
        (XboxButtons.Y, Xbox360Button.Y),
    };

    private ViGEmClient? _client;
    private IXbox360Controller? _pad;
    private XboxState _last;
    private bool _hasLast;

    /// <summary>Latest rumble request from the game (0..255 each).</summary>
    public byte LargeMotor { get; private set; }
    public byte SmallMotor { get; private set; }

    public OutputBackendKind Kind => OutputBackendKind.ViGEmXbox360;
    public bool IsConnected => _pad is not null;
    public bool IsDriverMissing { get; private set; }
    public string StatusText { get; private set; } = "Desconectado";
    public string DownloadUrl => VigemDownloadUrl;

    /// <summary>Checks whether the ViGEmBus driver is installed.</summary>
    public static bool IsBusInstalled()
    {
        try
        {
            using var client = new ViGEmClient();
            return true;
        }
        catch (VigemBusNotFoundException)
        {
            return false;
        }
    }

    public void Connect(BridgeProfile profile) => Connect();

    /// <exception cref="VigemBusNotFoundException">ViGEmBus not installed.</exception>
    public void Connect()
    {
        if (_pad is not null)
            return;
        try
        {
            _client ??= new ViGEmClient();
            var pad = _client.CreateXbox360Controller();
            pad.AutoSubmitReport = false;
            pad.FeedbackReceived += OnFeedback;
            pad.Connect();
            _pad = pad;
            _hasLast = false;
            IsDriverMissing = false;
            StatusText = "Conectado (Xbox 360 Virtual via ViGEmBus)";
        }
        catch (VigemBusNotFoundException)
        {
            IsDriverMissing = true;
            StatusText = "ViGEmBus não instalado";
            throw;
        }
    }

    public void Disconnect()
    {
        if (_pad is null)
            return;
        _pad.FeedbackReceived -= OnFeedback;
        try { _pad.Disconnect(); } catch (Exception) { }
        _pad = null;
        LargeMotor = SmallMotor = 0;
        StatusText = "Desconectado";
    }

    public void Send(in WheelOutputState state, BridgeProfile profile)
    {
        var xbox = UniversalMapper.ToXboxState(state, profile);
        Send(xbox);
    }

    /// <summary>Sends the state; skipped when unchanged to reduce bus traffic.</summary>
    public void Send(in XboxState state)
    {
        if (_pad is null)
            return;
        if (_hasLast && StateEquals(state, _last))
            return;

        _pad.SetAxisValue(Xbox360Axis.LeftThumbX, state.LeftX);
        _pad.SetAxisValue(Xbox360Axis.LeftThumbY, state.LeftY);
        _pad.SetAxisValue(Xbox360Axis.RightThumbX, state.RightX);
        _pad.SetAxisValue(Xbox360Axis.RightThumbY, state.RightY);
        _pad.SetSliderValue(Xbox360Slider.LeftTrigger, state.LeftTrigger);
        _pad.SetSliderValue(Xbox360Slider.RightTrigger, state.RightTrigger);
        foreach (var (flag, button) in ButtonMap)
            _pad.SetButtonState(button, (state.Buttons & flag) != 0);
        _pad.SubmitReport();

        _last = state;
        _hasLast = true;
    }

    public FfbTelemetry SampleFfb() =>
        new(0, 0, 0, 0, 0, 50, FfbEffectType.None, 0, LargeMotor, SmallMotor, 0, 0);

    private static bool StateEquals(in XboxState a, in XboxState b) =>
        a.LeftX == b.LeftX && a.LeftY == b.LeftY && a.RightX == b.RightX && a.RightY == b.RightY
        && a.LeftTrigger == b.LeftTrigger && a.RightTrigger == b.RightTrigger && a.Buttons == b.Buttons;

    private void OnFeedback(object sender, Xbox360FeedbackReceivedEventArgs e)
    {
        LargeMotor = e.LargeMotor;
        SmallMotor = e.SmallMotor;
    }

    public void Dispose()
    {
        Disconnect();
        _client?.Dispose();
        _client = null;
    }
}
