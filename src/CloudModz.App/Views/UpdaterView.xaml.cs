using System.Windows;
using System.Windows.Controls;
using CloudModz.App.ViewModels;

namespace CloudModz.App.Views;

public partial class UpdaterView : UserControl
{
    public UpdaterView() => InitializeComponent();

    /// <summary>
    /// La primera vez que se muestra la sección se comprueban VERIFY y la última versión de forma
    /// automática; después se respeta lo que haya hecho el usuario.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (DataContext is UpdaterViewModel viewModel) _ = viewModel.InitializeAsync();
    }

    /// <summary>
    /// Garantiza que el panel queda visible aunque la animación no llegue a completarse (composición
    /// fuera de pantalla o animaciones desactivadas por el sistema).
    /// </summary>
    private void OnIntroCompleted(object? sender, EventArgs e)
    {
        Opacity = 1;
        if (RenderTransform is System.Windows.Media.TranslateTransform translate) translate.Y = 0;
    }
}
