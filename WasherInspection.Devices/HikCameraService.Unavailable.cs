#if !HIK_MVS
using WasherInspectionCodex.Core;
namespace WasherInspectionCodex.Devices;
public sealed class HikCameraService : ICameraService
{
    private const string Message = "未找到海康 MVS .NET 开发组件 MvCameraControl.Net.dll。请安装 MVS Development 组件，或构建时设置 /p:MvsSdkPath=完整DLL路径。";
    public DeviceStatus Status => DeviceStatus.Disconnected; public bool IsAcquiring => false;
    public event EventHandler<DeviceStatus>? StatusChanged { add { } remove { } }
    public event EventHandler<ImageFrame>? FrameArrived { add { } remove { } }
    public Task<IReadOnlyList<CameraDeviceInfo>> EnumerateAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException(Message);
    public Task ConnectAsync(string? deviceId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException(Message);
    public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StartAcquisitionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException(Message);
    public Task StopAcquisitionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task SetExposureAsync(double microseconds, CancellationToken cancellationToken = default) => throw new NotSupportedException(Message);
    public Task SetGainAsync(double gain, CancellationToken cancellationToken = default) => throw new NotSupportedException(Message);
    public Task<ImageFrame> GetLatestFrameAsync(TimeSpan maximumAge, CancellationToken cancellationToken = default) => throw new NotSupportedException(Message);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
#endif
