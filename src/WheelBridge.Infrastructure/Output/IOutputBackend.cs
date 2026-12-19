using WheelBridge.Core.Config;
using WheelBridge.Core.Ffb;
using WheelBridge.Core.Output;

namespace WheelBridge.Infrastructure.Output;

/// <summary>Abstraction over virtual output device backends (ViGEm Xbox 360, vJoy, USB/IP Logitech).</summary>
public interface IOutputBackend : IDisposable
{
    OutputBackendKind Kind { get; }
    bool IsConnected { get; }
    bool IsDriverMissing { get; }
    string StatusText { get; }
    string DownloadUrl { get; }

    void Connect(BridgeProfile profile);
    void Disconnect();
    void Send(in WheelOutputState state, BridgeProfile profile);
    FfbTelemetry SampleFfb();
}
