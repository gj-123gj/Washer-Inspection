using System.Globalization;
using System.Windows.Data;

namespace WasherInspectionCodex.UI;

public sealed class BooleanJudgeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? "√ OK" : "× NG";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
