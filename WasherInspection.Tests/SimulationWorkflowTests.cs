using WasherInspectionCodex.Application;
using WasherInspectionCodex.Core;
using WasherInspectionCodex.Devices;
using WasherInspectionCodex.Persistence;
using WasherInspectionCodex.Vision;
using HalconDotNet;

namespace WasherInspectionCodex.Tests;

public sealed class SimulationWorkflowTests
{
    [Fact]
    public void HalconRuntime_CanCreateImageAndReadSize()
    {
        var frame = new ImageFrame { Width = 16, Height = 12, Stride = 16, PixelFormat = PixelFormatKind.Mono8, Data = new byte[16 * 12] };
        using var image = HalconImageConverter.ToHObject(frame);
        HOperatorSet.GetImageSize(image, out HTuple width, out HTuple height);
        Assert.Equal(16, width.I); Assert.Equal(12, height.I);
    }

    [Fact]
    public async Task HalconAlgorithm_CanCreateTemplateAndInspectThreeNuts()
    {
        await using var camera = new SimulatedCameraService();
        await camera.ConnectAsync(); await camera.StartAcquisitionAsync(); await Task.Delay(130);
        var frame = await camera.GetLatestFrameAsync(TimeSpan.FromSeconds(1));
        var parameters = CreateParameters();
        parameters.MinimumMatchScore = 0.1;
        parameters.ScratchMinimumArea = 500;
        var templatePath = Path.Combine(Path.GetTempPath(), $"nut-{Guid.NewGuid():N}.shm");
        try
        {
            using var vision = new HalconWasherInspectionService(parameters);
            var roi = new VisionRoi(95, 245, 245, 395);
            await vision.CreateTemplateAsync(frame, roi, templatePath);
            var result = await vision.InspectAsync(frame);
            Assert.True(vision.IsTemplateLoaded);
            Assert.Contains(result.Items, x => x.Name == "螺母计数" && x.IsOk);
            Assert.Equal(3, result.NutCount);
            Assert.Equal(3, result.NutMeasurements.Count);
            Assert.InRange(result.InnerCircumferencePixels!.Value, 185, 195);
        }
        finally
        {
            if (File.Exists(templatePath + ".meta.json")) File.Delete(templatePath + ".meta.json");
            if (File.Exists(templatePath)) File.Delete(templatePath);
        }
    }

    [Fact]
    public async Task HalconAlgorithm_UserSampleCountsThreeNutsAndMeasuresThreeInnerCircles()
    {
        var imagePath = Path.Combine(AppContext.BaseDirectory, "TestData", "nut_sample.png");
        var templatePath = Path.Combine(Path.GetTempPath(), $"nut-user-sample-{Guid.NewGuid():N}.shm");
        var parameters = CreateParameters();
        parameters.MinimumMatchScore = 0.5;
        parameters.InnerCircumferenceMinimum = 150;
        parameters.InnerCircumferenceMaximum = 300;
        parameters.InnerHoleAreaMinimum = 1200;
        parameters.InnerHoleAreaMaximum = 9000;
        parameters.InnerHoleCircularityMinimum = 0.55;
        parameters.InnerHoleSearchRadius = 65;
        parameters.InnerHoleCenterTolerance = 30;
        parameters.NutSurfaceRadius = 68;
        parameters.ScratchSensitivity = 10;
        parameters.ScratchMinimumArea = 10;
        parameters.ScratchMinimumAnisometry = 1.8;
        try
        {
            using var vision = new HalconWasherInspectionService(parameters);
            var frame = await vision.LoadImageAsync(imagePath);
            await vision.CreateTemplateAsync(frame, new VisionRoi(35, 228, 188, 376), templatePath);
            var result = await vision.InspectAsync(frame);
            Assert.Equal(3, result.NutCount);
            Assert.Equal(3, result.NutMeasurements.Count);
            Assert.All(result.NutMeasurements, x => Assert.InRange(x.InnerCircumferencePixels, 150, 300));
        }
        finally
        {
            if (File.Exists(templatePath + ".meta.json")) File.Delete(templatePath + ".meta.json");
            if (File.Exists(templatePath)) File.Delete(templatePath);
        }
    }

    [Fact]
    public async Task HalconAlgorithm_DetectsInjectedScratchOnSyntheticNut()
    {
        await using var camera = new SimulatedCameraService();
        await camera.ConnectAsync();
        await camera.StartAcquisitionAsync();
        await Task.Delay(130);
        var cleanFrame = await camera.GetLatestFrameAsync(TimeSpan.FromSeconds(1));
        var templatePath = Path.Combine(Path.GetTempPath(), $"nut-scratch-{Guid.NewGuid():N}.shm");
        try
        {
            using var vision = new HalconWasherInspectionService(CreateParameters());
            await vision.CreateTemplateAsync(cleanFrame, new VisionRoi(95, 245, 245, 395), templatePath);
            ImageFrame scratchedFrame;
            do
            {
                await Task.Delay(20);
                scratchedFrame = await camera.GetLatestFrameAsync(TimeSpan.FromSeconds(1));
            } while (scratchedFrame.Sequence < 12);

            Assert.Equal(12, scratchedFrame.Sequence);
            var result = await vision.InspectAsync(scratchedFrame);
            Assert.True(result.ScratchCount > 0, string.Join("; ", result.Items.Select(x => $"{x.Name}={x.Value}")));
            Assert.Contains(result.Items, x => x.Name == "划痕检测" && !x.IsOk);
        }
        finally
        {
            if (File.Exists(templatePath + ".meta.json")) File.Delete(templatePath + ".meta.json");
            if (File.Exists(templatePath)) File.Delete(templatePath);
        }
    }

    [Fact]
    public async Task SimulatedCamera_ProducesThreadSafeMono8Frame()
    {
        await using var camera = new SimulatedCameraService();
        var devices = await camera.EnumerateAsync();
        Assert.Single(devices);
        await camera.ConnectAsync(devices[0].Id);
        await camera.StartAcquisitionAsync();
        await Task.Delay(180);
        var frame = await camera.GetLatestFrameAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(PixelFormatKind.Mono8, frame.PixelFormat);
        Assert.Equal(frame.Width * frame.Height, frame.Data.Length);
        Assert.True(frame.Sequence > 0);
    }

    [Fact]
    public async Task SimulatedVision_CountsNutsAndMeasuresInnerCircumference()
    {
        await using var camera = new SimulatedCameraService();
        await camera.ConnectAsync(); await camera.StartAcquisitionAsync(); await Task.Delay(130);
        var frame = await camera.GetLatestFrameAsync(TimeSpan.FromSeconds(1));
        using var vision = new SimulatedVisionInspectionService(CreateParameters());
        var result = await vision.InspectAsync(frame);
        Assert.Equal(InspectionVerdict.Ok, result.Verdict);
        Assert.Equal(3, result.NutCount);
        Assert.Equal(3, result.NutMeasurements.Count);
        Assert.InRange(result.InnerCircumferencePixels!.Value, 185, 195);
    }

    [Fact]
    public async Task HalconMode_WithoutTemplateFailsExplicitlyAndNeverReturnsOk()
    {
        await using var camera = new SimulatedCameraService();
        await camera.ConnectAsync(); await camera.StartAcquisitionAsync(); await Task.Delay(130);
        var frame = await camera.GetLatestFrameAsync(TimeSpan.FromSeconds(1));
        using var vision = new HalconWasherInspectionService(CreateParameters());
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => vision.InspectAsync(frame));
        Assert.Contains("HALCON", exception.Message); Assert.Contains("模板", exception.Message);
    }

    [Fact]
    public async Task HalconOfflineImage_CanBeLoadedAndKeepsPixelDimensions()
    {
        await using var camera = new SimulatedCameraService();
        await camera.ConnectAsync(); await camera.StartAcquisitionAsync(); await Task.Delay(130);
        var frame = await camera.GetLatestFrameAsync(TimeSpan.FromSeconds(1));
        var path = Path.Combine(Path.GetTempPath(), $"nut-offline-{Guid.NewGuid():N}.png");
        try
        {
            using (var image = HalconImageConverter.ToHObject(frame)) HOperatorSet.WriteImage(image, "png", 0, path);
            using var vision = new HalconWasherInspectionService(CreateParameters());
            var loaded = await vision.LoadImageAsync(path);
            Assert.Equal(frame.Width, loaded.Width); Assert.Equal(frame.Height, loaded.Height);
            Assert.Equal(PixelFormatKind.Mono8, loaded.PixelFormat); Assert.Equal(frame.Width * frame.Height, loaded.Data.Length);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task Coordinator_CompletesFullSoftwarePlcCycle()
    {
        var camera = new SimulatedCameraService(); var plc = new SimulatedPlcService();
        var repository = new InMemoryInspectionRepository(); var log = new MemoryLog();
        await using var coordinator = new DetectionCoordinator(camera, plc, new AlwaysOkVision(CreateParameters()), repository, new MemoryArchive(), log, new PlcOptions { PollIntervalMilliseconds = 20 });
        await coordinator.InitializeAsync(); await camera.ConnectAsync(); await camera.StartAcquisitionAsync(); await plc.ConnectAsync(new PlcOptions()); await Task.Delay(130);
        var completion = new TaskCompletionSource<DetectionCompletedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.DetectionCompleted += (_, e) => completion.TrySetResult(e);
        await coordinator.StartAsync(); plc.Trigger(4321);
        var completed = await completion.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(4321, completed.Record.ProductNumber); Assert.Equal(InspectionVerdict.Ok, completed.Record.Verdict);
        Assert.True(plc.LastResult); Assert.Equal(0, plc.LastErrorCode);
        await WaitUntilAsync(() => plc.IsComplete && !plc.IsBusy, TimeSpan.FromSeconds(1));
        Assert.True(plc.IsComplete); Assert.False(plc.IsBusy);
        var rows = await repository.QueryAsync(new InspectionQuery(ProductNumber: 4321));
        Assert.Single(rows);
    }

    [Fact]
    public async Task Coordinator_DatabaseFailureDoesNotDeadlockOrChangeActualOkResult()
    {
        var camera = new SimulatedCameraService(); var plc = new SimulatedPlcService();
        await using var coordinator = new DetectionCoordinator(camera, plc, new AlwaysOkVision(CreateParameters()),
            new ThrowingRepository(), new MemoryArchive(), new MemoryLog(), new PlcOptions());
        await coordinator.InitializeAsync(); await camera.ConnectAsync(); await camera.StartAcquisitionAsync(); await plc.ConnectAsync(new PlcOptions()); await Task.Delay(130);
        var completed = await coordinator.RunManualAsync(777);
        Assert.Equal(InspectionVerdict.Ok, completed.Result.Verdict); Assert.True(plc.LastResult);
        Assert.True(plc.IsComplete); Assert.False(plc.IsBusy); Assert.Equal(0, completed.Record.Id);
    }

    [Fact]
    public async Task Coordinator_VisionExceptionWritesErrorNotOkAndCompletesHandshake()
    {
        var camera = new SimulatedCameraService(); var plc = new SimulatedPlcService(); var repository = new InMemoryInspectionRepository();
        await using var coordinator = new DetectionCoordinator(camera, plc, new ThrowingVision(CreateParameters()),
            repository, new MemoryArchive(), new MemoryLog(), new PlcOptions());
        await coordinator.InitializeAsync(); await camera.ConnectAsync(); await camera.StartAcquisitionAsync(); await plc.ConnectAsync(new PlcOptions()); await Task.Delay(130);
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.RunManualAsync(778));
        Assert.False(plc.LastResult); Assert.Equal(99, plc.LastErrorCode); Assert.True(plc.IsComplete); Assert.False(plc.IsBusy);
        var records = await repository.QueryAsync(new InspectionQuery(ProductNumber: 778));
        Assert.Single(records); Assert.Equal(InspectionVerdict.Error, records[0].Verdict);
    }

    [Fact]
    public void AppOptions_UsesIndependentDeviceModes()
    {
        var options = new AppOptions { RuntimeMode = RuntimeMode.Hardware, CameraMode = CameraMode.Hik, VisionMode = VisionMode.Halcon, PlcMode = PlcMode.Simulation };
        Assert.Equal(CameraMode.Hik, options.EffectiveCameraMode); Assert.Equal(VisionMode.Halcon, options.EffectiveVisionMode); Assert.Equal(PlcMode.Simulation, options.EffectivePlcMode);
    }

    [Fact]
    public async Task InMemoryRepository_FiltersAndCalculatesYield()
    {
        var repository = new InMemoryInspectionRepository(); await repository.InitializeAsync();
        await repository.InsertAsync(new InspectionRecord { ProductNumber = 1, InspectionTime = DateTimeOffset.Now, Verdict = InspectionVerdict.Ok });
        await repository.InsertAsync(new InspectionRecord { ProductNumber = 1, InspectionTime = DateTimeOffset.Now, Verdict = InspectionVerdict.Ng });
        await repository.InsertAsync(new InspectionRecord { ProductNumber = 2, InspectionTime = DateTimeOffset.Now, Verdict = InspectionVerdict.Ok });
        var stats = await repository.GetStatisticsAsync(new InspectionQuery(ProductNumber: 1));
        Assert.Equal(2, stats.Total); Assert.Equal(1, stats.Ok); Assert.Equal(1, stats.Ng); Assert.Equal(50, stats.YieldRate);
    }

    [Fact]
    public async Task SqliteRepository_InitializesPersistsFiltersAndCalculatesYield()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"nut-inspection-{Guid.NewGuid():N}.db");
        try
        {
            var repository = new SqliteInspectionRepository(databasePath);
            await repository.InitializeAsync();
            var now = DateTimeOffset.UtcNow;
            var okId = await repository.InsertAsync(new InspectionRecord
            {
                ProductNumber = 1001, InspectionTime = now.AddMinutes(-2), Verdict = InspectionVerdict.Ok,
                ElapsedMilliseconds = 12.5, NutCount = 3, InnerCircumferencePixels = 188.5,
                Detail = "OK", ImagePath = "images/ok.bmp"
            });
            await repository.InsertAsync(new InspectionRecord
            {
                ProductNumber = 1001, InspectionTime = now.AddMinutes(-1), Verdict = InspectionVerdict.Ng,
                ErrorCode = 2, ElapsedMilliseconds = 15, ScratchCount = 1,
                Detail = "划痕", ImagePath = "images/ng.bmp"
            });
            await repository.InsertAsync(new InspectionRecord
            {
                ProductNumber = 2002, InspectionTime = now, Verdict = InspectionVerdict.Ok,
                ElapsedMilliseconds = 11, Detail = "OK", ImagePath = "images/ok2.bmp"
            });

            Assert.True(okId > 0);
            Assert.True(File.Exists(databasePath));
            var rows = await repository.QueryAsync(new InspectionQuery(ProductNumber: 1001, From: now.AddMinutes(-3), To: now));
            Assert.Equal(2, rows.Count);
            Assert.Equal(InspectionVerdict.Ng, rows[0].Verdict);
            Assert.Equal("划痕", rows[0].Detail);
            Assert.Equal(3, rows[1].NutCount);
            Assert.Equal(188.5, rows[1].InnerCircumferencePixels);
            var stats = await repository.GetStatisticsAsync(new InspectionQuery(ProductNumber: 1001));
            Assert.Equal(2, stats.Total);
            Assert.Equal(1, stats.Ok);
            Assert.Equal(1, stats.Ng);
            Assert.Equal(50, stats.YieldRate);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(databasePath + "-wal")) File.Delete(databasePath + "-wal");
            if (File.Exists(databasePath + "-shm")) File.Delete(databasePath + "-shm");
            if (File.Exists(databasePath)) File.Delete(databasePath);
        }
    }

    private static VisionParameters CreateParameters() => new()
    {
        ExpectedNutCount = 3,
        MaximumMatches = 3,
        InnerCircumferenceMinimum = 180,
        InnerCircumferenceMaximum = 200,
        InnerHoleThresholdMinimum = 0,
        InnerHoleThresholdMaximum = 70,
        InnerHoleAreaMinimum = 2000,
        InnerHoleAreaMaximum = 4000,
        InnerHoleCircularityMinimum = 0.7,
        InnerHoleSearchRadius = 60,
        InnerHoleCenterTolerance = 20,
        NutSurfaceRadius = 65,
        ScratchInnerMargin = 8,
        ScratchOuterMargin = 4,
        ScratchSensitivity = 25,
        ScratchMinimumArea = 30,
        ScratchMinimumAnisometry = 2.5,
        EdgeErosionRadius = 1.5,
        MeanWindowSize = 31
    };

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
    }

    private sealed class AlwaysOkVision(VisionParameters parameters) : IVisionInspectionService
    {
        public bool IsTemplateLoaded => true; public string? TemplatePath => "test"; public VisionParameters Parameters { get; } = parameters;
        public Task CreateTemplateAsync(ImageFrame frame, VisionRoi? roi, string path, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LoadTemplateAsync(string path, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<ImageFrame> LoadImageAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionResult> InspectAsync(ImageFrame frame, CancellationToken cancellationToken = default) => Task.FromResult(new InspectionResult
        {
            Verdict = InspectionVerdict.Ok, Items = [new InspectionItem("螺母计数", "测试", true)], ElapsedMilliseconds = 1,
            SourceFrameSequence = frame.Sequence, SourceCapturedAt = frame.CapturedAt
        });
        public void Dispose() { }
    }
    private sealed class MemoryArchive : IImageArchive
    {
        public Task<string> SaveAsync(ImageFrame frame, int productNumber, InspectionVerdict verdict, CancellationToken cancellationToken = default) => Task.FromResult($"memory://{productNumber}/{verdict}");
    }
    private sealed class ThrowingVision(VisionParameters parameters) : IVisionInspectionService
    {
        public bool IsTemplateLoaded => true; public string? TemplatePath => "test"; public VisionParameters Parameters { get; } = parameters;
        public Task CreateTemplateAsync(ImageFrame frame, VisionRoi? roi, string path, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LoadTemplateAsync(string path, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<ImageFrame> LoadImageAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionResult> InspectAsync(ImageFrame frame, CancellationToken cancellationToken = default) => throw new InvalidOperationException("测试视觉故障");
        public void Dispose() { }
    }
    private sealed class ThrowingRepository : IInspectionRepository
    {
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<long> InsertAsync(InspectionRecord record, CancellationToken cancellationToken = default) => throw new IOException("测试数据库故障");
        public Task<IReadOnlyList<InspectionRecord>> QueryAsync(InspectionQuery query, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<InspectionRecord>>([]);
        public Task<InspectionStatistics> GetStatisticsAsync(InspectionQuery query, CancellationToken cancellationToken = default) => Task.FromResult(new InspectionStatistics(0, 0, 0, 0));
    }
    private sealed class MemoryLog : ILogService
    {
        public event EventHandler<LogEntry>? EntryWritten;
        public void Write(LogLevel level, string message, Exception? exception = null) => EntryWritten?.Invoke(this, new LogEntry(DateTimeOffset.Now, level, message, exception?.Message));
    }
}
