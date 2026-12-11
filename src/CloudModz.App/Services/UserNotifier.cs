using System.Windows;
using System.Windows.Threading;
using CloudModz.App.Views;

namespace CloudModz.App.Services;

/// <summary>
/// Punto único de notificación de la aplicación. Un <see cref="MessageBox"/> nativo rompe la
/// identidad oscura, así que todo pasa por <see cref="ConfirmationWindow"/> con un único botón.
/// </summary>
public static class UserNotifier
{
    public static void Success(string title, string detail) => Show(title, detail, "Success");

    public static void Warning(string title, string detail) => Show(title, detail, "Warning");

    public static void Error(string title, string detail) => Show(title, detail, "Danger");

    public static void Info(string title, string detail) => Show(title, detail, "AccentBright");

    /// <summary>Espera a que el bucle de interfaz esté libre antes de abrir una ventana modal.</summary>
    public static void Enqueue(string title, string detail, string tone = "TextSecondary")
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        dispatcher.InvokeAsync(() => Show(title, detail, tone), DispatcherPriority.ApplicationIdle);
    }

    public static void Show(string title, string detail, string tone)
    {
        var application = Application.Current;
        if (application is null) return;

        var owner = application.MainWindow;
        ConfirmationWindow.Show(owner,
            title,
            [new ConfirmationItem(title, FirstLine(detail), tone, tone, false)],
            detail,
            highRisk: false,
            allowSkip: false,
            skipDefault: false);
    }

    private static string FirstLine(string detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return string.Empty;
        var line = detail.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? detail;
        return line.Length > 180 ? line[..180] + "…" : line;
    }
}
