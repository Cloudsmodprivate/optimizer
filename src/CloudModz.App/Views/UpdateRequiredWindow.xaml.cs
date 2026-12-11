using System.Windows;

namespace CloudModz.App.Views;

/// <summary>Qué decide el usuario en el diálogo de actualización obligatoria.</summary>
public enum UpdateRequiredChoice
{
    UpdateNow,
    Exit
}

/// <summary>
/// Diálogo modal bloqueante cuando el servidor marca <c>updateRequired</c> o <c>VERSION_BLOCKED</c>.
/// Solo tiene dos salidas: actualizar ahora o salir. No hay "seguir sin actualizar" ni cierre con Esc.
/// </summary>
public partial class UpdateRequiredWindow : Window
{
    public UpdateRequiredWindow()
    {
        InitializeComponent();
    }

    public UpdateRequiredChoice Choice { get; private set; } = UpdateRequiredChoice.Exit;

    public static UpdateRequiredChoice Show(string message, string installedVersion, string? availableVersion)
    {
        var window = new UpdateRequiredWindow();
        window.DetailTitle.Text = "El servidor ha bloqueado esta versión";
        window.DetailText.Text = string.IsNullOrWhiteSpace(message)
            ? "La versión instalada ya no se acepta. Instala la versión más reciente para continuar."
            : message;
        window.VersionsText.Text = "Instalada: " + installedVersion +
                                    (string.IsNullOrWhiteSpace(availableVersion) ? string.Empty : "   ·   Requerida: " + availableVersion);

        window.ShowDialog();
        return window.Choice;
    }

    private void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        Choice = UpdateRequiredChoice.UpdateNow;
        DialogResult = true;
        Close();
    }

    private void OnExitClick(object sender, RoutedEventArgs e)
    {
        Choice = UpdateRequiredChoice.Exit;
        DialogResult = false;
        Close();
    }
}
