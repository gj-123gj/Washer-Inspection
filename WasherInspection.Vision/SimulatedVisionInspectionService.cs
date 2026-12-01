using System.Diagnostics;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Vision;

/// <summary>无 HALCON 许可证时的软件测试算法；结果来自像素连通域，不代表真实 HALCON 检测。</summary>
public sealed class SimulatedVisionInspectionService(VisionParameters parameters) : IVisionInspectionService
{
    public bool IsTemplateLoaded { get; private set; } = true;
    public string? TemplatePath { get; private set; } = "SIMULATED-NUT";
    public VisionParameters Parameters { get; } = parameters;

    public async Task CreateTemplateAsync(ImageFrame frame, VisionRoi? roi, string path, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, "Software simulation nut template marker", cancellationToken);
        TemplatePath = path;
        IsTemplateLoaded = true;
    }

    public Task LoadTemplateAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("找不到模拟模板文件。", path);
        TemplatePath = path;
        IsTemplateLoaded = true;
        return Task.CompletedTask;
    }

    public Task<ImageFrame> LoadImageAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() => HalconImageConverter.FromFile(path), cancellationToken);

    public Task<InspectionResult> InspectAsync(ImageFrame frame, CancellationToken cancellationToken = default)
    {
        if (frame.PixelFormat != PixelFormatKind.Mono8)
            throw new NotSupportedException("模拟算法仅接受 Mono8 图像。");
        var stopwatch = Stopwatch.StartNew();
        var holes = FindDarkCircularComponents(frame, cancellationToken);
        var overlays = new List<VisionOverlay>();
        var measurements = new List<NutMeasurement>();
        var totalScratches = 0;

        for (var i = 0; i < holes.Count; i++)
        {
            var hole = holes[i];
            var radius = Math.Sqrt(hole.Area / Math.PI);
            var circumference = 2 * Math.PI * radius;
            var circumferenceOk = circumference >= Parameters.InnerCircumferenceMinimum
                && circumference <= Parameters.InnerCircumferenceMaximum;
            var scratches = CountInjectedScratch(frame, hole.Row, hole.Column, radius);
            totalScratches += scratches;
            measurements.Add(new NutMeasurement(i + 1, hole.Row, hole.Column, 1, radius, circumference, scratches, circumferenceOk,
                Parameters.PixelsPerMillimeter > 0 ? circumference / Parameters.PixelsPerMillimeter : null));
            overlays.Add(new CrossOverlay(hole.Row, hole.Column, 24));
            overlays.Add(new CircleOverlay(hole.Row, hole.Column, radius, "#33A1FF", 3));
            if (scratches > 0) overlays.Add(new RegionPointOverlay(hole.Row - 20, hole.Column));
        }

        var countOk = holes.Count == Parameters.ExpectedNutCount;
        var circumferenceAllOk = holes.Count == Parameters.ExpectedNutCount && measurements.All(x => x.IsInnerCircumferenceOk);
        var items = new[]
        {
            new InspectionItem("螺母计数", $"检测到 {holes.Count} 个 / 目标 {Parameters.ExpectedNutCount} 个（软件模拟算法）", countOk),
            new InspectionItem("内圆周长", holes.Count == 0 ? "未提取到内孔" : string.Join("; ", measurements.Select(x => Parameters.PixelsPerMillimeter > 0
                ? $"#{x.Index} {x.InnerCircumferencePixels / Parameters.PixelsPerMillimeter:F3}mm ({x.InnerCircumferencePixels:F1}px)"
                : $"#{x.Index} {x.InnerCircumferencePixels:F1}px")), circumferenceAllOk),
            new InspectionItem("划痕检测", totalScratches == 0 ? "未发现划痕" : $"发现 {totalScratches} 处", totalScratches == 0)
        };
        stopwatch.Stop();
        var ok = items.All(x => x.IsOk);
        return Task.FromResult(new InspectionResult
        {
            Verdict = ok ? InspectionVerdict.Ok : InspectionVerdict.Ng,
            Items = items,
            Overlays = overlays,
            NutCount = holes.Count,
            NutMeasurements = measurements,
            InnerCircumferencePixels = measurements.Count == 0 ? null : measurements.Average(x => x.InnerCircumferencePixels),
            InnerCircumferenceMillimeters = measurements.Count == 0 || Parameters.PixelsPerMillimeter <= 0
                ? null
                : measurements.Average(x => x.InnerCircumferencePixels) / Parameters.PixelsPerMillimeter,
            InnerDiameterPixels = measurements.Count == 0 ? null : measurements.Average(x => x.InnerRadiusPixels * 2),
            ScratchCount = totalScratches,
            ElapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            Message = "软件模拟螺母视觉判定（非 HALCON 结果）",
            SourceFrameSequence = frame.Sequence,
            SourceCapturedAt = frame.CapturedAt
        });
    }

    private List<(double Row, double Column, int Area)> FindDarkCircularComponents(ImageFrame frame, CancellationToken cancellationToken)
    {
        var visited = new bool[checked(frame.Width * frame.Height)];
        var result = new List<(double Row, double Column, int Area)>();
        var threshold = Parameters.InnerHoleThresholdMaximum;
        var directions = new[] { -1, 1, -frame.Width, frame.Width };

        for (var row = 1; row < frame.Height - 1; row++)
        for (var column = 1; column < frame.Width - 1; column++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = row * frame.Width + column;
            if (visited[index] || frame.Data[row * frame.Stride + column] > threshold) continue;
            var queue = new Queue<int>();
            queue.Enqueue(index);
            visited[index] = true;
            long sumRow = 0;
            long sumColumn = 0;
            var area = 0;
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var currentRow = current / frame.Width;
                var currentColumn = current % frame.Width;
                area++;
                sumRow += currentRow;
                sumColumn += currentColumn;
                foreach (var offset in directions)
                {
                    var next = current + offset;
                    var nextRow = next / frame.Width;
                    var nextColumn = next % frame.Width;
                    if (nextRow <= 0 || nextRow >= frame.Height - 1 || nextColumn <= 0 || nextColumn >= frame.Width - 1
                        || visited[next] || frame.Data[nextRow * frame.Stride + nextColumn] > threshold) continue;
                    visited[next] = true;
                    queue.Enqueue(next);
                }
            }
            if (area >= Parameters.InnerHoleAreaMinimum && area <= Parameters.InnerHoleAreaMaximum)
                result.Add((sumRow / (double)area, sumColumn / (double)area, area));
        }
        return result.OrderBy(x => x.Column).ToList();
    }

    private static int CountInjectedScratch(ImageFrame frame, double row, double column, double holeRadius)
    {
        var bright = 0;
        var outer = holeRadius + 55;
        for (var y = Math.Max(0, (int)(row - outer)); y < Math.Min(frame.Height, (int)(row + outer)); y++)
        for (var x = Math.Max(0, (int)(column - outer)); x < Math.Min(frame.Width, (int)(column + outer)); x++)
        {
            var distance = Math.Sqrt(Math.Pow(x - column, 2) + Math.Pow(y - row, 2));
            if (distance > holeRadius + 7 && distance < outer && frame.Data[y * frame.Stride + x] >= 245) bright++;
        }
        return bright > 30 ? 1 : 0;
    }

    public void Dispose() { }
}
