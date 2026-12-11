using System.Windows;
using System.Windows.Media;

namespace CloudModz.App.Views;

public sealed record ConfirmationItem(string Name, string Description, string RiskLabel, string RiskKey, bool RequiresRestart);

public readonly record struct ConfirmationResult(bool Confirmed, bool Skip);

/// <summary>
/// Diálogo de confirmación previo a cualquier cambio. Muestra el lote completo,
/// los riesgos y los reinicios que harán falta. Nunca aplica nada por sí solo.
/// </summary>
public partial class ConfirmationWindow : Window
{
    public ConfirmationWindow()
    {
        InitializeComponent();
    }

    public IReadOnlyList<ConfirmationItem> Items { get; private set; } = [];
    public bool HighRisk { get; private set; }
    public bool SkipRequested => SkipCheck.IsChecked == true;

    public static ConfirmationResult Show(Window? owner, string headline, IReadOnlyList<ConfirmationItem> items,
        string detail, bool highRisk, bool allowSkip, bool skipDefault)
    {
        var window = new ConfirmationWindow
        {
            Owner = owner is { IsVisible: true } ? owner : null,
            WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };

        window.Items = items;
        window.HighRisk = highRisk;
        window.HeadlineText.Text = headline;
        window.DetailText.Text = detail;
        window.ItemsList.ItemsSource = items;
        window.SkipCheck.IsEnabled = allowSkip;
        window.SkipCheck.IsChecked = allowSkip && skipDefault;
        window.SkipCheck.Visibility = allowSkip ? Visibility.Visible : Visibility.Collapsed;
        window.ItemsList.BorderBrush = Brushes.Transparent;

        var confirmed = window.ShowDialog() == true;
        return new ConfirmationResult(confirmed, window.SkipRequested);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
