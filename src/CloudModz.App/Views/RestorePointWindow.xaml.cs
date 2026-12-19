using System.Windows;
using System.Windows.Controls;

namespace CloudModz.App.Views;

/// <summary>Diálogo modal para nombrar un punto de restauración real de Windows.</summary>
public partial class RestorePointWindow : Window
{
    public RestorePointWindow(string suggestedName)
    {
        InitializeComponent();
        NameBox.Text = suggestedName;
        UpdateState();
    }

    public string? ResultDescription { get; private set; }

    /// <summary>Devuelve el nombre confirmado o null si el usuario cancela.</summary>
    public static string? Show(Window? owner, string suggestedName)
    {
        var window = new RestorePointWindow(suggestedName);
        if (owner is { IsLoaded: true }) window.Owner = owner;
        return window.ShowDialog() == true ? window.ResultDescription : null;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (ErrorText is not null) ErrorText.Visibility = Visibility.Collapsed;
        UpdateState();
    }

    private void UpdateState()
    {
        if (CreateButton is null) return;
        CreateButton.IsEnabled = !string.IsNullOrWhiteSpace(NameBox?.Text);
    }

    private void OnCreateClick(object sender, RoutedEventArgs e)
    {
        var name = (NameBox.Text ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            ErrorText.Text = "Escribe un nombre para el punto de restauración.";
            ErrorText.Visibility = Visibility.Visible;
            NameBox.Focus();
            return;
        }

        if (name.Length > 250)
        {
            ErrorText.Text = "El nombre no puede superar 250 caracteres.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        ResultDescription = name;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
