using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CloudModz.App.Services;
using CloudModz.App.ViewModels;
using CloudModz.App.Views;
using CloudModz.Infrastructure.Licensing;
using CloudModz.Update.Policy;
using LicenseServerOptions = CloudModz.Licensing.LicenseServerOptions;
using Microsoft.Extensions.DependencyInjection;

namespace CloudModz.App.Diagnostics;

/// <summary>
/// Renderiza la ventana completa y cada sección fuera de pantalla y guarda un PNG.
/// Sirve como prueba de que la interfaz se construye y pinta con datos reales,
/// sin abrir ventanas ni tocar el escritorio.
/// Uso: CloudModzOptimizer.exe --render &lt;carpeta&gt;
/// </summary>
public static class UiSnapshot
{
    private const int Width = 1380;
    private const int Height = 860;

    public static async Task RunAsync(IServiceProvider services, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);

        var main = services.GetRequiredService<MainViewModel>();
        await main.InitializeAsync();

        var window = new MainWindow(services.GetRequiredService<OverlayController>());
        if (window.Content is not FrameworkElement shell) return;
        window.Content = null;
        shell.DataContext = main;

        var routes = new (int Index, string File)[]
        {
            (0, "dashboard.png"),
            (1, "optimizacion-rapida.png"),
            (2, "optimizar.png"),
            (3, "recomendaciones.png"),
            (4, "perfiles.png"),
            (5, "modo-juego.png"),
            (6, "red.png"),
            (7, "windows.png"),
            (8, "pruebas.png"),
            (9, "refrigeracion.png"),
            (10, "hardware.png"),
            (11, "diagnostico.png"),
            (12, "historial.png"),
            (13, "restauracion.png"),
            (14, "recuperacion.png"),
            (15, "limpieza.png"),
            (16, "ajustes.png"),
            (17, "actualizador.png")
        };

        foreach (var (index, file) in routes)
        {
            main.SelectedIndex = index;
            await Task.Delay(1700);
            Save(shell, Path.Combine(outputDirectory, file));
        }

        var loginAuth = new AuthenticationService(
            Path.Combine(Path.GetTempPath(), "cloudmodz-render-" + Guid.NewGuid().ToString("N"), "accounts.json"));
        var loginGateway = new ServerAwareLicensingGateway(
            new LicensingClient(loginAuth, null, LicenseServerOptions.Default, new PolicyStore(), new SessionTokenStore(), "render"), loginAuth);
        var loginWindow = new LoginWindow(loginGateway);
        if (loginWindow.Content is FrameworkElement loginShell)
        {
            loginWindow.Content = null;
            loginShell.DataContext = loginWindow.ViewModel;
            SaveElement(loginShell, Path.Combine(outputDirectory, "acceso.png"), 1000, 700, null);
        }

        var overlay = services.GetRequiredService<OverlayViewModel>();
        overlay.Start();
        var overlayWindow = new OverlayWindow { DataContext = overlay };
        if (overlayWindow.Content is FrameworkElement overlayContent)
        {
            overlayWindow.Content = null;
            overlayContent.DataContext = overlay;
            await Task.Delay(1500);
            SaveElement(overlayContent, Path.Combine(outputDirectory, "overlay.png"), 326, 216, Brushes.Black);
        }

        overlay.Stop();
    }

    private static void Save(FrameworkElement view, string path) => SaveElement(view, path, Width, Height, null);

    private static void SaveElement(FrameworkElement view, string path, int width, int height, Brush? background)
    {
        background ??= Application.Current.TryFindResource("BgBase") as Brush ?? Brushes.Black;
        var host = new Border
        {
            Background = background,
            Child = view,
            Width = width,
            Height = height
        };

        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        host.Child = null;
    }
}