using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HalconDotNet;
using Microsoft.Win32;
using WasherInspectionCodex.Application;
using WasherInspectionCodex.Core;
using WasherInspectionCodex.Vision;

namespace WasherInspectionCodex.UI;

public partial class MainWindow : Window
{
    private readonly DetectionCoordinator _coordinator;
    private readonly ILogService _log;
    private readonly AppOptions _options;
    private readonly ISimulatedPlcControl? _simulatedPlc;
    private string? _cameraDeviceId;
    private ImageFrame? _workingFrame;
    private VisionRoi? _templateRoi;
    private InspectionResult? _lastResult;
    private bool _frozen;
    private bool _closing;
    private bool _imagePartInitialized;
    private int _displayPending;

    public MainWindow(DetectionCoordinator coordinator, ILogService log, AppOptions options)
    {
        InitializeComponent();
        _coordinator = coordinator;
        _log = log;
        _options = options;
        _simulatedPlc = coordinator.Plc as ISimulatedPlcControl;
        ResultGrid.ItemsSource = Array.Empty<InspectionItem>();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _log.EntryWritten += Log_EntryWritten;
        _coordinator.Camera.StatusChanged += Device_StatusChanged;
        _coordinator.Plc.StatusChanged += Device_StatusChanged;
        _coordinator.Camera.FrameArrived += Camera_FrameArrived;
        _coordinator.DetectionCompleted += Coordinator_DetectionCompleted;
        _coordinator.RunningChanged += Coordinator_RunningChanged;

        FillStaticInformation();
        RefreshUi();
        await UiAsync(async () =>
        {
            await _coordinator.InitializeAsync();
            var cameras = await _coordinator.Camera.EnumerateAsync();
            _cameraDeviceId = SelectCamera(cameras);
            _log.Info(cameras.Count == 0
                ? "未发现相机。"
                : $"发现 {cameras.Count} 台相机，当前选择：{cameras.First(x => x.Id == _cameraDeviceId).DisplayName}");
            _log.Info($"系统启动完成：相机={_options.EffectiveCameraMode}，视觉={_options.EffectiveVisionMode}，PLC={_options.EffectivePlcMode}。");
        }, "系统初始化失败");
    }

    private void FillStaticInformation()
    {
        ExposureBox.Text = _options.Camera.ExposureMicroseconds.ToString(CultureInfo.InvariantCulture);
        GainBox.Text = _options.Camera.Gain.ToString(CultureInfo.InvariantCulture);
        ModeText.Text = $"相机：{ModeName(_options.EffectiveCameraMode)}\n视觉：{ModeName(_options.EffectiveVisionMode)}\nPLC：{ModeName(_options.EffectivePlcMode)}\n存储：{_options.Storage.Provider}";
        RefreshTemplateStatus();
        SimulateTriggerButton.Visibility = _simulatedPlc is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private string? SelectCamera(IReadOnlyList<CameraDeviceInfo> cameras)
    {
        if (cameras.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(_options.Camera.PreferredDeviceId)
            && cameras.Any(x => string.Equals(x.Id, _options.Camera.PreferredDeviceId, StringComparison.OrdinalIgnoreCase)))
            return _options.Camera.PreferredDeviceId;
        return cameras[0].Id;
    }

    private async void ConnectCamera_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        if (_cameraDeviceId is null)
        {
            var cameras = await _coordinator.Camera.EnumerateAsync();
            _cameraDeviceId = SelectCamera(cameras);
            if (_cameraDeviceId is null) throw new InvalidOperationException("没有发现可连接的相机。");
        }
        await _coordinator.Camera.ConnectAsync(_cameraDeviceId);
        await _coordinator.Camera.SetExposureAsync(_options.Camera.ExposureMicroseconds);
        await _coordinator.Camera.SetGainAsync(_options.Camera.Gain);
        await _coordinator.Camera.StartAcquisitionAsync();
        _log.Info("相机已连接并开始实时采集。");
        RefreshUi();
    }, "连接相机失败");

    private async void DisconnectCamera_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        if (_coordinator.IsRunning) await _coordinator.StopAsync();
        await _coordinator.Camera.DisconnectAsync();
        _frozen = false;
        _workingFrame = null;
        _log.Info("相机已断开。");
        RefreshUi();
    }, "断开相机失败");

    private async void ConnectPlc_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        await _coordinator.ConnectPlcAsync();
        _log.Info(_simulatedPlc is null
            ? $"PLC 已连接：{_options.Plc.IpAddress} Rack={_options.Plc.Rack} Slot={_options.Plc.Slot}"
            : "软件 PLC 已连接。");
        RefreshUi();
    }, "连接 PLC 失败");

    private async void DisconnectPlc_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        if (_coordinator.IsRunning) await _coordinator.StopAsync();
        await _coordinator.Plc.DisconnectAsync();
        _log.Info("PLC 已断开。");
        RefreshUi();
    }, "断开 PLC 失败");

    private async void Start_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        if (_options.EffectiveVisionMode == VisionMode.Halcon && !_coordinator.Vision.IsTemplateLoaded)
            throw new InvalidOperationException("HALCON 模式尚未加载模板。请展开“维护工具”，制作或加载模板后再启动。");
        await _coordinator.StartAsync();
    }, "启动检测失败");

    private async void Stop_Click(object sender, RoutedEventArgs e) => await UiAsync(
        () => _coordinator.StopAsync(), "停止检测失败");

    private void SimulateTrigger_Click(object sender, RoutedEventArgs e)
    {
        if (_simulatedPlc is null) return;
        try
        {
            _simulatedPlc.Trigger((ushort)ReadProductNumber());
            _log.Info("软件 PLC 触发信号已置位。");
        }
        catch (Exception ex) { ShowError("模拟触发失败", ex); }
    }

    private async void ManualInspect_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        EnsureTemplateReady();
        if (_coordinator.Camera.Status is not (DeviceStatus.Connected or DeviceStatus.Acquiring))
            throw new InvalidOperationException("请先连接相机。");
        if (!_coordinator.Camera.IsAcquiring) await _coordinator.Camera.StartAcquisitionAsync();
        await _coordinator.RunManualAsync(ReadProductNumber());
    }, "单次检测失败");

    private async void SaveCurrentImage_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        var path = await _coordinator.SaveCurrentFrameAsync(ReadProductNumber());
        MessageBox.Show(this, $"图像已保存：\n{path}", "保存完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }, "保存图像失败");

    private async void ApplyCameraParameters_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        var exposure = ParseDouble(ExposureBox.Text, "曝光");
        var gain = ParseDouble(GainBox.Text, "增益");
        await _coordinator.Camera.SetExposureAsync(exposure);
        await _coordinator.Camera.SetGainAsync(gain);
        _options.Camera.ExposureMicroseconds = exposure;
        _options.Camera.Gain = gain;
        _log.Info($"相机参数已应用：曝光 {exposure:F1} μs，增益 {gain:F2}。");
    }, "应用相机参数失败");

    private async void FreezeFrame_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        if (_frozen)
        {
            _frozen = false;
            _workingFrame = null;
            _templateRoi = null;
            FreezeButton.Content = "冻结图像";
            RoiStatusText.Text = "ROI：未绘制";
            _log.Info("恢复实时图像。");
            return;
        }
        _workingFrame = await _coordinator.GetLatestFrameAsync();
        _frozen = true;
        FreezeButton.Content = "恢复实时";
        DisplayFrame(_workingFrame, null);
        _log.Info($"已冻结图像帧 #{_workingFrame.Sequence}。");
    }, "冻结图像失败");

    private async void CalibrateScale_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        if (_workingFrame is null)
        {
            _workingFrame = await _coordinator.GetLatestFrameAsync();
            _frozen = true;
            FreezeButton.Content = "恢复实时";
            DisplayFrame(_workingFrame, null);
        }

        var dialog = new CalibrationLengthWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;

        MessageBox.Show(this,
            "请在图像窗口中按住鼠标左键，从标定件已知长度的起点拖到终点，然后松开。",
            "绘制标定线", MessageBoxButton.OK, MessageBoxImage.Information);
        var window = HalconView.HalconWindow;
        var points = await Task.Run(() =>
        {
            window.SetColor("yellow");
            window.SetLineWidth(2);
            window.DrawLine(out var row1, out var column1, out var row2, out var column2);
            return (row1, column1, row2, column2);
        });
        var pixelLength = Math.Sqrt(Math.Pow(points.row2 - points.row1, 2) + Math.Pow(points.column2 - points.column1, 2));
        if (!double.IsFinite(pixelLength) || pixelLength <= 0)
            throw new InvalidOperationException("标定线长度无效，请重新操作。");

        var scale = pixelLength / dialog.KnownLengthMillimeters;
        _coordinator.Vision.Parameters.PixelsPerMillimeter = scale;
        _options.Vision.PixelsPerMillimeter = scale;
        await SaveCalibrationAsync(scale);
        DisplayFrame(_workingFrame, [new TextOverlay(points.row1, points.column1, $"标定 {scale:F3}px/mm", "#FFD54F")]);
        _log.Info($"图像比例已标定：{pixelLength:F2}px / {dialog.KnownLengthMillimeters:F3}mm = {scale:F3}px/mm。");
        MessageBox.Show(this,
            $"标定完成：{scale:F3} px/mm。\n之后内圆周长和历史记录会显示为 mm，重启后仍会保留标定比例。",
            "标定完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }, "图像标定失败");

    private static async Task SaveCalibrationAsync(double pixelsPerMillimeter)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.local.json");
        JsonObject root;
        if (File.Exists(path))
            root = JsonNode.Parse(await File.ReadAllTextAsync(path)) as JsonObject ?? new JsonObject();
        else
            root = new JsonObject();
        if (root["App"] is not JsonObject app) root["App"] = app = new JsonObject();
        if (app["Vision"] is not JsonObject vision) app["Vision"] = vision = new JsonObject();
        vision["PixelsPerMillimeter"] = pixelsPerMillimeter;
        await File.WriteAllTextAsync(path, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private void LoadOfflineImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "图像文件|*.bmp;*.png;*.jpg;*.jpeg;*.tif;*.tiff|全部文件|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        _ = UiAsync(async () =>
        {
            _workingFrame = await _coordinator.LoadOfflineImageAsync(dialog.FileName);
            _frozen = true;
            _templateRoi = null;
            FreezeButton.Content = "恢复实时";
            RoiStatusText.Text = "ROI：未绘制";
            DisplayFrame(_workingFrame, null);
            _log.Info($"已加载离线图像：{dialog.FileName}");
        }, "加载离线图像失败");
    }

    private async void InspectWorkingImage_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        EnsureTemplateReady();
        if (_workingFrame is null) throw new InvalidOperationException("请先冻结相机图像或加载离线图像。");
        var result = await _coordinator.Vision.InspectAsync(_workingFrame);
        ShowInspectionResult(result, _workingFrame, "维护检测（不写 PLC/数据库）");
        _log.Info($"维护检测完成：{result.Verdict}，耗时 {result.ElapsedMilliseconds:F1} ms。");
    }, "检测当前图像失败");

    private void SaveResultImage_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResult is null)
        {
            MessageBox.Show(this, "尚无检测结果可保存。", "保存结果图", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new SaveFileDialog { Filter = "PNG 图像|*.png|BMP 图像|*.bmp", FileName = $"result-{DateTime.Now:yyyyMMdd-HHmmss}.png" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var image = HalconView.HalconWindow.DumpWindowImage();
            var format = Path.GetExtension(dialog.FileName).Equals(".bmp", StringComparison.OrdinalIgnoreCase) ? "bmp" : "png";
            image.WriteImage(format, 0, dialog.FileName);
            _log.Info($"结果图已保存：{dialog.FileName}");
        }
        catch (Exception ex) { ShowError("保存结果图失败", ex); }
    }

    private async void DrawRoi_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        if (_workingFrame is null)
        {
            _workingFrame = await _coordinator.GetLatestFrameAsync();
            _frozen = true;
            FreezeButton.Content = "恢复实时";
            DisplayFrame(_workingFrame, null);
        }
        MessageBox.Show(this, "请在图像中按住左键绘制矩形，松开后右键确认。ROI 内只保留一颗完整螺母，并尽量排除背景。",
            "绘制模板 ROI", MessageBoxButton.OK, MessageBoxImage.Information);
        var window = HalconView.HalconWindow;
        _templateRoi = await Task.Run(() =>
        {
            window.SetColor("yellow");
            window.SetLineWidth(2);
            window.DrawRectangle1(out var row1, out var column1, out var row2, out var column2);
            return new VisionRoi(row1, column1, row2, column2);
        });
        _templateRoi.Validate(_workingFrame.Width, _workingFrame.Height);
        RoiStatusText.Text = $"ROI：R[{_templateRoi.Row1:F0},{_templateRoi.Row2:F0}] C[{_templateRoi.Column1:F0},{_templateRoi.Column2:F0}]";
        DisplayFrame(_workingFrame, [new RectangleOverlay(_templateRoi.Row1, _templateRoi.Column1, _templateRoi.Row2, _templateRoi.Column2)]);
    }, "绘制 ROI 失败");

    private void CreateTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (_options.EffectiveVisionMode == VisionMode.Halcon && _templateRoi is null)
        {
            MessageBox.Show(this, "请先冻结图像并绘制 ROI。", "制作模板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var dialog = new SaveFileDialog
        {
            Filter = "HALCON 形状模板 (*.shm)|*.shm",
            FileName = "nut_model.shm",
            InitialDirectory = Path.Combine(AppContext.BaseDirectory, "models")
        };
        if (dialog.ShowDialog(this) != true) return;
        _ = UiAsync(async () =>
        {
            var frame = _workingFrame ?? await _coordinator.GetLatestFrameAsync();
            await _coordinator.CreateTemplateAsync(frame, _templateRoi, dialog.FileName);
            RefreshTemplateStatus();
            var result = await _coordinator.Vision.InspectAsync(frame);
            ShowInspectionResult(result, frame, "模板预览");
        }, "制作模板失败");
    }

    private void LoadTemplate_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "HALCON 形状模板 (*.shm)|*.shm|全部文件|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        _ = UiAsync(async () =>
        {
            await _coordinator.LoadTemplateAsync(dialog.FileName);
            RefreshTemplateStatus();
            RefreshUi();
        }, "加载模板失败");
    }

    private async void PreviewTemplate_Click(object sender, RoutedEventArgs e) => await UiAsync(async () =>
    {
        EnsureTemplateReady();
        var frame = _workingFrame ?? await _coordinator.GetLatestFrameAsync();
        var result = await _coordinator.Vision.InspectAsync(frame);
        ShowInspectionResult(result, frame, "模板预览");
    }, "模板预览失败");

    private void OpenVisionSettings_Click(object sender, RoutedEventArgs e)
    {
        var window = new VisionSettingsWindow(_coordinator.Vision.Parameters) { Owner = this };
        if (window.ShowDialog() == true) _log.Info("检测参数已更新，本次运行立即生效。");
    }

    private void OpenHistory_Click(object sender, RoutedEventArgs e)
    {
        var window = new HistoryWindow(_coordinator) { Owner = this };
        window.ShowDialog();
    }

    private void Camera_FrameArrived(object? sender, ImageFrame frame)
    {
        if (_frozen || Interlocked.Exchange(ref _displayPending, 1) != 0) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            try { DisplayFrame(frame, null); }
            finally { Interlocked.Exchange(ref _displayPending, 0); }
        });
    }

    private void Coordinator_DetectionCompleted(object? sender, DetectionCompletedEvent e) => _ = Dispatcher.InvokeAsync(() =>
        ShowInspectionResult(e.Result, e.Frame, $"ProductID: {e.Record.ProductNumber}   错误码: {e.Record.ErrorCode}"));

    private void ShowInspectionResult(InspectionResult result, ImageFrame frame, string source)
    {
        _lastResult = result;
        VerdictText.Text = result.Verdict.ToString().ToUpperInvariant();
        VerdictText.Foreground = result.Verdict switch
        {
            InspectionVerdict.Ok => Brushes.LimeGreen,
            InspectionVerdict.Ng => Brushes.Red,
            _ => Brushes.DarkOrange
        };
        CycleInfoText.Text = $"{source}   耗时: {result.ElapsedMilliseconds:F1} ms   帧: #{frame.Sequence}";
        ResultGrid.ItemsSource = result.Items;
        DisplayFrame(frame, result.Overlays);
    }

    private void DisplayFrame(ImageFrame frame, IReadOnlyList<VisionOverlay>? overlays)
    {
        try
        {
            using var image = HalconImageConverter.ToHObject(frame);
            var window = HalconView.HalconWindow;
            window.ClearWindow();
            if (!_imagePartInitialized)
            {
                HalconView.HImagePart = new Rect(0, 0, frame.Width, frame.Height);
                _imagePartInitialized = true;
            }
            window.DispObj(image);
            if (overlays is null) return;
            foreach (var overlay in overlays)
            {
                window.SetColor(ToHalconColor(overlay.Color));
                window.SetLineWidth((int)Math.Max(1, overlay.LineWidth));
                switch (overlay)
                {
                    case CircleOverlay circle:
                        window.DispCircle(circle.Row, circle.Column, circle.Radius);
                        break;
                    case CrossOverlay cross:
                        window.DispCross(cross.Row, cross.Column, cross.Size, 0);
                        break;
                    case RegionPointOverlay point:
                        window.DispCross(point.Row, point.Column, 16, Math.PI / 4);
                        break;
                    case RectangleOverlay rectangle:
                        window.DispRectangle1(rectangle.Row1, rectangle.Column1, rectangle.Row2, rectangle.Column2);
                        break;
                    case TextOverlay text:
                        window.SetTposition((int)text.Row, (int)text.Column);
                        window.WriteString(text.Text);
                        break;
                }
            }
        }
        catch (Exception ex) { _log.Error("HALCON 图像显示失败。", ex); }
    }

    private void Device_StatusChanged(object? sender, DeviceStatus status) => _ = Dispatcher.InvokeAsync(RefreshUi);
    private void Coordinator_RunningChanged(object? sender, bool running) => _ = Dispatcher.InvokeAsync(RefreshUi);

    private void RefreshUi()
    {
        var cameraConnected = _coordinator.Camera.Status is DeviceStatus.Connected or DeviceStatus.Acquiring;
        var plcConnected = _coordinator.Plc.Status == DeviceStatus.Connected;
        CameraStatusText.Text = "相机：" + StatusName(_coordinator.Camera.Status);
        PlcStatusText.Text = "PLC：" + StatusName(_coordinator.Plc.Status);
        CameraStatusText.Foreground = cameraConnected ? Brushes.Green : _coordinator.Camera.Status == DeviceStatus.Faulted ? Brushes.Red : Brushes.DarkOrange;
        PlcStatusText.Foreground = plcConnected ? Brushes.Green : _coordinator.Plc.Status == DeviceStatus.Faulted ? Brushes.Red : Brushes.DarkOrange;
        ConnectCameraButton.IsEnabled = !cameraConnected;
        DisconnectCameraButton.IsEnabled = cameraConnected;
        ConnectPlcButton.IsEnabled = !plcConnected;
        DisconnectPlcButton.IsEnabled = plcConnected;
        StartButton.IsEnabled = cameraConnected && plcConnected && !_coordinator.IsRunning;
        StopButton.IsEnabled = _coordinator.IsRunning;
        SimulateTriggerButton.IsEnabled = plcConnected && _coordinator.IsRunning;
        RefreshTemplateStatus();
    }

    private void RefreshTemplateStatus() =>
        TemplateStatusText.Text = _coordinator.Vision.IsTemplateLoaded
            ? $"模板：已加载 {Path.GetFileName(_coordinator.Vision.TemplatePath)}"
            : _options.EffectiveVisionMode == VisionMode.Halcon ? "模板：未加载" : "模板：模拟视觉";

    private void EnsureTemplateReady()
    {
        if (_options.EffectiveVisionMode == VisionMode.Halcon && !_coordinator.Vision.IsTemplateLoaded)
            throw new InvalidOperationException("尚未加载 HALCON 模板。请在“维护工具”中制作或加载模板。");
    }

    private int ReadProductNumber() =>
        int.TryParse(ProductNumberBox.Text, out var product) && product is >= 0 and <= ushort.MaxValue
            ? product
            : throw new FormatException("产品编号必须是 0 到 65535 之间的整数。");

    private void ResultGrid_LoadingRow(object sender, DataGridRowEventArgs e)
    {
        if (e.Row.Item is InspectionItem item)
            e.Row.Background = item.IsOk ? Brushes.White : new SolidColorBrush(Color.FromRgb(255, 230, 230));
    }

    private void Log_EntryWritten(object? sender, LogEntry entry) => _ = Dispatcher.InvokeAsync(() =>
    {
        LogBox.AppendText(entry + Environment.NewLine);
        LogBox.ScrollToEnd();
    });

    private async Task UiAsync(Func<Task> action, string title)
    {
        try { await action(); }
        catch (Exception ex)
        {
            _log.Error(title, ex);
            ShowError(title, ex);
        }
        finally { RefreshUi(); }
    }

    private void ShowError(string title, Exception exception) =>
        MessageBox.Show(this, exception.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    private static double ParseDouble(string text, string name) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        || double.TryParse(text, out value)
            ? value
            : throw new FormatException($"{name}不是有效数字。");

    private static string StatusName(DeviceStatus status) => status switch
    {
        DeviceStatus.Disconnected => "未连接",
        DeviceStatus.Connecting => "连接中",
        DeviceStatus.Connected => "已连接",
        DeviceStatus.Acquiring => "已连接 / 采集中",
        DeviceStatus.Reconnecting => "重连中",
        DeviceStatus.Faulted => "故障",
        _ => status.ToString()
    };

    private static string ModeName(object mode) => mode.ToString()! switch
    {
        "Hik" => "海康真机",
        "Halcon" => "HALCON",
        "S7" => "S7-1500",
        "Simulation" => "软件模拟",
        var value => value
    };

    private static string ToHalconColor(string color) => color.ToUpperInvariant() switch
    {
        "#00FF66" => "green",
        "#33A1FF" => "cyan",
        "#FFD54F" => "yellow",
        "#FF3B30" => "red",
        "#FFFFFF" => "white",
        _ => "green"
    };

    private async void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closing) return;
        e.Cancel = true;
        _closing = true;
        try
        {
            await _coordinator.StopAsync();
            await _coordinator.Camera.DisconnectAsync();
            await _coordinator.Plc.DisconnectAsync();
        }
        catch (Exception ex) { _log.Error("关闭设备时出现异常。", ex); }
        Close();
    }
}
