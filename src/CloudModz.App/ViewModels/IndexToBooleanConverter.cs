using System.Globalization;
using System.Windows.Data;

namespace CloudModz.App.ViewModels;

/// <summary>
/// Enlaza un índice de navegación con el estado de un RadioButton mediante el parámetro.
/// </summary>
public sealed class IndexToBooleanConverter : IValueConverter
{
    public static readonly IndexToBooleanConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int index && parameter is string text && int.TryParse(text, out var target) && index == target;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true && parameter is string text && int.TryParse(text, out var target)
            ? target
            : Binding.DoNothing;
}
