using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Application;

public sealed class DetectionCoordinator : IAsyncDisposable
{
    private readonly ICameraService _camera;
    private readonly IPlcService _plc;
    private readonly IVisionInspectionService _vision;
    private readonly IInspectionRepository _repository;
    private readonly IImageArchive _archive;
    private readonly ILogService _log;
    private readonly PlcOptions _plcOptions;
    private readonly SemaphoreSlim _cycleGate = new(1, 1);
    private CancellationTokenSource? _runCts;
    private Task? _pollTask;

    public DetectionCoordinator(ICameraService camera, IPlcService plc, IVisionInspectionService vision,
        IInspectionRepository repository, IImageArchive archive, ILogService log, PlcOptions plcOptions)
    {
        _camera = camera; _plc = plc; _vision = vision; _repository = repository; _archive = archive; _log = log; _plcOptions = plcOptions;
    }

    public bool IsRunning => _pollTask is { IsCompleted: false };
    public ICameraService Camera => _camera;
    public IPlcService Plc => _plc;
    public IVisionInspectionService Vision => _vision;
    public PlcOptions PlcOptions => _plcOptions;
    public event EventHandler<DetectionCompletedEvent>? DetectionCompleted;
    public event EventHandler<bool>? RunningChanged;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _repository.InitializeAsync(cancellationToken); _log.Info("数据存储初始化完成。");
    }

    public Task ConnectPlcAsync(CancellationToken cancellationToken = default) => _plc.ConnectAsync(_plcOptions, cancellationToken);

    public async Task<ImageFrame> GetLatestFrameAsync(CancellationToken cancellationToken = default) =>
        await _camera.GetLatestFrameAsync(TimeSpan.FromSeconds(2), cancellationToken);

    public async Task CreateTemplateFromLatestAsync(string path, VisionRoi? roi = null, CancellationToken cancellationToken = default)
    {
        var frame = await _camera.GetLatestFrameAsync(TimeSpan.FromSeconds(2), cancellationToken);
        await _vision.CreateTemplateAsync(frame, roi, path, cancellationToken);
        _log.Info($"视觉模板已创建：{path}");
    }

    public async Task CreateTemplateAsync(ImageFrame frame, VisionRoi? roi, string path, CancellationToken cancellationToken = default)
    {
        await _vision.CreateTemplateAsync(frame, roi, path, cancellationToken);
        _log.Info($"视觉模板已创建：{path}");
    }

    public async Task LoadTemplateAsync(string path, CancellationToken cancellationToken = default)
    {
        await _vision.LoadTemplateAsync(path, cancellationToken);
        _log.Info($"视觉模板已加载：{path}");
    }

    public async Task<string> SaveCurrentFrameAsync(int productNumber = 0, CancellationToken cancellationToken = default)
    {
        var frame = await _camera.GetLatestFrameAsync(TimeSpan.FromSeconds(2), cancellationToken);
        var path = await _archive.SaveAsync(frame, productNumber, InspectionVerdict.Ok, cancellationToken);
        _log.Info($"当前图像已保存：{path}");
        return path;
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (IsRunning) return;
        if (_camera.Status is not (DeviceStatus.Connected or DeviceStatus.Acquiring)) throw new InvalidOperationException("相机未连接。");
        if (_plc.Status != DeviceStatus.Connected) throw new InvalidOperationException("PLC 未连接。");
        if (!_camera.IsAcquiring) await _camera.StartAcquisitionAsync(cancellationToken);
        _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _pollTask = Task.Run(() => PollLoopAsync(_runCts.Token), CancellationToken.None);
        _log.Info("自动检测已启动，等待 PLC 触发上升沿。"); RunningChanged?.Invoke(this, true);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_runCts is null) return;
        _runCts.Cancel();
        if (_pollTask is not null)
        {
            try { await _pollTask.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
            catch (TimeoutException)
            {
                _log.Error("检测循环在 10 秒内未停止。为避免隐藏残留任务，保持运行状态并报告错误。");
                throw new TimeoutException("自动检测后台任务停止超时，请等待当前设备调用返回后重试停止。程序不会把残留任务标记为已停止。");
            }
        }
        _runCts.Dispose(); _runCts = null; _pollTask = null;
        RunningChanged?.Invoke(this, false); _log.Info("自动检测已停止，后台轮询任务已退出。");
    }

    public Task<DetectionCompletedEvent> RunManualAsync(int productNumber, CancellationToken cancellationToken = default) =>
        ExecuteCycleAsync(productNumber, cancellationToken);

    public Task<DetectionCompletedEvent> RunFrameAsync(ImageFrame frame, int productNumber, CancellationToken cancellationToken = default) =>
        ExecuteCycleAsync(productNumber, cancellationToken, frame);

    public Task<ImageFrame> LoadOfflineImageAsync(string path, CancellationToken cancellationToken = default) =>
        _vision.LoadImageAsync(path, cancellationToken);

    public Task<IReadOnlyList<InspectionRecord>> QueryAsync(InspectionQuery query, CancellationToken cancellationToken = default) => _repository.QueryAsync(query, cancellationToken);
    public Task<InspectionStatistics> GetStatisticsAsync(InspectionQuery query, CancellationToken cancellationToken = default) => _repository.GetStatisticsAsync(query, cancellationToken);

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        var previous = false;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Math.Max(20, _plcOptions.PollIntervalMilliseconds)));
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(cancellationToken)) break;
                var trigger = await _plc.ReadTriggerAsync(cancellationToken);
                if (trigger && !previous)
                {
                    var product = await _plc.ReadProductNumberAsync(cancellationToken); _log.Info($"收到 PLC 触发，产品编号 {product}。");
                    try { await ExecuteCycleAsync(product, cancellationToken); }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                    catch (Exception ex) { _log.Error($"产品 {product} 的检测周期已按错误码 99 结束，PLC 连接保持。", ex); }
                    finally { await _plc.ResetTriggerAsync(CancellationToken.None); _log.Info("PLC 触发位已复位。"); }
                }
                previous = trigger;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _log.Error("PLC 轮询异常，准备自动重连。", ex); previous = false;
                if (!await _plc.TryReconnectAsync(cancellationToken)) break;
                _log.Info("PLC 自动重连成功。");
            }
        }
    }

    private async Task<DetectionCompletedEvent> ExecuteCycleAsync(int productNumber, CancellationToken cancellationToken, ImageFrame? suppliedFrame = null)
    {
        if (!await _cycleGate.WaitAsync(0, cancellationToken)) throw new InvalidOperationException("上一检测周期尚未结束，已拒绝重复触发。");
        ImageFrame? frame = null;
        var handshake = _plc.Status == DeviceStatus.Connected ? _plc as IPlcHandshake : null;
        try
        {
            if (handshake is not null) await handshake.BeginCycleAsync(cancellationToken);
            frame = suppliedFrame?.Clone() ?? await _camera.GetLatestFrameAsync(TimeSpan.FromSeconds(2), cancellationToken);
            var result = await _vision.InspectAsync(frame, cancellationToken);
            if (result.SourceCapturedAt != default && (result.SourceFrameSequence != frame.Sequence || result.SourceCapturedAt != frame.CapturedAt))
                throw new InvalidDataException("视觉结果与本检测周期的图像帧不一致，已拒绝回写 OK。");
            var errorCode = MapErrorCode(result);
            var imagePath = await _archive.SaveAsync(frame, productNumber, result.Verdict, cancellationToken);
            await SafeWritePlcAsync(result.IsOk, errorCode, cancellationToken);
            var record = BuildRecord(productNumber, result, errorCode, imagePath);
            try { record.Id = await _repository.InsertAsync(record, cancellationToken); }
            catch (Exception dbEx) { _log.Error("检测已完成并已回写 PLC，但检测记录写入数据库失败。采集与轮询线程继续运行。", dbEx); }
            var completed = new DetectionCompletedEvent(record, result, frame);
            DetectionCompleted?.Invoke(this, completed);
            _log.Info($"产品 {productNumber} 检测完成：{result.Verdict}，耗时 {result.ElapsedMilliseconds:F1} ms。");
            return completed;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _log.Error($"产品 {productNumber} 检测周期失败。", ex);
            await SafeWritePlcAsync(false, 99, CancellationToken.None);
            var result = new InspectionResult { Verdict = InspectionVerdict.Error, Items = [new InspectionItem("系统异常", ex.Message, false)], Message = ex.Message };
            var record = BuildRecord(productNumber, result, 99, string.Empty);
            try { record.Id = await _repository.InsertAsync(record, CancellationToken.None); } catch (Exception dbEx) { _log.Error("异常记录写入数据库失败。", dbEx); }
            if (frame is not null) DetectionCompleted?.Invoke(this, new DetectionCompletedEvent(record, result, frame));
            throw;
        }
        finally
        {
            if (handshake is not null)
            {
                try { await handshake.CompleteCycleAsync(CancellationToken.None); }
                catch (Exception ex) { _log.Error("PLC 完成握手写入失败。", ex); }
            }
            _cycleGate.Release();
        }
    }

    private async Task SafeWritePlcAsync(bool ok, short errorCode, CancellationToken cancellationToken)
    {
        try { await _plc.WriteResultAsync(ok, cancellationToken); await _plc.WriteErrorCodeAsync(errorCode, cancellationToken); }
        catch (Exception ex) { _log.Error("检测结果回写 PLC 失败。", ex); }
    }
    private static short MapErrorCode(InspectionResult result) => result.Verdict == InspectionVerdict.Error
        ? (short)99
        : (short)(result.FirstNgItem switch
        {
            null => 0,
            "螺母计数" => 1,
            "内圆周长" => 2,
            "划痕检测" => 3,
            _ => 9
        });
    private static InspectionRecord BuildRecord(int product, InspectionResult result, short errorCode, string path) => new()
    {
        InspectionTime = DateTimeOffset.Now, ProductNumber = product, Verdict = result.Verdict, ErrorCode = errorCode,
        ElapsedMilliseconds = result.ElapsedMilliseconds, OuterDiameterPixels = result.OuterDiameterPixels, InnerDiameterPixels = result.InnerDiameterPixels,
        NutCount = result.NutCount, InnerCircumferencePixels = result.InnerCircumferencePixels,
        InnerCircumferenceMillimeters = result.InnerCircumferenceMillimeters,
        ScratchCount = result.ScratchCount, Detail = string.Join("; ", result.Items.Select(x => $"{x.Name}={x.Value}")), ImagePath = path
    };

    public async ValueTask DisposeAsync()
    {
        await StopAsync(); await _camera.DisposeAsync(); await _plc.DisposeAsync(); _vision.Dispose(); _cycleGate.Dispose();
    }
}
