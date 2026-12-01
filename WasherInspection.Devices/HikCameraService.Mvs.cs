#if HIK_MVS
using MvCameraControl;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Devices;

/// <summary>海康 MVS SDK 4.8.x 的 x64 相机适配器，支持 USB3/GigE 枚举、连续采集和 Mono8 输出。</summary>
public sealed class HikCameraService : ICameraService
{
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly object _frameGate = new();
    private IDevice? _device;
    private CancellationTokenSource? _grabCts;
    private Task? _grabTask;
    private ImageFrame? _latest;
    private long _sequence;
    private bool _ownsSdk;
    private bool _disposed;

    public DeviceStatus Status { get; private set; } = DeviceStatus.Disconnected;
    public bool IsAcquiring => _grabTask is { IsCompleted: false };
    public event EventHandler<DeviceStatus>? StatusChanged;
    public event EventHandler<ImageFrame>? FrameArrived;

    public Task<IReadOnlyList<CameraDeviceInfo>> EnumerateAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        EnsureNotDisposed();
        EnsureSdk();
        var devices = EnumerateDevices();
        return (IReadOnlyList<CameraDeviceInfo>)devices.Select((device, index) =>
        {
            var id = string.IsNullOrWhiteSpace(device.SerialNumber) ? $"INDEX:{index}" : device.SerialNumber;
            var name = string.IsNullOrWhiteSpace(device.UserDefinedName)
                ? $"{device.ModelName} ({device.SerialNumber})"
                : $"{device.UserDefinedName} / {device.ModelName} ({device.SerialNumber})";
            var transport = device.TLayerType == DeviceTLayerType.MvUsbDevice ? "USB3" : device.TLayerType.ToString();
            return new CameraDeviceInfo(id, name, transport, device.SerialNumber);
        }).ToArray();
    }, cancellationToken);

    public async Task ConnectAsync(string? deviceId = null, CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            if (_device?.IsConnected == true) return;
            SetStatus(DeviceStatus.Connecting);
            EnsureSdk();
            var devices = EnumerateDevices();
            if (devices.Count == 0)
                throw new InvalidOperationException("未发现海康相机，请检查 MV-CH120-10UC 的 USB3.0 线缆、供电、驱动和 MVS 客户端占用状态。");

            var selected = SelectDevice(devices, deviceId);
            if (!DeviceEnumerator.IsDeviceAccessible(selected, DeviceAccessMode.AccessExclusive))
                throw new IOException($"相机 {selected.ModelName} ({selected.SerialNumber}) 当前不可独占访问，可能已被 MVS 客户端或其他程序打开。");

            _device = DeviceFactory.CreateDevice(selected);
            Check(_device.Open(DeviceAccessMode.AccessExclusive, 0), "打开相机");
            Check(_device.Parameters.SetEnumValueByString("AcquisitionMode", "Continuous"), "设置连续采集模式");
            Check(_device.Parameters.SetEnumValueByString("TriggerMode", "Off"), "关闭触发模式");
            ConfigurePixelFormat(_device);
            SetStatus(DeviceStatus.Connected);
        }
        catch
        {
            await CloseCoreAsync();
            SetStatus(DeviceStatus.Faulted);
            throw;
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return;
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await StopCoreAsync(cancellationToken);
            await CloseCoreAsync();
            SetStatus(DeviceStatus.Disconnected);
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task StartAcquisitionAsync(CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            EnsureDevice();
            if (IsAcquiring) return;
            cancellationToken.ThrowIfCancellationRequested();
            Check(_device!.StreamGrabber.SetImageNodeNum(3), "设置采集缓存数量");
            Check(_device.StreamGrabber.StartGrabbing(StreamGrabStrategy.LatestImageOnly), "启动连续采集");
            _grabCts = new CancellationTokenSource();
            _grabTask = Task.Run(() => GrabLoop(_grabCts.Token), CancellationToken.None);
            SetStatus(DeviceStatus.Acquiring);
        }
        catch
        {
            SetStatus(DeviceStatus.Faulted);
            throw;
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task StopAcquisitionAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return;
        await _lifecycleGate.WaitAsync(cancellationToken);
        try { await StopCoreAsync(cancellationToken); }
        finally { _lifecycleGate.Release(); }
    }

    public async Task SetExposureAsync(double microseconds, CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            EnsureDevice();
            TrySetEnum(_device!, "ExposureAuto", "Off");
            SetFloatInRange(_device!, "ExposureTime", microseconds, "曝光时间");
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task SetGainAsync(double gain, CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            EnsureDevice();
            TrySetEnum(_device!, "GainAuto", "Off");
            SetFloatInRange(_device!, "Gain", gain, "增益");
        }
        finally { _lifecycleGate.Release(); }
    }

    public Task<ImageFrame> GetLatestFrameAsync(TimeSpan maximumAge, CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        lock (_frameGate)
        {
            if (_latest is null) throw new InvalidOperationException("尚未收到相机帧，请先启动连续采集。");
            if (DateTimeOffset.Now - _latest.CapturedAt > maximumAge) throw new TimeoutException("最新相机帧已过期。");
            return Task.FromResult(_latest.Clone());
        }
    }

    private void GrabLoop(CancellationToken cancellationToken)
    {
        var consecutiveErrors = 0;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var device = _device;
                if (device is null || !device.IsConnected) throw new IOException("采集期间相机连接已断开。");
                var result = device.StreamGrabber.GetImageBuffer(1000, out IFrameOut frame);
                if (result == MvError.MV_E_NODATA) continue;
                if (result != MvError.MV_OK)
                {
                    if (++consecutiveErrors < 5) continue;
                    throw new IOException($"连续获取图像失败，MVS 错误码 0x{result:X8}。");
                }

                consecutiveErrors = 0;
                try
                {
                    var width = checked((int)frame.Image.Width);
                    var height = checked((int)frame.Image.Height);
                    var mono = ConvertToMono8(device, frame.Image, width, height);
                    var image = new ImageFrame
                    {
                        Width = width,
                        Height = height,
                        Stride = width,
                        PixelFormat = PixelFormatKind.Mono8,
                        Data = mono,
                        CapturedAt = DateTimeOffset.Now,
                        Sequence = Interlocked.Increment(ref _sequence)
                    };
                    lock (_frameGate) _latest = image;
                    try { FrameArrived?.Invoke(this, image.Clone()); } catch { /* UI订阅异常不能终止采集线程 */ }
                }
                finally { device.StreamGrabber.FreeImageBuffer(frame); }
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested) { }
        catch { SetStatus(DeviceStatus.Faulted); }
    }

    private static byte[] ConvertToMono8(IDevice device, IImage source, int width, int height)
    {
        var expectedLength = checked(width * height);
        if (source.PixelType == MvGvspPixelType.PixelType_Gvsp_Mono8)
        {
            var pixels = source.PixelData;
            if (pixels.Length < expectedLength)
                throw new InvalidDataException($"Mono8 图像缓冲区长度不足：{pixels.Length} < {expectedLength}。");
            var mono = new byte[expectedLength];
            Buffer.BlockCopy(pixels, 0, mono, 0, expectedLength);
            return mono;
        }

        var bufferSize = device.PixelTypeConverter.GetBufferSizeForConvert(MvGvspPixelType.PixelType_Gvsp_Mono8, source.Width, source.Height);
        if (bufferSize > int.MaxValue) throw new InvalidDataException("像素转换缓冲区超过 .NET 数组上限。");
        var destination = new byte[checked((int)bufferSize)];
        Check(device.PixelTypeConverter.ConvertPixelType(source, destination, out var convertedLength, MvGvspPixelType.PixelType_Gvsp_Mono8),
            $"将 {source.PixelType} 转换为 Mono8");
        if (convertedLength < (ulong)expectedLength)
            throw new InvalidDataException($"Mono8 转换结果长度不足：{convertedLength} < {expectedLength}。");
        if (destination.Length == expectedLength) return destination;
        var result = new byte[expectedLength];
        Buffer.BlockCopy(destination, 0, result, 0, expectedLength);
        return result;
    }

    private static List<IDeviceInfo> EnumerateDevices()
    {
        Check(DeviceEnumerator.EnumDevices(DeviceTLayerType.MvGigEDevice | DeviceTLayerType.MvUsbDevice, out var devices), "枚举相机");
        return devices;
    }

    private static IDeviceInfo SelectDevice(IReadOnlyList<IDeviceInfo> devices, string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return devices[0];
        var bySerial = devices.FirstOrDefault(device => string.Equals(device.SerialNumber, deviceId, StringComparison.OrdinalIgnoreCase));
        if (bySerial is not null) return bySerial;
        if (deviceId.StartsWith("INDEX:", StringComparison.OrdinalIgnoreCase) && int.TryParse(deviceId[6..], out var explicitIndex) && explicitIndex >= 0 && explicitIndex < devices.Count)
            return devices[explicitIndex];
        if (int.TryParse(deviceId, out var legacyIndex) && legacyIndex >= 0 && legacyIndex < devices.Count)
            return devices[legacyIndex];
        throw new ArgumentException($"未找到设备标识 {deviceId}。", nameof(deviceId));
    }

    private static string ConfigurePixelFormat(IDevice device)
    {
        Check(device.Parameters.GetEnumValue("PixelFormat", out var pixelFormats), "读取相机像素格式");
        var preferred = new[] { "Mono8", "BayerRG8", "BayerGR8", "BayerGB8", "BayerBG8", "BGR8Packed", "RGB8Packed" };
        var supported = pixelFormats.SupportEnumEntries.Select(entry => entry.Symbolic).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selected = preferred.FirstOrDefault(supported.Contains) ?? pixelFormats.CurEnumEntry.Symbolic;
        Check(device.Parameters.SetEnumValueByString("PixelFormat", selected), $"设置像素格式 {selected}");
        return selected;
    }

    private static void SetFloatInRange(IDevice device, string key, double requested, string displayName)
    {
        Check(device.Parameters.GetFloatValue(key, out var range), $"读取{displayName}范围");
        if (requested < range.Min || requested > range.Max)
            throw new ArgumentOutOfRangeException(key, requested, $"{displayName}超出相机范围 [{range.Min}, {range.Max}]。");
        Check(device.Parameters.SetFloatValue(key, (float)requested), $"设置{displayName}");
    }

    private static void TrySetEnum(IDevice device, string key, string value)
    {
        var result = device.Parameters.SetEnumValueByString(key, value);
        if (result != MvError.MV_OK && result != MvError.MV_E_CALLORDER)
            Check(result, $"设置 {key}={value}");
    }

    private async Task StopCoreAsync(CancellationToken cancellationToken)
    {
        var cts = _grabCts;
        var task = _grabTask;
        if (cts is null)
        {
            if (_device?.IsConnected == true) SetStatus(DeviceStatus.Connected);
            return;
        }

        cts.Cancel();
        if (task is not null)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (TimeoutException) { }
        }
        var device = _device;
        if (device?.IsConnected == true)
        {
            var result = device.StreamGrabber.StopGrabbing();
            if (result != MvError.MV_OK && result != MvError.MV_E_CALLORDER) Check(result, "停止采集");
            device.StreamGrabber.ClearImageBuffer();
        }
        cts.Dispose();
        _grabCts = null;
        _grabTask = null;
        if (_device?.IsConnected == true) SetStatus(DeviceStatus.Connected);
    }

    private Task CloseCoreAsync()
    {
        try
        {
            if (_device is not null)
            {
                if (_device.IsConnected) _device.Close();
                _device.Dispose();
            }
        }
        finally
        {
            _device = null;
            lock (_frameGate) _latest = null;
        }
        return Task.CompletedTask;
    }

    private void EnsureSdk()
    {
        if (_ownsSdk) return;
        MvsRuntimeBootstrapper.Acquire();
        _ownsSdk = true;
    }
    private void EnsureDevice() { if (_device?.IsConnected != true) throw new InvalidOperationException("相机尚未连接。"); }
    private void EnsureNotDisposed() { ObjectDisposedException.ThrowIf(_disposed, this); }
    private static void Check(int code, string action) { if (code != MvError.MV_OK) throw new IOException($"{action}失败，MVS 错误码 0x{code:X8}。"); }
    private void SetStatus(DeviceStatus status) { if (Status == status) return; Status = status; StatusChanged?.Invoke(this, status); }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        try { await DisconnectAsync(); }
        finally
        {
            _disposed = true;
            if (_ownsSdk) { MvsRuntimeBootstrapper.Release(); _ownsSdk = false; }
            _lifecycleGate.Dispose();
        }
    }
}
#endif
