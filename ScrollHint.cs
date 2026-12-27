using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Checkpoint;

// Kaydırma çubuğu yerine ipucu: devamı olan kenar solar, ileride devam varsa ok görünür.
// Değerler: konum, kaydırılabilir uzunluk, alanın boyu, hesaplanan çubuk görünürlüğü.
public sealed class ScrollHintConverter : IMultiValueConverter
{
    public object? Convert(object[] v, Type targetType, object? parameter, CultureInfo culture)
    {
        var mode = parameter as string;
        var arrow = mode is "Down" or "Right";
        if (v.Length < 4 || v[0] is not double offset || v[1] is not double scrollable || v[2] is not double length
            || v[3] is not Visibility.Visible || length <= 0)
            return arrow ? Visibility.Collapsed : null;

        var after = offset < scrollable - 0.01;
        if (arrow) return after ? Visibility.Visible : Visibility.Collapsed;

        var before = offset > 0.01;
        var start = before ? Math.Min(32, length / 3) / length : 0;
        var end = after ? Math.Min(36, length / 4) / length : 0;
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = mode == "H" ? new Point(length, 0) : new Point(0, length)
        };
        brush.GradientStops.Add(new GradientStop(before ? Colors.Transparent : Colors.Black, 0));
        brush.GradientStops.Add(new GradientStop(Colors.Black, start));
        brush.GradientStops.Add(new GradientStop(Colors.Black, 1 - end));
        brush.GradientStops.Add(new GradientStop(after ? Color.FromArgb(115, 0, 0, 0) : Colors.Black, 1));
        brush.Freeze();
        return brush;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
