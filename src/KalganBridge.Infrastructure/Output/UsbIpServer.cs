using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using KalganBridge.Core.UsbIp;

namespace KalganBridge.Infrastructure.Output;

/// <summary>
/// Embedded USB/IP v1.1.1 TCP server exposing a <see cref="VirtualLogitechUsbDevice"/>
/// on 127.0.0.1:3240 so usbip-win2 mounts it as a genuine USB HID Logitech wheel in Windows.
/// </summary>
public sealed class UsbIpServer : IDisposable
{
    private readonly VirtualLogitechUsbDevice _device;
    private readonly int _port;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _clientsLock = new();
    private readonly List<TcpClient> _activeClients = new();
    private TcpListener? _listener;
    private Task? _acceptTask;
    private volatile bool _clientAttached;

    public UsbIpServer(VirtualLogitechUsbDevice device, int port = UsbIpProtocol.DefaultPort)
    {
        _device = device;
        _port = port;
    }

    public bool IsListening { get; private set; }
    public bool IsClientAttached => _clientAttached;
    public string? LastError { get; private set; }

    public void Start()
    {
        if (IsListening)
            return;

        _listener = new TcpListener(IPAddress.Loopback, _port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _listener.Start();
        IsListening = true;
        _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _listener is not null)
            {
                var client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                client.NoDelay = true;
                lock (_clientsLock)
                    _activeClients.Add(client);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            IsListening = false;
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        using var stream = client.GetStream();

        try
        {
            byte[] opHeader = new byte[8];
            if (!await ReadExactAsync(stream, opHeader, ct).ConfigureAwait(false))
                return;

            ushort version = BinaryPrimitives.ReadUInt16BigEndian(opHeader.AsSpan(0, 2));
            ushort code = BinaryPrimitives.ReadUInt16BigEndian(opHeader.AsSpan(2, 2));
            if (version != UsbIpProtocol.Version)
                return;

            if (code == UsbIpProtocol.OpReqDevList)
            {
                byte[] rep = UsbIpProtocol.BuildOpRepDevList(_device.Spec);
                await stream.WriteAsync(rep, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                return;
            }

            if (code == UsbIpProtocol.OpReqImport)
            {
                byte[] busidBuf = new byte[32];
                if (!await ReadExactAsync(stream, busidBuf, ct).ConfigureAwait(false))
                    return;

                string busId = Encoding.ASCII.GetString(busidBuf).TrimEnd('\0');
                if (!string.Equals(busId, UsbIpProtocol.DefaultBusId, StringComparison.Ordinal))
                {
                    byte[] err = UsbIpProtocol.BuildOpRepImportError();
                    await stream.WriteAsync(err, ct).ConfigureAwait(false);
                    return;
                }

                byte[] rep = UsbIpProtocol.BuildOpRepImportSuccess(_device.Spec);
                await stream.WriteAsync(rep, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);

                _clientAttached = true;
                try
                {
                    await RunUrbLoopAsync(stream, ct).ConfigureAwait(false);
                }
                finally
                {
                    _clientAttached = false;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            lock (_clientsLock)
                _activeClients.Remove(client);
        }
    }

    private async Task RunUrbLoopAsync(NetworkStream stream, CancellationToken ct)
    {
        using var writeLock = new SemaphoreSlim(1, 1);
        var pendingLock = new object();
        var pendingInUrbs = new List<UsbIpUrbHeader>();
        using var inputSignal = new SemaphoreSlim(0);

        void OnInputUpdated()
        {
            if (inputSignal.CurrentCount == 0)
                inputSignal.Release();
        }

        _device.InputUpdated += OnInputUpdated;

        // Background task flushes pending Interrupt IN URBs immediately on input change or 4ms heartbeat
        var pumpTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await inputSignal.WaitAsync(4, ct).ConfigureAwait(false);
                UsbIpUrbHeader[] ready;
                lock (pendingLock)
                {
                    if (pendingInUrbs.Count == 0)
                        continue;
                    ready = pendingInUrbs.ToArray();
                    pendingInUrbs.Clear();
                }

                byte[] report = _device.SnapshotInputReport();
                foreach (var urb in ready)
                {
                    int len = Math.Min(report.Length, Math.Max(0, urb.TransferBufferLength));
                    byte[] pkt = UsbIpProtocol.BuildRetSubmit(
                        urb.SeqNum, urb.DevId, UsbIpProtocol.DirIn, urb.Ep, 0, report.AsSpan(0, len));
                    await SendPacketAsync(stream, writeLock, pkt, ct).ConfigureAwait(false);
                }
            }
        }, ct);

        try
        {
            byte[] header48 = new byte[UsbIpProtocol.UrbHeaderSize];
            while (!ct.IsCancellationRequested)
            {
                if (!await ReadExactAsync(stream, header48, ct).ConfigureAwait(false))
                    break;

                var urb = UsbIpProtocol.ParseUrbHeader(header48);
                if (urb.Command == UsbIpProtocol.CmdUnlink)
                {
                    UsbIpUrbHeader? cancelled = null;
                    lock (pendingLock)
                    {
                        int idx = pendingInUrbs.FindIndex(u => u.SeqNum == urb.UnlinkSeqNum);
                        if (idx >= 0)
                        {
                            cancelled = pendingInUrbs[idx];
                            pendingInUrbs.RemoveAt(idx);
                        }
                    }
                    if (cancelled is UsbIpUrbHeader c)
                    {
                        byte[] cancelRet = UsbIpProtocol.BuildRetSubmit(
                            c.SeqNum, c.DevId, c.Direction, c.Ep, -104, ReadOnlySpan<byte>.Empty, 0);
                        await SendPacketAsync(stream, writeLock, cancelRet, ct).ConfigureAwait(false);
                    }
                    byte[] unlinkRet = UsbIpProtocol.BuildRetUnlink(urb.SeqNum, urb.DevId, urb.Direction, urb.Ep, 0);
                    await SendPacketAsync(stream, writeLock, unlinkRet, ct).ConfigureAwait(false);
                    continue;
                }

                if (urb.Command != UsbIpProtocol.CmdSubmit)
                    continue;

                byte[] outData = Array.Empty<byte>();
                if (urb.Direction == UsbIpProtocol.DirOut && urb.TransferBufferLength > 0)
                {
                    outData = new byte[urb.TransferBufferLength];
                    if (!await ReadExactAsync(stream, outData, ct).ConfigureAwait(false))
                        break;
                }

                if (urb.Ep == 0)
                {
                    var (status, data) = _device.HandleControlTransfer(urb.Setup, outData);
                    int actual = urb.Direction == UsbIpProtocol.DirOut ? outData.Length : data.Length;
                    byte[] ret = UsbIpProtocol.BuildRetSubmit(
                        urb.SeqNum, urb.DevId, urb.Direction, urb.Ep, status, data, actual);
                    await SendPacketAsync(stream, writeLock, ret, ct).ConfigureAwait(false);
                }
                else if (urb.Direction == UsbIpProtocol.DirOut)
                {
                    _device.HandleOutputReport(outData);
                    byte[] ret = UsbIpProtocol.BuildRetSubmit(
                        urb.SeqNum, urb.DevId, UsbIpProtocol.DirOut, urb.Ep, 0, ReadOnlySpan<byte>.Empty, outData.Length);
                    await SendPacketAsync(stream, writeLock, ret, ct).ConfigureAwait(false);
                }
                else // Interrupt IN (EP1 IN): queue until input changes or heartbeat
                {
                    lock (pendingLock)
                        pendingInUrbs.Add(urb);
                    if (inputSignal.CurrentCount == 0)
                        inputSignal.Release();
                }
            }
        }
        finally
        {
            _device.InputUpdated -= OnInputUpdated;
            try { await pumpTask.ConfigureAwait(false); } catch { }
        }
    }

    private static async Task SendPacketAsync(NetworkStream stream, SemaphoreSlim writeLock, byte[] pkt, CancellationToken ct)
    {
        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(pkt, ct).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n <= 0)
                return false;
            read += n;
        }
        return true;
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch { }
        TcpClient[] snapshot;
        lock (_clientsLock)
        {
            snapshot = _activeClients.ToArray();
            _activeClients.Clear();
        }
        foreach (var c in snapshot)
        {
            try { c.Close(); } catch { }
        }
        try { _acceptTask?.Wait(500); } catch { }
        _cts.Dispose();
    }
}
