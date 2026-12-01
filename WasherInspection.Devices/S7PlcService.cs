using S7.Net;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Devices;

public sealed class S7PlcService : IPlcService, IPlcHandshake
{
    private readonly SemaphoreSlim _gate = new(1, 1); private Plc? _plc; private PlcOptions? _options; private bool _manualDisconnect;
    public DeviceStatus Status { get; private set; } = DeviceStatus.Disconnected;
    public event EventHandler<DeviceStatus>? StatusChanged;

    public async Task ConnectAsync(PlcOptions options, CancellationToken cancellationToken = default)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options)); _manualDisconnect = false; SetStatus(DeviceStatus.Connecting);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _plc?.Close(); _plc = new Plc(CpuType.S71500, options.IpAddress, options.Rack, options.Slot);
            await _plc.OpenAsync(cancellationToken).WaitAsync(TimeSpan.FromMilliseconds(options.CommunicationTimeoutMilliseconds), cancellationToken);
            if (!_plc.IsConnected) throw new IOException("S7.NetPlus 未能建立 ISO-on-TCP 连接。");
            SetStatus(DeviceStatus.Connected);
        }
        catch { SetStatus(DeviceStatus.Faulted); throw; }
        finally { _gate.Release(); }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        _manualDisconnect = true; await _gate.WaitAsync(cancellationToken);
        try { _plc?.Close(); _plc = null; } finally { _gate.Release(); SetStatus(DeviceStatus.Disconnected); }
    }

    public async Task<bool> ReadTriggerAsync(CancellationToken cancellationToken = default) => Convert.ToBoolean(await ReadAsync(Required.TriggerAddress, cancellationToken));
    public async Task<ushort> ReadProductNumberAsync(CancellationToken cancellationToken = default) => Convert.ToUInt16(await ReadAsync(Required.ProductNumberAddress, cancellationToken));
    public Task WriteResultAsync(bool isOk, CancellationToken cancellationToken = default) => WriteAsync(Required.ResultAddress, isOk, cancellationToken);
    public Task WriteErrorCodeAsync(short errorCode, CancellationToken cancellationToken = default) => WriteAsync(Required.ErrorCodeAddress, unchecked((ushort)errorCode), cancellationToken);
    public Task ResetTriggerAsync(CancellationToken cancellationToken = default) => WriteAsync(Required.TriggerAddress, false, cancellationToken);
    public async Task BeginCycleAsync(CancellationToken cancellationToken = default)
    {
        if (!Required.EnableHandshake) return;
        await WriteAsync(Required.CompleteAddress, false, cancellationToken);
        await WriteAsync(Required.BusyAddress, true, cancellationToken);
    }
    public async Task CompleteCycleAsync(CancellationToken cancellationToken = default)
    {
        if (!Required.EnableHandshake) return;
        await WriteAsync(Required.BusyAddress, false, cancellationToken);
        await WriteAsync(Required.CompleteAddress, true, cancellationToken);
    }

    public async Task<bool> TryReconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_manualDisconnect || _options is null) return false; SetStatus(DeviceStatus.Reconnecting);
        while (!cancellationToken.IsCancellationRequested && !_manualDisconnect)
        {
            try { await Task.Delay(_options.ReconnectIntervalMilliseconds, cancellationToken); await ConnectAsync(_options, cancellationToken); return true; }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return false; }
            catch { SetStatus(DeviceStatus.Reconnecting); }
        }
        return false;
    }

    private PlcOptions Required => _options ?? throw new InvalidOperationException("PLC 参数尚未设置。");
    private async Task<object> ReadAsync(string address, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken); try { Ensure(); return await _plc!.ReadAsync(address, cancellationToken).WaitAsync(TimeSpan.FromMilliseconds(Required.CommunicationTimeoutMilliseconds), cancellationToken) ?? throw new IOException($"PLC 地址 {address} 返回空值。"); }
        catch { SetStatus(DeviceStatus.Faulted); throw; } finally { _gate.Release(); }
    }
    private async Task WriteAsync(string address, object value, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken); try { Ensure(); await _plc!.WriteAsync(address, value, cancellationToken).WaitAsync(TimeSpan.FromMilliseconds(Required.CommunicationTimeoutMilliseconds), cancellationToken); }
        catch { SetStatus(DeviceStatus.Faulted); throw; } finally { _gate.Release(); }
    }
    private void Ensure() { if (_plc?.IsConnected != true) throw new IOException("PLC 未连接或连接已断开。"); }
    private void SetStatus(DeviceStatus status) { if (Status == status) return; Status = status; StatusChanged?.Invoke(this, status); }
    public async ValueTask DisposeAsync() { await DisconnectAsync(); _gate.Dispose(); }
}
