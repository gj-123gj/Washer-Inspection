using System.Globalization;
using System.Windows;

namespace WasherInspectionCodex.UI;

public partial class CalibrationLengthWindow : Window
{
    public double KnownLengthMillimeters { get; private set; }

    public CalibrationLengthWindow()
    {
        InitializeComponent();
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(KnownLengthBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && !double.TryParse(KnownLengthBox.Text, out value))
        {
            MessageBox.Show(this, "请输入有效的毫米数值。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!double.IsFinite(value) || value <= 0)
        {
            MessageBox.Show(this, "已知长度必须大于 0 mm。", "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        KnownLengthMillimeters = value;
        DialogResult = true;
    }
}
