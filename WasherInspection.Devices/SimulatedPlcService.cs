using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Devices;

public sealed class SimulatedPlcService : IPlcService, ISimulatedPlcControl, IPlcHandshake
{
    private readonly object _sync = new(); private bool _trigger; private ushort _productNumber;
    public DeviceStatus Status { get; private set; } = DeviceStatus.Disconnected;
    public bool LastResult { get; private set; }
    public short LastErrorCode { get; private set; }
    public bool IsBusy { get; private set; }
    public bool IsComplete { get; private set; }
    public event EventHandler<DeviceStatus>? StatusChanged;
    public Task ConnectAsync(PlcOptions options, CancellationToken cancellationToken = default) { SetStatus(DeviceStatus.Connecting); SetStatus(DeviceStatus.Connected); return Task.CompletedTask; }
    public Task DisconnectAsync(CancellationToken cancellationToken = default) { SetStatus(DeviceStatus.Disconnected); return Task.CompletedTask; }
    public Task<bool> ReadTriggerAsync(CancellationToken cancellationToken = default) { Ensure(); lock (_sync) return Task.FromResult(_trigger); }
    public Task<ushort> ReadProductNumberAsync(CancellationToken cancellationToken = default) { Ensure(); lock (_sync) return Task.FromResult(_productNumber); }
    public Task WriteResultAsync(bool isOk, CancellationToken cancellationToken = default) { Ensure(); LastResult = isOk; return Task.CompletedTask; }
    public Task WriteErrorCodeAsync(short errorCode, CancellationToken cancellationToken = default) { Ensure(); LastErrorCode = errorCode; return Task.CompletedTask; }
    public Task ResetTriggerAsync(CancellationToken cancellationToken = default) { Ensure(); lock (_sync) _trigger = false; return Task.CompletedTask; }
    public Task BeginCycleAsync(CancellationToken cancellationToken = default) { Ensure(); IsComplete = false; IsBusy = true; return Task.CompletedTask; }
    public Task CompleteCycleAsync(CancellationToken cancellationToken = default) { Ensure(); IsBusy = false; IsComplete = true; return Task.CompletedTask; }
    public Task<bool> TryReconnectAsync(CancellationToken cancellationToken = default) { SetStatus(DeviceStatus.Connected); return Task.FromResult(true); }
    public void Trigger(ushort productNumber) { Ensure(); lock (_sync) { _productNumber = productNumber; _trigger = true; } }
    private void Ensure() { if (Status != DeviceStatus.Connected) throw new InvalidOperationException("模拟 PLC 尚未连接。"); }
    private void SetStatus(DeviceStatus status) { Status = status; StatusChanged?.Invoke(this, status); }
    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
