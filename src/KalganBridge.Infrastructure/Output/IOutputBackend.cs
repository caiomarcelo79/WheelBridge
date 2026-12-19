using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using KalganBridge.Core.Output;

namespace KalganBridge.Infrastructure.Output;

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
