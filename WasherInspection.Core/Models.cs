using System.Collections.ObjectModel;

namespace WasherInspectionCodex.Core;

public sealed record CameraDeviceInfo(string Id, string DisplayName, string TransportType, string? SerialNumber = null);

public sealed class ImageFrame
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Stride { get; init; }
    public required PixelFormatKind PixelFormat { get; init; }
    public required byte[] Data { get; init; }
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.Now;
    public long Sequence { get; init; }

    public ImageFrame Clone() => new()
    {
        Width = Width, Height = Height, Stride = Stride, PixelFormat = PixelFormat,
        Data = (byte[])Data.Clone(), CapturedAt = CapturedAt, Sequence = Sequence
    };
}

public sealed record InspectionItem(string Name, string Value, bool IsOk, string? Detail = null);
public abstract record VisionOverlay(string Color, double LineWidth = 2);
public sealed record CircleOverlay(double Row, double Column, double Radius, string Stroke = "#00FF66", double Width = 2)
    : VisionOverlay(Stroke, Width);
public sealed record CrossOverlay(double Row, double Column, double Size, string Stroke = "#FFD54F", double Width = 2)
    : VisionOverlay(Stroke, Width);
public sealed record RegionPointOverlay(double Row, double Column, string Stroke = "#FF3B30", double Width = 3)
    : VisionOverlay(Stroke, Width);
public sealed record RectangleOverlay(double Row1, double Column1, double Row2, double Column2, string Stroke = "#FFD54F", double Width = 2)
    : VisionOverlay(Stroke, Width);
public sealed record TextOverlay(double Row, double Column, string Text, string Stroke = "#FFFFFF", double Width = 1)
    : VisionOverlay(Stroke, Width);

public sealed record VisionRoi(double Row1, double Column1, double Row2, double Column2)
{
    public void Validate(int width, int height)
    {
        if (Row1 < 0 || Column1 < 0 || Row2 <= Row1 || Column2 <= Column1 || Row2 >= height || Column2 >= width)
            throw new ArgumentOutOfRangeException(nameof(VisionRoi), "ROI 必须位于图像范围内，并且右下角必须大于左上角。");
    }
}

public sealed record WasherMeasurement(int Index, double CenterRow, double CenterColumn, double OuterDiameterPixels, double InnerDiameterPixels, bool IsWithinTolerance);
public sealed record NutMeasurement(
    int Index,
    double CenterRow,
    double CenterColumn,
    double MatchScore,
    double InnerRadiusPixels,
    double InnerCircumferencePixels,
    int ScratchCount,
    bool IsInnerCircumferenceOk,
    double? InnerCircumferenceMillimeters = null);

public sealed class InspectionResult
{
    public InspectionVerdict Verdict { get; init; }
    public required IReadOnlyList<InspectionItem> Items { get; init; }
    public IReadOnlyList<VisionOverlay> Overlays { get; init; } = Array.Empty<VisionOverlay>();
    public double ElapsedMilliseconds { get; init; }
    public double? OuterDiameterPixels { get; init; }
    public double? InnerDiameterPixels { get; init; }
    public int ScratchCount { get; init; }
    public int NutCount { get; init; }
    public double? InnerCircumferencePixels { get; init; }
    public double? InnerCircumferenceMillimeters { get; init; }
    public IReadOnlyList<NutMeasurement> NutMeasurements { get; init; } = Array.Empty<NutMeasurement>();
    public string Message { get; init; } = string.Empty;
    public long SourceFrameSequence { get; init; }
    public DateTimeOffset SourceCapturedAt { get; init; }
    public IReadOnlyList<WasherMeasurement> Measurements { get; init; } = Array.Empty<WasherMeasurement>();
    public bool IsOk => Verdict == InspectionVerdict.Ok;
    public string? FirstNgItem => Items.FirstOrDefault(x => !x.IsOk)?.Name;
}

public sealed class InspectionRecord
{
    public long Id { get; set; }
    public DateTimeOffset InspectionTime { get; set; }
    public int ProductNumber { get; set; }
    public InspectionVerdict Verdict { get; set; }
    public int ErrorCode { get; set; }
    public double ElapsedMilliseconds { get; set; }
    public double? OuterDiameterPixels { get; set; }
    public double? InnerDiameterPixels { get; set; }
    public int ScratchCount { get; set; }
    public int NutCount { get; set; }
    public double? InnerCircumferencePixels { get; set; }
    public double? InnerCircumferenceMillimeters { get; set; }
    public string Detail { get; set; } = string.Empty;
    public string ImagePath { get; set; } = string.Empty;
}

public sealed record InspectionQuery(
    int? ProductNumber = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    InspectionVerdict? Verdict = null,
    int Limit = 500);

public sealed record InspectionStatistics(long Total, long Ok, long Ng, long Error)
{
    public double YieldRate => Total == 0 ? 0 : Ok * 100d / Total;
}

public sealed record LogEntry(DateTimeOffset Timestamp, LogLevel Level, string Message, string? Exception = null)
{
    public override string ToString() => $"[{Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{Level}] {Message}{(Exception is null ? string.Empty : " | " + Exception)}";
}

public sealed record DetectionCompletedEvent(InspectionRecord Record, InspectionResult Result, ImageFrame Frame);
