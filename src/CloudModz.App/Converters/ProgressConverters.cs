using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CloudModz.App.Converters;

/// <summary>Muestra un elemento cuando el valor coincide con el parámetro precedido de "!".</summary>
public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = parameter as string ?? string.Empty;
        var invert = text.StartsWith('!');
        if (invert) text = text[1..];

        var matches = string.Equals(value?.ToString(), text, StringComparison.OrdinalIgnoreCase);
        return matches != invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>Convierte un porcentaje 0-100 en ancho de relleno dentro del ancho disponible.</summary>
public sealed class PercentToWidthConverter : IMultiValueConverter
{
    /// <summary>Instancia compartida para usarla desde XAML con <c>x:Static</c>.</summary>
    public static PercentToWidthConverter Instance { get; } = new();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not double total) return 0d;
        var percent = values[1] is double value ? value : 0;
        return Math.Max(0, Math.Min(1, percent / 100d)) * Math.Max(0, total);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Cuenta si hay algo seleccionado con el mismo tipo que el parámetro (null → nada).</summary>
public sealed class NullToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
