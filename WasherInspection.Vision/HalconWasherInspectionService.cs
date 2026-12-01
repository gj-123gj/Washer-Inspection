using System.Diagnostics;
using System.Text.Json;
using HalconDotNet;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Vision;

/// <summary>
/// HALCON 螺母检测：形状模板负责定位与计数，局部暗圆区域负责内孔周长，
/// 仅在每颗螺母的环形表面内检测明/暗细长划痕。
/// </summary>
public sealed class HalconWasherInspectionService : IVisionInspectionService
{
    private readonly object _modelGate = new();
    private HTuple? _modelId;
    private bool _disposed;

    public bool IsTemplateLoaded
    {
        get { lock (_modelGate) return !_disposed && _modelId is { Length: > 0 }; }
    }

    public string? TemplatePath { get; private set; }
    public VisionParameters Parameters { get; }

    public HalconWasherInspectionService(VisionParameters parameters, string? templatePath = null)
    {
        Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
        HalconRuntimeBootstrapper.EnsureLoaded();
        if (!string.IsNullOrWhiteSpace(templatePath))
        {
            if (!File.Exists(templatePath))
                throw new FileNotFoundException("配置为 HALCON 模式，但指定的螺母模板不存在。请在界面中制作模板或修正 TemplatePath。", templatePath);
            LoadTemplate(templatePath);
        }
    }

    public Task<ImageFrame> LoadImageAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return HalconImageConverter.FromFile(path); }
            catch (Exception ex) when (ex is HOperatorException or ArgumentException)
            {
                throw new InvalidDataException($"HALCON 无法读取离线图像“{path}”。请确认格式受支持且文件未损坏。", ex);
            }
        }, cancellationToken);

    public Task CreateTemplateAsync(ImageFrame frame, VisionRoi? roi, string path, CancellationToken cancellationToken = default) =>
        Task.Run(() => CreateTemplate(frame, roi, path, cancellationToken), cancellationToken);

    private void CreateTemplate(ImageFrame frame, VisionRoi? roi, string path, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(Path.GetExtension(path), ".shm", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("HALCON 形状模板必须使用 .shm 扩展名。", nameof(path));
        if (roi is null)
            throw new InvalidOperationException("螺母模板必须使用手工 ROI。请冻结清晰图像，并只框选一颗完整螺母。");
        roi.Validate(frame.Width, frame.Height);

        try
        {
            using var image = HalconImageConverter.ToHObject(frame);
            // 用户用矩形框选一颗螺母，但形状模板只使用其内接圆域。
            // 这样不会把矩形四角的木纹、输送带纹理一并写进模板。
            var roiCenterRow = (roi.Row1 + roi.Row2) / 2d;
            var roiCenterColumn = (roi.Column1 + roi.Column2) / 2d;
            // 采用螺母中央约 60% 直径的稳定特征（内孔及其金属圆环），
            // 避免六角外沿因透视、倒角高光差异造成同批螺母漏匹配。
            var modelRadius = Math.Min(roi.Row2 - roi.Row1, roi.Column2 - roi.Column1) * 0.30;
            HOperatorSet.GenCircle(out HObject modelRegion, roiCenterRow, roiCenterColumn, modelRadius);
            using (modelRegion)
            {
                HOperatorSet.ReduceDomain(image, modelRegion, out HObject reduced);
                using (reduced)
                {
                    HOperatorSet.CreateScaledShapeModel(
                        reduced,
                        "auto",
                        DegreesToRadians(Parameters.MatchAngleStartDegrees),
                        DegreesToRadians(Parameters.MatchAngleExtentDegrees),
                        "auto",
                        Parameters.MatchScaleMinimum,
                        Parameters.MatchScaleMaximum,
                        "auto",
                        "auto",
                        // 金属螺母高光会使局部边缘极性翻转，忽略局部极性比固定极性更适合现场光照。
                        "ignore_local_polarity",
                        "auto",
                        "auto",
                        out HTuple model);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                        HOperatorSet.WriteShapeModel(model, path);
                        WriteMetadata(path, frame, roi);
                        ReplaceModel(model, Path.GetFullPath(path));
                        model = null!;
                    }
                    finally
                    {
                        if (model is { Length: > 0 }) HOperatorSet.ClearShapeModel(model);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is HOperatorException or InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"螺母模板创建失败：{ex.Message} 建议使用边缘清晰的一颗标准螺母，ROI 尽量贴近螺母外轮廓并排除相邻螺母和背景纹理。",
                ex);
        }
    }

    public Task LoadTemplateAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            LoadTemplate(path);
        }, cancellationToken);

    private void LoadTemplate(string path)
    {
        ThrowIfDisposed();
        if (!File.Exists(path))
            throw new FileNotFoundException("找不到 HALCON 螺母模板。请先制作或加载有效的 .shm 文件。", path);
        try
        {
            HOperatorSet.ReadShapeModel(path, out HTuple model);
            ReplaceModel(model, Path.GetFullPath(path));
        }
        catch (HOperatorException ex)
        {
            throw new InvalidDataException($"HALCON 模板无效或版本不兼容：{path}。请用当前 HALCON 版本重新制作。", ex);
        }
    }

    public Task<InspectionResult> InspectAsync(ImageFrame frame, CancellationToken cancellationToken = default) =>
        Task.Run(() => Inspect(frame, cancellationToken), cancellationToken);

    private InspectionResult Inspect(ImageFrame frame, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        if (!IsTemplateLoaded)
            throw new InvalidOperationException("当前为 HALCON 螺母检测模式，但尚未加载模板。请冻结图像、只框选一颗螺母并制作模板。");
        ValidateParameters();

        var stopwatch = Stopwatch.StartNew();
        cancellationToken.ThrowIfCancellationRequested();
        using var image = HalconImageConverter.ToHObject(frame);

        HTuple rows;
        HTuple columns;
        HTuple angles;
        HTuple scales;
        HTuple scores;
        lock (_modelGate)
        {
            ThrowIfDisposed();
            HOperatorSet.FindScaledShapeModel(
                image,
                _modelId!,
                DegreesToRadians(Parameters.MatchAngleStartDegrees),
                DegreesToRadians(Parameters.MatchAngleExtentDegrees),
                Parameters.MatchScaleMinimum,
                Parameters.MatchScaleMaximum,
                Parameters.MinimumMatchScore,
                Parameters.MaximumMatches,
                Parameters.MaximumOverlap,
                "least_squares",
                0,
                Parameters.MatchGreediness,
                out rows,
                out columns,
                out angles,
                out scales,
                out scores);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var overlays = new List<VisionOverlay>();
        for (var i = 0; i < scores.Length; i++)
        {
            overlays.Add(new CrossOverlay(rows[i].D, columns[i].D, 28));
            overlays.Add(new TextOverlay(rows[i].D + 18, columns[i].D + 18, $"#{i + 1}  S={scores[i].D:F3}  Z={scales[i].D:F2}", "#FFD54F"));
        }

        var countOk = scores.Length == Parameters.ExpectedNutCount;
        var items = new List<InspectionItem>
        {
            new(
                "螺母计数",
                scores.Length == 0
                    ? $"未找到螺母 / 目标 {Parameters.ExpectedNutCount} 个"
                    : $"检测到 {scores.Length} 个 / 目标 {Parameters.ExpectedNutCount} 个，最高匹配分 {scores.TupleMax().D:F3}",
                countOk,
                countOk ? null : "请检查模板、最低匹配分、最大匹配数以及螺母遮挡")
        };

        var holes = new List<InnerHoleMeasurement>();
        for (var i = 0; i < scores.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hole = FindInnerHole(image, i + 1, rows[i].D, columns[i].D, scores[i].D, scales[i].D);
            if (hole is null) continue;
            holes.Add(hole);
            overlays.Add(new CircleOverlay(hole.Row, hole.Column, hole.Radius, "#33A1FF", 3));
            var overlayCircumferenceText = Parameters.PixelsPerMillimeter > 0
                ? $"L={hole.Circumference / Parameters.PixelsPerMillimeter:F3}mm"
                : $"L={hole.Circumference:F1}px";
            overlays.Add(new TextOverlay(
                hole.Row - hole.Radius - 12,
                hole.Column - hole.Radius,
                overlayCircumferenceText,
                hole.IsWithinTolerance ? "#00FF66" : "#FF3B30"));
        }

        var circumferenceOk = holes.Count == scores.Length
            && holes.Count == Parameters.ExpectedNutCount
            && holes.All(x => x.IsWithinTolerance);
        var circumferenceText = holes.Count == 0
            ? "未提取到有效内孔"
            : string.Join("; ", holes.Select(x => Parameters.PixelsPerMillimeter > 0
                ? $"#{x.Index} {x.Circumference / Parameters.PixelsPerMillimeter:F3}mm ({x.Circumference:F1}px)"
                : $"#{x.Index} {x.Circumference:F1}px"));
        items.Add(new InspectionItem(
            "内圆周长",
            circumferenceText,
            circumferenceOk,
            $"允许范围 {Parameters.InnerCircumferenceMinimum:F1}～{Parameters.InnerCircumferenceMaximum:F1}px；成功提取 {holes.Count}/{scores.Length} 个内孔"));

        var scratchByNut = DetectScratches(image, holes, overlays, cancellationToken);
        var scratchCount = scratchByNut.Sum(x => x.Value);
        items.Add(new InspectionItem(
            "划痕检测",
            scratchCount == 0
                ? "未发现划痕"
                : $"发现 {scratchCount} 处；" + string.Join(", ", scratchByNut.Where(x => x.Value > 0).Select(x => $"#{x.Key}={x.Value}")),
            scratchCount == 0));

        var nutMeasurements = holes.Select(hole => new NutMeasurement(
            hole.Index,
            hole.Row,
            hole.Column,
            hole.MatchScore,
            hole.Radius,
            hole.Circumference,
            scratchByNut.GetValueOrDefault(hole.Index),
            hole.IsWithinTolerance,
            Parameters.PixelsPerMillimeter > 0 ? hole.Circumference / Parameters.PixelsPerMillimeter : null)).ToArray();

        stopwatch.Stop();
        var ok = items.All(x => x.IsOk);
        return new InspectionResult
        {
            Verdict = ok ? InspectionVerdict.Ok : InspectionVerdict.Ng,
            Items = items,
            Overlays = overlays,
            NutCount = scores.Length,
            NutMeasurements = nutMeasurements,
            InnerCircumferencePixels = holes.Count == 0 ? null : holes.Average(x => x.Circumference),
            InnerCircumferenceMillimeters = holes.Count == 0 || Parameters.PixelsPerMillimeter <= 0
                ? null
                : holes.Average(x => x.Circumference) / Parameters.PixelsPerMillimeter,
            // 仅为旧数据库字段兼容保留内径平均值；业务判定使用 InnerCircumferencePixels。
            InnerDiameterPixels = holes.Count == 0 ? null : holes.Average(x => x.Radius * 2),
            ScratchCount = scratchCount,
            ElapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            Message = ok ? "HALCON 螺母检测通过" : "HALCON 螺母检测不通过",
            SourceFrameSequence = frame.Sequence,
            SourceCapturedAt = frame.CapturedAt
        };
    }

    private InnerHoleMeasurement? FindInnerHole(
        HObject image,
        int index,
        double matchRow,
        double matchColumn,
        double matchScore,
        double matchScale)
    {
        HOperatorSet.GenCircle(out HObject searchRegion, matchRow, matchColumn, Parameters.InnerHoleSearchRadius * matchScale);
        using (searchRegion)
        {
            HOperatorSet.ReduceDomain(image, searchRegion, out HObject reduced);
            using (reduced)
            {
                HOperatorSet.Threshold(
                    reduced,
                    out HObject dark,
                    Parameters.InnerHoleThresholdMinimum,
                    Parameters.InnerHoleThresholdMaximum);
                using (dark)
                {
                    HOperatorSet.ClosingCircle(dark, out HObject closed, 3.5);
                    using (closed)
                    {
                        HOperatorSet.Connection(closed, out HObject connected);
                        using (connected)
                        {
                            HOperatorSet.SelectShape(
                                connected,
                                out HObject candidates,
                                new HTuple(["area", "circularity"]),
                                "and",
                                new HTuple([Parameters.InnerHoleAreaMinimum, Parameters.InnerHoleCircularityMinimum]),
                                new HTuple([Parameters.InnerHoleAreaMaximum, 1d]));
                            using (candidates)
                            {
                                HOperatorSet.CountObj(candidates, out HTuple count);
                                if (count.I == 0) return null;
                                HOperatorSet.AreaCenter(candidates, out _, out HTuple candidateRows, out HTuple candidateColumns);
                                var bestObject = -1;
                                var bestDistance = double.MaxValue;
                                for (var i = 0; i < count.I; i++)
                                {
                                    var distance = Math.Sqrt(
                                        Math.Pow(candidateRows[i].D - matchRow, 2)
                                        + Math.Pow(candidateColumns[i].D - matchColumn, 2));
                                    if (distance < bestDistance)
                                    {
                                        bestDistance = distance;
                                        bestObject = i + 1;
                                    }
                                }
                                if (bestObject < 1 || bestDistance > Parameters.InnerHoleCenterTolerance) return null;

                                HOperatorSet.SelectObj(candidates, out HObject selected, bestObject);
                                using (selected)
                                {
                                    HOperatorSet.SmallestCircle(selected, out HTuple row, out HTuple column, out HTuple radius);
                                    if (radius.Length == 0 || radius[0].D <= 0) return null;
                                    var circumference = 2 * Math.PI * radius[0].D;
                                    var within = circumference >= Parameters.InnerCircumferenceMinimum
                                        && circumference <= Parameters.InnerCircumferenceMaximum;
                                    return new InnerHoleMeasurement(
                                        index,
                                        row[0].D,
                                        column[0].D,
                                        radius[0].D,
                                        circumference,
                                        matchScore,
                                        matchScale,
                                        within);
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private Dictionary<int, int> DetectScratches(
        HObject image,
        IReadOnlyList<InnerHoleMeasurement> holes,
        List<VisionOverlay> overlays,
        CancellationToken cancellationToken)
    {
        var result = holes.ToDictionary(x => x.Index, _ => 0);
        if (holes.Count == 0) return result;

        var meanWindow = Math.Max(
            3,
            Parameters.MeanWindowSize % 2 == 0 ? Parameters.MeanWindowSize + 1 : Parameters.MeanWindowSize);
        HOperatorSet.MeanImage(image, out HObject mean, meanWindow, meanWindow);
        using (mean)
        {
            HOperatorSet.DynThreshold(image, mean, out HObject dark, Parameters.ScratchSensitivity, "dark");
            using (dark)
            {
                HOperatorSet.DynThreshold(image, mean, out HObject light, Parameters.ScratchSensitivity, "light");
                using (light)
                {
                    // 明、暗划痕分开连通，防止一条高反差边缘的明暗两侧被闭运算
                    // 与螺母结构边缘粘连成大区域，进而被细长度筛选错误剔除。
                    HOperatorSet.ClosingCircle(dark, out HObject darkClosed, Parameters.EdgeErosionRadius);
                    using (darkClosed)
                    {
                        HOperatorSet.ClosingCircle(light, out HObject lightClosed, Parameters.EdgeErosionRadius);
                        using (lightClosed)
                        {
                            foreach (var hole in holes)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                var darkPoints = FindScratchPoints(darkClosed, hole);
                                var lightPoints = FindScratchPoints(lightClosed, hole);
                                // 同一划痕通常同时产生明暗边缘，取缺陷段较多的一侧，避免双计数。
                                var points = lightPoints.Count >= darkPoints.Count ? lightPoints : darkPoints;
                                result[hole.Index] = points.Count;
                                overlays.AddRange(points.Select(point => new RegionPointOverlay(point.Row, point.Column)));
                            }
                        }
                    }
                }
            }
        }
        return result;
    }

    private List<(double Row, double Column)> FindScratchPoints(HObject deviations, InnerHoleMeasurement hole)
    {
        // NutSurfaceRadius 是当前图像中的实测像素参数，不叠加模板匹配比例。
        var outerRadius = Parameters.NutSurfaceRadius - Parameters.ScratchOuterMargin;
        var innerRadius = hole.Radius + Parameters.ScratchInnerMargin;
        if (outerRadius <= innerRadius) return [];

        HOperatorSet.GenCircle(out HObject outerCircle, hole.Row, hole.Column, outerRadius);
        using (outerCircle)
        {
            HOperatorSet.GenCircle(out HObject innerCircle, hole.Row, hole.Column, innerRadius);
            using (innerCircle)
            {
                HOperatorSet.Difference(outerCircle, innerCircle, out HObject nutSurface);
                using (nutSurface)
                {
                    HOperatorSet.Intersection(deviations, nutSurface, out HObject onNut);
                    using (onNut)
                    {
                        HOperatorSet.Connection(onNut, out HObject connected);
                        using (connected)
                        {
                            HOperatorSet.SelectShape(
                                connected,
                                out HObject scratches,
                                new HTuple(["area", "anisometry"]),
                                "and",
                                new HTuple([Parameters.ScratchMinimumArea, Parameters.ScratchMinimumAnisometry]),
                                new HTuple([999999d, 100d]));
                            using (scratches)
                            {
                                HOperatorSet.CountObj(scratches, out HTuple count);
                                var points = new List<(double Row, double Column)>(count.I);
                                for (var i = 1; i <= count.I; i++)
                                {
                                    HOperatorSet.SelectObj(scratches, out HObject one, i);
                                    using (one)
                                    {
                                        HOperatorSet.AreaCenter(one, out _, out HTuple row, out HTuple column);
                                        points.Add((row.D, column.D));
                                    }
                                }
                                return points;
                            }
                        }
                    }
                }
            }
        }
    }

    private void ValidateParameters()
    {
        if (Parameters.MinimumMatchScore is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(Parameters.MinimumMatchScore));
        if (Parameters.ExpectedNutCount < 1)
            throw new ArgumentOutOfRangeException(nameof(Parameters.ExpectedNutCount));
        if (Parameters.MaximumMatches < 0)
            throw new ArgumentOutOfRangeException(nameof(Parameters.MaximumMatches));
        if (Parameters.MatchScaleMinimum <= 0 || Parameters.MatchScaleMaximum < Parameters.MatchScaleMinimum)
            throw new ArgumentException("模板缩放范围无效。");
        if (Parameters.InnerHoleThresholdMinimum < 0
            || Parameters.InnerHoleThresholdMaximum > 255
            || Parameters.InnerHoleThresholdMinimum >= Parameters.InnerHoleThresholdMaximum)
            throw new ArgumentException("内孔灰度阈值必须满足 0 <= 下限 < 上限 <= 255。");
        if (Parameters.InnerCircumferenceMinimum >= Parameters.InnerCircumferenceMaximum)
            throw new ArgumentException("内圆周长下限必须小于上限。");
        if (Parameters.InnerHoleAreaMinimum >= Parameters.InnerHoleAreaMaximum
            || Parameters.InnerHoleCircularityMinimum is < 0 or > 1
            || Parameters.InnerHoleSearchRadius <= 0
            || Parameters.InnerHoleCenterTolerance <= 0)
            throw new ArgumentException("内孔面积、圆度、搜索半径或中心容差无效。");
        if (Parameters.NutSurfaceRadius <= Parameters.ScratchOuterMargin
            || Parameters.ScratchMinimumArea <= 0
            || Parameters.ScratchMinimumAnisometry < 1
            || Parameters.EdgeErosionRadius <= 0)
            throw new ArgumentException("螺母表面或划痕参数无效。");
    }

    private static void WriteMetadata(string path, ImageFrame frame, VisionRoi roi)
    {
        var metadata = new
        {
            ObjectType = "Nut",
            CreatedAt = DateTimeOffset.Now,
            frame.Width,
            frame.Height,
            frame.Sequence,
            Roi = roi,
            Measurement = "InnerCircleCircumference",
            Units = "pixel"
        };
        File.WriteAllText(path + ".meta.json", JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void ReplaceModel(HTuple model, string path)
    {
        lock (_modelGate)
        {
            ThrowIfDisposed();
            if (_modelId is { Length: > 0 }) HOperatorSet.ClearShapeModel(_modelId);
            _modelId = model;
            TemplatePath = path;
        }
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180d;
    private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(HalconWasherInspectionService)); }

    public void Dispose()
    {
        lock (_modelGate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_modelId is { Length: > 0 }) HOperatorSet.ClearShapeModel(_modelId);
            _modelId = null;
            TemplatePath = null;
        }
    }

    private sealed record InnerHoleMeasurement(
        int Index,
        double Row,
        double Column,
        double Radius,
        double Circumference,
        double MatchScore,
        double MatchScale,
        bool IsWithinTolerance);
}
