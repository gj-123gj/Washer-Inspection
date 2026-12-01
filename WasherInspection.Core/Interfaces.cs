namespace WasherInspectionCodex.Core;

public interface ICameraService : IAsyncDisposable
{
    DeviceStatus Status { get; }
    bool IsAcquiring { get; }
    event EventHandler<DeviceStatus>? StatusChanged;
    event EventHandler<ImageFrame>? FrameArrived;
    Task<IReadOnlyList<CameraDeviceInfo>> EnumerateAsync(CancellationToken cancellationToken = default);
    Task ConnectAsync(string? deviceId = null, CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
    Task StartAcquisitionAsync(CancellationToken cancellationToken = default);
    Task StopAcquisitionAsync(CancellationToken cancellationToken = default);
    Task SetExposureAsync(double microseconds, CancellationToken cancellationToken = default);
    Task SetGainAsync(double gain, CancellationToken cancellationToken = default);
    Task<ImageFrame> GetLatestFrameAsync(TimeSpan maximumAge, CancellationToken cancellationToken = default);
}

public interface IPlcService : IAsyncDisposable
{
    DeviceStatus Status { get; }
    event EventHandler<DeviceStatus>? StatusChanged;
    Task ConnectAsync(PlcOptions options, CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
    Task<bool> ReadTriggerAsync(CancellationToken cancellationToken = default);
    Task<ushort> ReadProductNumberAsync(CancellationToken cancellationToken = default);
    Task WriteResultAsync(bool isOk, CancellationToken cancellationToken = default);
    Task WriteErrorCodeAsync(short errorCode, CancellationToken cancellationToken = default);
    Task ResetTriggerAsync(CancellationToken cancellationToken = default);
    Task<bool> TryReconnectAsync(CancellationToken cancellationToken = default);
}

public interface ISimulatedPlcControl
{
    void Trigger(ushort productNumber);
    bool LastResult { get; }
    short LastErrorCode { get; }
}

public interface IPlcHandshake
{
    Task BeginCycleAsync(CancellationToken cancellationToken = default);
    Task CompleteCycleAsync(CancellationToken cancellationToken = default);
}

public interface IVisionInspectionService : IDisposable
{
    bool IsTemplateLoaded { get; }
    string? TemplatePath { get; }
    VisionParameters Parameters { get; }
    Task CreateTemplateAsync(ImageFrame frame, VisionRoi? roi, string path, CancellationToken cancellationToken = default);
    Task LoadTemplateAsync(string path, CancellationToken cancellationToken = default);
    Task<ImageFrame> LoadImageAsync(string path, CancellationToken cancellationToken = default);
    Task<InspectionResult> InspectAsync(ImageFrame frame, CancellationToken cancellationToken = default);
}

public interface IImageArchive
{
    Task<string> SaveAsync(ImageFrame frame, int productNumber, InspectionVerdict verdict, CancellationToken cancellationToken = default);
}

public interface IInspectionRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<long> InsertAsync(InspectionRecord record, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InspectionRecord>> QueryAsync(InspectionQuery query, CancellationToken cancellationToken = default);
    Task<InspectionStatistics> GetStatisticsAsync(InspectionQuery query, CancellationToken cancellationToken = default);
}

public interface ILogService
{
    event EventHandler<LogEntry>? EntryWritten;
    void Write(LogLevel level, string message, Exception? exception = null);
    void Info(string message) => Write(LogLevel.Information, message);
    void Warn(string message) => Write(LogLevel.Warning, message);
    void Error(string message, Exception? exception = null) => Write(LogLevel.Error, message, exception);
}
