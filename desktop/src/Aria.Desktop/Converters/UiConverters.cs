using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Aria.Desktop.ViewModels;

namespace Aria.Desktop.Converters;

public sealed class ScreenEqualsVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is AppScreen screen && parameter is string target &&
            Enum.TryParse<AppScreen>(target, true, out var parsed))
        {
            return screen == parsed ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StringEqualsVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ActiveNavBgConverter : IValueConverter
{
    private static readonly SolidColorBrush ActiveBrush = new((Color)ColorConverter.ConvertFromString("#0B9A3E"));
    private static readonly SolidColorBrush InactiveBrush = Brushes.Transparent;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? ActiveBrush
            : InactiveBrush;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ActiveNavFgConverter : IValueConverter
{
    private static readonly SolidColorBrush ActiveFg = Brushes.White;
    private static readonly SolidColorBrush InactiveFg = new((Color)ColorConverter.ConvertFromString("#66726C"));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? ActiveFg
            : InactiveFg;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ActiveMintBgConverter : IValueConverter
{
    private static readonly SolidColorBrush ActiveMint = new((Color)ColorConverter.ConvertFromString("#DDF3E4"));
    private static readonly SolidColorBrush InactiveBg = Brushes.Transparent;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? ActiveMint
            : InactiveBg;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class RialToTomanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is long rial ? $"{(rial / 10):#,0} تومان" : "0 تومان";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
