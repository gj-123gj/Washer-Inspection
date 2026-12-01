using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WasherInspectionCodex.Application;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.UI;

public partial class HistoryWindow : Window
{
    private readonly DetectionCoordinator _coordinator;

    public HistoryWindow(DetectionCoordinator coordinator)
    {
        InitializeComponent();
        _coordinator = coordinator;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await QueryAsync();
    private async void Query_Click(object sender, RoutedEventArgs e) => await QueryAsync();

    private async Task QueryAsync()
    {
        try
        {
            var product = int.TryParse(ProductBox.Text, out var number) ? number : (int?)null;
            var verdict = (VerdictBox.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
            {
                "OK" => InspectionVerdict.Ok,
                "NG" => InspectionVerdict.Ng,
                "异常" => InspectionVerdict.Error,
                _ => (InspectionVerdict?)null
            };
            var query = new InspectionQuery(ProductNumber: product, Verdict: verdict);
            HistoryGrid.ItemsSource = await _coordinator.QueryAsync(query);
            var statistics = await _coordinator.GetStatisticsAsync(query);
            StatisticsText.Text = $"总数：{statistics.Total}    OK：{statistics.Ok}    NG：{statistics.Ng}    异常：{statistics.Error}    良品率：{statistics.YieldRate:F2}%";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "查询失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void HistoryGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (HistoryGrid.SelectedItem is InspectionRecord record && File.Exists(record.ImagePath))
            Process.Start(new ProcessStartInfo(record.ImagePath) { UseShellExecute = true });
    }
}
