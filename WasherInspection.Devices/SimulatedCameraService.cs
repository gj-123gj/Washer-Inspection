using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Devices;

public sealed class SimulatedCameraService : ICameraService
{
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Task? _task;
    private ImageFrame? _latest;
    private long _sequence;
    public DeviceStatus Status { get; private set; } = DeviceStatus.Disconnected;
    public bool IsAcquiring => _task is { IsCompleted: false };
    public event EventHandler<DeviceStatus>? StatusChanged;
    public event EventHandler<ImageFrame>? FrameArrived;

    public Task<IReadOnlyList<CameraDeviceInfo>> EnumerateAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<CameraDeviceInfo>>([new("SIM-CAMERA-01", "软件模拟螺母相机", "Simulation", "SIM001")]);

    public Task ConnectAsync(string? deviceId = null, CancellationToken cancellationToken = default)
    {
        SetStatus(DeviceStatus.Connecting); SetStatus(DeviceStatus.Connected); return Task.CompletedTask;
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await StopAcquisitionAsync(cancellationToken); lock (_sync) _latest = null; SetStatus(DeviceStatus.Disconnected);
    }

    public Task StartAcquisitionAsync(CancellationToken cancellationToken = default)
    {
        if (Status is not (DeviceStatus.Connected or DeviceStatus.Acquiring)) throw new InvalidOperationException("模拟相机尚未连接。");
        if (IsAcquiring) return Task.CompletedTask;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _task = Task.Run(() => LoopAsync(_cts.Token), CancellationToken.None);
        SetStatus(DeviceStatus.Acquiring);
        return Task.CompletedTask;
    }

    public async Task StopAcquisitionAsync(CancellationToken cancellationToken = default)
    {
        if (_cts is null) return;
        _cts.Cancel();
        if (_task is not null) try { await _task.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken); } catch (OperationCanceledException) { } catch (TimeoutException) { }
        _cts.Dispose(); _cts = null; _task = null;
        if (Status != DeviceStatus.Disconnected) SetStatus(DeviceStatus.Connected);
    }

    public Task SetExposureAsync(double microseconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task SetGainAsync(double gain, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<ImageFrame> GetLatestFrameAsync(TimeSpan maximumAge, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_latest is null) throw new InvalidOperationException("模拟相机尚未产生图像，请先启动采集。");
            if (DateTimeOffset.Now - _latest.CapturedAt > maximumAge) throw new TimeoutException("最新相机帧已过期。");
            return Task.FromResult(_latest.Clone());
        }
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var frame = CreateFrame(640, 480, Interlocked.Increment(ref _sequence));
                lock (_sync) _latest = frame;
                FrameArrived?.Invoke(this, frame.Clone());
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private static ImageFrame CreateFrame(int width, int height, long sequence)
    {
        var data = new byte[width * height];
        var random = new Random(unchecked((int)sequence));
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var texture = (x + y * 2) % 73 < 3 ? -18 : 0;
            data[y * width + x] = (byte)Math.Clamp(220 + texture + random.Next(-3, 4), 0, 255);
        }

        var offset = (int)(Math.Sin(sequence / 20d) * 2);
        var centers = new[] { (X: 205 + offset, Y: 285), (X: 320 + offset, Y: 170), (X: 435 + offset, Y: 285) };
        foreach (var center in centers)
            DrawNut(data, width, height, center.X, center.Y, 70, 30);

        if (sequence % 12 == 0)
            for (var x = centers[0].X - 55; x < centers[0].X + 45; x++)
            {
                var y = centers[0].Y - 30 + (x - centers[0].X) / 3;
                for (var d = -1; d <= 1; d++)
                    if (x >= 0 && x < width && y + d >= 0 && y + d < height)
                        data[(y + d) * width + x] = 250;
            }
        return new ImageFrame { Width = width, Height = height, Stride = width, PixelFormat = PixelFormatKind.Mono8, Data = data, Sequence = sequence };
    }

    private static void DrawNut(byte[] data, int width, int height, int centerX, int centerY, int outerRadius, int holeRadius)
    {
        var sqrt3 = Math.Sqrt(3);
        for (var y = Math.Max(0, centerY - outerRadius); y <= Math.Min(height - 1, centerY + outerRadius); y++)
        for (var x = Math.Max(0, centerX - outerRadius); x <= Math.Min(width - 1, centerX + outerRadius); x++)
        {
            var dx = Math.Abs(x - centerX);
            var dy = Math.Abs(y - centerY);
            var insideHex = dx <= outerRadius
                && dy <= sqrt3 * outerRadius / 2
                && sqrt3 * dx + dy <= sqrt3 * outerRadius;
            if (!insideHex) continue;
            var radius = Math.Sqrt(dx * dx + dy * dy);
            data[y * width + x] = radius <= holeRadius ? (byte)25
                : radius <= holeRadius + 8 ? (byte)175
                : (byte)105;
        }
    }

    private void SetStatus(DeviceStatus status) { if (Status == status) return; Status = status; StatusChanged?.Invoke(this, status); }
    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
