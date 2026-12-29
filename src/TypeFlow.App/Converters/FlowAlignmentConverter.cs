using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace TypeFlow.App.Converters;

/// <summary>
/// Maps logical Start/End to HorizontalAlignment. WPF mirrors Left/Right under RTL itself, so the
/// logical Start is always Left and End is always Right in local coordinates.
/// </summary>
public sealed class FlowAlignmentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool start = string.Equals(parameter?.ToString(), "Start", StringComparison.OrdinalIgnoreCase);
        return start ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
