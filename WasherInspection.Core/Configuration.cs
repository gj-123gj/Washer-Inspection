namespace WasherInspectionCodex.Core;

public sealed class CameraOptions
{
    public string PreferredDeviceId { get; set; } = string.Empty;
    public double ExposureMicroseconds { get; set; } = 12000;
    public double Gain { get; set; }
    public int FrameTimeoutMilliseconds { get; set; } = 1000;
}

public sealed class PlcOptions
{
    public string IpAddress { get; set; } = "192.168.0.1";
    public short Rack { get; set; }
    public short Slot { get; set; } = 1;
    public int PollIntervalMilliseconds { get; set; } = 50;
    public int ReconnectIntervalMilliseconds { get; set; } = 2000;
    public int CommunicationTimeoutMilliseconds { get; set; } = 3000;
    public string TriggerAddress { get; set; } = "DB2.DBX0.0";
    public string ProductNumberAddress { get; set; } = "DB2.DBW2";
    public string ResultAddress { get; set; } = "DB2.DBX4.0";
    public string ErrorCodeAddress { get; set; } = "DB2.DBW6";
    public string BusyAddress { get; set; } = "DB2.DBX4.1";
    public string CompleteAddress { get; set; } = "DB2.DBX4.2";
    public bool EnableHandshake { get; set; } = true;
}

public sealed class VisionParameters
{
    public double MinimumMatchScore { get; set; } = 0.5;
    public double MatchAngleStartDegrees { get; set; } = -180;
    public double MatchAngleExtentDegrees { get; set; } = 360;
    public int MaximumMatches { get; set; } = 1;
    public double MaximumOverlap { get; set; } = 0.5;
    public double MatchGreediness { get; set; } = 0.7;
    public double MatchScaleMinimum { get; set; } = 0.8;
    public double MatchScaleMaximum { get; set; } = 1.2;
    public int ExpectedNutCount { get; set; } = 1;
    // 兼容旧的本机配置键；新界面和算法统一使用 ExpectedNutCount。
    public int ExpectedWasherCount { get => ExpectedNutCount; set => ExpectedNutCount = value; }
    /// <summary>由已知长度标定得到的像素/毫米；0 表示尚未标定。</summary>
    public double PixelsPerMillimeter { get; set; }
    // 螺母内孔检测（单位均为像素，现场必须重新标定）
    public double InnerCircumferenceMinimum { get; set; } = 180;
    public double InnerCircumferenceMaximum { get; set; } = 320;
    public int InnerHoleThresholdMinimum { get; set; } = 0;
    public int InnerHoleThresholdMaximum { get; set; } = 90;
    public double InnerHoleAreaMinimum { get; set; } = 1200;
    public double InnerHoleAreaMaximum { get; set; } = 12000;
    public double InnerHoleCircularityMinimum { get; set; } = 0.6;
    public double InnerHoleSearchRadius { get; set; } = 70;
    public double InnerHoleCenterTolerance { get; set; } = 35;
    public double NutSurfaceRadius { get; set; } = 78;
    public double ScratchInnerMargin { get; set; } = 8;
    public double ScratchOuterMargin { get; set; } = 6;

    // 保留旧配置字段，旧 appsettings.local.json 仍可读取；新螺母算法不再使用。
    public double OuterDiameterMinimum { get; set; } = 500;
    public double OuterDiameterMaximum { get; set; } = 800;
    public double InnerDiameterMinimum { get; set; } = 250;
    public double InnerDiameterMaximum { get; set; } = 500;
    public int ThresholdMinimum { get; set; } = 30;
    public int ThresholdMaximum { get; set; } = 245;
    public double BlobAreaMinimum { get; set; } = 50000;
    public double BlobAreaMaximum { get; set; } = 900000;
    public double ScratchSensitivity { get; set; } = 18;
    public double ScratchMinimumArea { get; set; } = 20;
    public double ScratchMinimumAnisometry { get; set; } = 2.5;
    public double EdgeErosionRadius { get; set; } = 12;
    public int MeanWindowSize { get; set; } = 101;
}

public sealed class StorageOptions
{
    public string Provider { get; set; } = "SQLite";
    public string DatabasePath { get; set; } = "data\\WasherInspectionCodex.db";
    public string ConnectionString { get; set; } = "Server=(localdb)\\MSSQLLocalDB;Database=WasherInspectionCodex;Integrated Security=true;TrustServerCertificate=true";
    public string ImageDirectory { get; set; } = "images";
    public string LogDirectory { get; set; } = "logs";
    public bool InitializeDatabaseOnStartup { get; set; } = true;
}

public sealed class AppOptions
{
    public RuntimeMode RuntimeMode { get; set; } = RuntimeMode.Simulation;
    public bool UseHalconInSimulation { get; set; }
    public CameraMode? CameraMode { get; set; }
    public VisionMode? VisionMode { get; set; }
    public PlcMode? PlcMode { get; set; }
    public string TemplatePath { get; set; } = "models\\nut_model.shm";
    public CameraOptions Camera { get; set; } = new();
    public PlcOptions Plc { get; set; } = new();
    public VisionParameters Vision { get; set; } = new();
    public StorageOptions Storage { get; set; } = new();

    public CameraMode EffectiveCameraMode => CameraMode ?? (RuntimeMode == RuntimeMode.Hardware ? global::WasherInspectionCodex.Core.CameraMode.Hik : global::WasherInspectionCodex.Core.CameraMode.Simulation);
    public VisionMode EffectiveVisionMode => VisionMode ?? (RuntimeMode == RuntimeMode.Hardware || UseHalconInSimulation ? global::WasherInspectionCodex.Core.VisionMode.Halcon : global::WasherInspectionCodex.Core.VisionMode.Simulation);
    public PlcMode EffectivePlcMode => PlcMode ?? (RuntimeMode == RuntimeMode.Hardware ? global::WasherInspectionCodex.Core.PlcMode.S7 : global::WasherInspectionCodex.Core.PlcMode.Simulation);
}
