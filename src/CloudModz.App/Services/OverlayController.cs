using CloudModz.App.ViewModels;
using CloudModz.App.Views;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.Services;

/// <summary>
/// Mantiene una única instancia del overlay del Modo Juego y su visibilidad.
/// </summary>
public sealed class OverlayController
{
    private readonly OverlayViewModel _viewModel;
    private readonly ILogger<OverlayController> _logger;
    private OverlayWindow? _window;

    public OverlayController(OverlayViewModel viewModel, ILogger<OverlayController> logger)
    {
        _viewModel = viewModel;
        _logger = logger;
    }

    public bool IsVisible => _window is { IsVisible: true };

    public event EventHandler? VisibilityChanged;

    public void Toggle()
    {
        if (IsVisible) Hide();
        else Show();
    }

    public void Show()
    {
        _window ??= new OverlayWindow { DataContext = _viewModel };
        _viewModel.Start();
        _window.Show();
        _logger.LogInformation("Overlay del Modo Juego visible.");
        VisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Hide()
    {
        _viewModel.Stop();
        _window?.Hide();
        VisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Close()
    {
        _viewModel.Stop();
        _window?.Close();
        _window = null;
    }
}
