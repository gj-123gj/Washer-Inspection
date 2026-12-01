using System.Globalization;
using System.Windows;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.UI;

public partial class VisionSettingsWindow : Window
{
    private readonly VisionParameters _parameters;

    public VisionSettingsWindow(VisionParameters parameters)
    {
        InitializeComponent();
        _parameters = parameters;
        PixelsPerMillimeterBox.Text = F(parameters.PixelsPerMillimeter);
        var calibrated = parameters.PixelsPerMillimeter > 0;
        CircumferenceMinLabel.Text = calibrated ? "内圆周长下限(mm)" : "内圆周长下限(px)";
        CircumferenceMaxLabel.Text = calibrated ? "内圆周长上限(mm)" : "内圆周长上限(px)";
        MatchScoreBox.Text = F(parameters.MinimumMatchScore);
        ExpectedCountBox.Text = parameters.ExpectedNutCount.ToString();
        AngleStartBox.Text = F(parameters.MatchAngleStartDegrees);
        AngleExtentBox.Text = F(parameters.MatchAngleExtentDegrees);
        MaximumMatchesBox.Text = parameters.MaximumMatches.ToString();
        MaximumOverlapBox.Text = F(parameters.MaximumOverlap);
        ScaleMinimumBox.Text = F(parameters.MatchScaleMinimum);
        ScaleMaximumBox.Text = F(parameters.MatchScaleMaximum);
        CircumferenceMinBox.Text = F(calibrated ? parameters.InnerCircumferenceMinimum / parameters.PixelsPerMillimeter : parameters.InnerCircumferenceMinimum);
        CircumferenceMaxBox.Text = F(calibrated ? parameters.InnerCircumferenceMaximum / parameters.PixelsPerMillimeter : parameters.InnerCircumferenceMaximum);
        HoleThresholdMinBox.Text = parameters.InnerHoleThresholdMinimum.ToString();
        HoleThresholdMaxBox.Text = parameters.InnerHoleThresholdMaximum.ToString();
        HoleAreaMinBox.Text = F(parameters.InnerHoleAreaMinimum);
        HoleAreaMaxBox.Text = F(parameters.InnerHoleAreaMaximum);
        HoleCircularityBox.Text = F(parameters.InnerHoleCircularityMinimum);
        HoleSearchRadiusBox.Text = F(parameters.InnerHoleSearchRadius);
        HoleCenterToleranceBox.Text = F(parameters.InnerHoleCenterTolerance);
        NutSurfaceRadiusBox.Text = F(parameters.NutSurfaceRadius);
        ScratchSensitivityBox.Text = F(parameters.ScratchSensitivity);
        ScratchAreaBox.Text = F(parameters.ScratchMinimumArea);
        ScratchAnisometryBox.Text = F(parameters.ScratchMinimumAnisometry);
        ErosionRadiusBox.Text = F(parameters.EdgeErosionRadius);
        MeanWindowBox.Text = parameters.MeanWindowSize.ToString();
        ScratchInnerMarginBox.Text = F(parameters.ScratchInnerMargin);
        ScratchOuterMarginBox.Text = F(parameters.ScratchOuterMargin);
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var circumferenceInputIsMm = _parameters.PixelsPerMillimeter > 0;
            var score = D(MatchScoreBox.Text, "最低匹配分");
            var pixelsPerMillimeter = D(PixelsPerMillimeterBox.Text, "标定比例");
            var expected = I(ExpectedCountBox.Text, "期望数量");
            var angleStart = D(AngleStartBox.Text, "角度起点");
            var angleExtent = D(AngleExtentBox.Text, "角度范围");
            var maximumMatches = I(MaximumMatchesBox.Text, "最大匹配数");
            var overlap = D(MaximumOverlapBox.Text, "最大重叠");
            var scaleMinimum = D(ScaleMinimumBox.Text, "最小缩放比例");
            var scaleMaximum = D(ScaleMaximumBox.Text, "最大缩放比例");
            var circumferenceMinInput = D(CircumferenceMinBox.Text, "内圆周长下限");
            var circumferenceMaxInput = D(CircumferenceMaxBox.Text, "内圆周长上限");
            var holeThresholdMin = I(HoleThresholdMinBox.Text, "内孔灰度下限");
            var holeThresholdMax = I(HoleThresholdMaxBox.Text, "内孔灰度上限");
            var holeAreaMin = D(HoleAreaMinBox.Text, "内孔面积下限");
            var holeAreaMax = D(HoleAreaMaxBox.Text, "内孔面积上限");
            var holeCircularity = D(HoleCircularityBox.Text, "内孔最小圆度");
            var holeSearchRadius = D(HoleSearchRadiusBox.Text, "内孔搜索半径");
            var holeCenterTolerance = D(HoleCenterToleranceBox.Text, "中心允许偏差");
            var nutSurfaceRadius = D(NutSurfaceRadiusBox.Text, "螺母表面半径");
            var scratchSensitivity = D(ScratchSensitivityBox.Text, "划痕灵敏度");
            var scratchArea = D(ScratchAreaBox.Text, "划痕最小面积");
            var scratchAnisometry = D(ScratchAnisometryBox.Text, "最小各向异性");
            var erosion = D(ErosionRadiusBox.Text, "腐蚀半径");
            var meanWindow = I(MeanWindowBox.Text, "均值窗口");
            var scratchInnerMargin = D(ScratchInnerMarginBox.Text, "内孔边缘排除宽度");
            var scratchOuterMargin = D(ScratchOuterMarginBox.Text, "外轮廓排除宽度");

            if (score is < 0 or > 1 || overlap is < 0 or > 1 || expected < 1 || maximumMatches < 0 || angleExtent <= 0)
                throw new ArgumentException("匹配分数、重叠率、数量或角度范围无效。");
            if (scaleMinimum <= 0 || scaleMaximum < scaleMinimum)
                throw new ArgumentException("模板缩放比例必须大于 0，且最大值不能小于最小值。");
            if (pixelsPerMillimeter < 0)
                throw new ArgumentException("标定比例不能小于 0。");
            if (circumferenceMinInput >= circumferenceMaxInput || holeAreaMin >= holeAreaMax)
                throw new ArgumentException("内圆周长或内孔面积下限必须小于上限。");
            if (holeThresholdMin < 0 || holeThresholdMax > 255 || holeThresholdMin >= holeThresholdMax)
                throw new ArgumentException("内孔灰度阈值必须满足 0 ≤ 下限 < 上限 ≤ 255。");
            if (holeCircularity is < 0 or > 1 || holeSearchRadius <= 0 || holeCenterTolerance <= 0 || nutSurfaceRadius <= 0)
                throw new ArgumentException("内孔圆度、搜索半径、中心偏差或螺母表面半径无效。");
            if (meanWindow < 3) throw new ArgumentException("均值窗口必须大于等于 3。");

            _parameters.MinimumMatchScore = score;
            _parameters.PixelsPerMillimeter = pixelsPerMillimeter;
            _parameters.ExpectedNutCount = expected;
            _parameters.MatchAngleStartDegrees = angleStart;
            _parameters.MatchAngleExtentDegrees = angleExtent;
            _parameters.MaximumMatches = maximumMatches;
            _parameters.MaximumOverlap = overlap;
            _parameters.MatchScaleMinimum = scaleMinimum;
            _parameters.MatchScaleMaximum = scaleMaximum;
            _parameters.InnerCircumferenceMinimum = circumferenceInputIsMm ? circumferenceMinInput * _parameters.PixelsPerMillimeter : circumferenceMinInput;
            _parameters.InnerCircumferenceMaximum = circumferenceInputIsMm ? circumferenceMaxInput * _parameters.PixelsPerMillimeter : circumferenceMaxInput;
            _parameters.InnerHoleThresholdMinimum = holeThresholdMin;
            _parameters.InnerHoleThresholdMaximum = holeThresholdMax;
            _parameters.InnerHoleAreaMinimum = holeAreaMin;
            _parameters.InnerHoleAreaMaximum = holeAreaMax;
            _parameters.InnerHoleCircularityMinimum = holeCircularity;
            _parameters.InnerHoleSearchRadius = holeSearchRadius;
            _parameters.InnerHoleCenterTolerance = holeCenterTolerance;
            _parameters.NutSurfaceRadius = nutSurfaceRadius;
            _parameters.ScratchSensitivity = scratchSensitivity;
            _parameters.ScratchMinimumArea = scratchArea;
            _parameters.ScratchMinimumAnisometry = scratchAnisometry;
            _parameters.EdgeErosionRadius = erosion;
            _parameters.MeanWindowSize = meanWindow % 2 == 0 ? meanWindow + 1 : meanWindow;
            _parameters.ScratchInnerMargin = scratchInnerMargin;
            _parameters.ScratchOuterMargin = scratchOuterMargin;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "参数错误", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static double D(string text, string name) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || double.TryParse(text, out value)
            ? value : throw new FormatException($"{name}不是有效数字。");
    private static int I(string text, string name) =>
        int.TryParse(text, out var value) ? value : throw new FormatException($"{name}不是有效整数。");
}
