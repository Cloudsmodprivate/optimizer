using System.Windows.Threading;
using CloudModz.App.Mvvm;
using CloudModz.App.Services;
using CloudModz.Gaming.GameMode;
using CloudModz.Gaming.Monitoring;

namespace CloudModz.App.ViewModels;

public sealed class GamingViewModel : ObservableObject
{
    private readonly IGameModeService _gameMode;
    private readonly OverlayController _overlay;
    private readonly SystemLoadSampler _sampler = new();
    private readonly GpuUsageReader _gpuReader = new();
    private readonly DispatcherTimer _timer;

    private bool _isActive;
    private bool _isBusy;
    private bool _isOverlayVisible;
    private string _status = "El Modo Juego aplica solo los ajustes de juego compatibles con este equipo y los deshace al desactivarlo.";
    private string _cpuText = "—";
    private string _memoryText = "—";
    private string _gpuText = "—";
    private double _cpuValue;
    private double _memoryValue;
    private double _gpuValue;

    public GamingViewModel(IGameModeService gameMode, OverlayController overlay)
    {
        _gameMode = gameMode;
        _overlay = overlay;

        ToggleModeCommand = new AsyncRelayCommand(ToggleModeAsync, () => !IsBusy);
        ToggleOverlayCommand = new RelayCommand(ToggleOverlay);

        _overlay.VisibilityChanged += (_, _) => IsOverlayVisible = _overlay.IsVisible;
        _isOverlayVisible = _overlay.IsVisible;
        _isActive = _gameMode.IsActive;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1500)
        };
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public AsyncRelayCommand ToggleModeCommand { get; }
    public RelayCommand ToggleOverlayCommand { get; }

    public bool IsActive
    {
        get => _isActive;
        private set
        {
            if (!Set(ref _isActive, value)) return;
            OnPropertyChanged(nameof(ModeButtonText));
            OnPropertyChanged(nameof(ModeStateText));
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value)) ToggleModeCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsOverlayVisible
    {
        get => _isOverlayVisible;
        private set
        {
            if (!Set(ref _isOverlayVisible, value)) return;
            OnPropertyChanged(nameof(OverlayButtonText));
        }
    }

    public string ModeButtonText => IsActive ? "Desactivar modo juego" : "Activar modo juego";

    public string ModeStateText => IsActive ? "ACTIVO" : "INACTIVO";

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public string OverlayButtonText => IsOverlayVisible ? "Ocultar overlay (Ctrl+Shift+F)" : "Mostrar overlay (Ctrl+Shift+F)";

    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string MemoryText { get => _memoryText; private set => Set(ref _memoryText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public double CpuValue { get => _cpuValue; private set => Set(ref _cpuValue, value); }
    public double MemoryValue { get => _memoryValue; private set => Set(ref _memoryValue, value); }
    public double GpuValue { get => _gpuValue; private set => Set(ref _gpuValue, value); }

    public void Start()
    {
        if (_timer.IsEnabled) return;
        _ = PrimeAsync();
    }

    private async Task PrimeAsync()
    {
        _sampler.Sample(0);
        await Task.Delay(400);
        await RefreshAsync();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private async Task ToggleModeAsync()
    {
        IsBusy = true;

        try
        {
            if (IsActive)
            {
                Status = "Deshaciendo los ajustes de juego…";
                var revert = await _gameMode.DeactivateAsync(CancellationToken.None);
                Status = revert.Message;
            }
            else
            {
                Status = "Aplicando los ajustes de juego…";
                var report = await _gameMode.ActivateAsync(CancellationToken.None);
                Status = report.Message;
            }

            IsActive = _gameMode.IsActive;
        }
        catch (Exception ex)
        {
            Status = "No se pudo cambiar el Modo Juego: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ToggleOverlay() => _overlay.Toggle();

    private async Task RefreshAsync()
    {
        try
        {
            var gpu = await _gpuReader.ReadAsync(CancellationToken.None);
            var sample = _sampler.Sample(gpu);

            CpuValue = sample.CpuPercent;
            CpuText = $"{sample.CpuPercent:0} %";
            MemoryValue = sample.MemoryPercent;
            MemoryText = $"{sample.MemoryPercent:0} % · {sample.AvailableBytes / 1024.0 / 1024.0 / 1024.0:0.0} GB libres";
            GpuValue = sample.GpuPercent;
            GpuText = $"{sample.GpuPercent:0} %";
        }
        catch
        {
            // Sin datos no se inventan cifras: se mantiene el último valor válido.
        }
    }
}
