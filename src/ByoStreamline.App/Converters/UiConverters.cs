using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ByoStreamline.Core.Models;

namespace ByoStreamline.App.Converters;

public sealed class BooleanToVisibilityConverterEx : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b ? !b : true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b ? !b : Binding.DoNothing;
}

public sealed class StringNotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && !string.IsNullOrWhiteSpace(s) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class DllStateToBackgroundBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush ValidBrush = Freeze(Color.FromArgb(40, 34, 197, 94));
    private static readonly SolidColorBrush InvalidBrush = Freeze(Color.FromArgb(45, 239, 68, 68));
    private static readonly SolidColorBrush MissingBrush = Freeze(Color.FromArgb(30, 148, 163, 184));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        InstalledDllState.InstalledValid => ValidBrush,
        InstalledDllState.InstalledInvalid => InvalidBrush,
        _ => MissingBrush,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

public sealed class DllStateToForegroundBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush ValidBrush = Freeze(Color.FromRgb(22, 163, 74));
    private static readonly SolidColorBrush InvalidBrush = Freeze(Color.FromRgb(220, 38, 38));
    private static readonly SolidColorBrush MissingBrush = Freeze(Color.FromRgb(115, 115, 115));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        InstalledDllState.InstalledValid => ValidBrush,
        InstalledDllState.InstalledInvalid => InvalidBrush,
        _ => MissingBrush,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

public sealed class ReadinessToBackgroundBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush ReadyBrush = Freeze(Color.FromArgb(38, 34, 197, 94));
    private static readonly SolidColorBrush IncompleteBrush = Freeze(Color.FromArgb(26, 148, 163, 184));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? ReadyBrush : IncompleteBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

public sealed class ReadinessToForegroundBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush ReadyBrush = Freeze(Color.FromRgb(22, 163, 74));
    private static readonly SolidColorBrush IncompleteBrush = Freeze(Color.FromRgb(120, 120, 120));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? ReadyBrush : IncompleteBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
