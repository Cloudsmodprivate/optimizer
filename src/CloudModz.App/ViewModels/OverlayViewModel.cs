using System.Windows.Threading;
using CloudModz.App.Mvvm;
using CloudModz.Gaming.GameMode;
using CloudModz.Gaming.Monitoring;

namespace CloudModz.App.ViewModels;

public sealed class OverlayViewModel : ObservableObject
{
    private readonly IGameModeService _gameMode;
    private readonly SystemLoadSampler _sampler = new();
    private readonly GpuUsageReader _gpuReader = new();
    private readonly DispatcherTimer _timer;
    private readonly DateTimeOffset _started = DateTimeOffset.Now;

    private string _cpuText = "—";
    private string _memoryText = "—";
    private string _gpuText = "—";
    private string _sessionText = "00:00";
    private double _cpuValue;
    private double _memoryValue;
    private double _gpuValue;

    public OverlayViewModel(IGameModeService gameMode)
    {
        _gameMode = gameMode;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string MemoryText { get => _memoryText; private set => Set(ref _memoryText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public string SessionText { get => _sessionText; private set => Set(ref _sessionText, value); }
    public double CpuValue { get => _cpuValue; private set => Set(ref _cpuValue, value); }
    public double MemoryValue { get => _memoryValue; private set => Set(ref _memoryValue, value); }
    public double GpuValue { get => _gpuValue; private set => Set(ref _gpuValue, value); }

    public string ModeText => _gameMode.IsActive ? "MODO JUEGO ACTIVO" : "MODO JUEGO INACTIVO";

    public void Start()
    {
        if (_timer.IsEnabled) return;
        _ = PrimeAsync();
    }

    private async Task PrimeAsync()
    {
        // La primera lectura de CPU solo sirve de referencia; con dos lecturas
        // separadas la cifra que se muestra ya es real.
        _sampler.Sample(0);
        await Task.Delay(400);
        await RefreshAsync();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private async Task RefreshAsync()
    {
        try
        {
            var gpu = await _gpuReader.ReadAsync(CancellationToken.None);
            var sample = _sampler.Sample(gpu);

            CpuValue = sample.CpuPercent;
            CpuText = $"{sample.CpuPercent:0}%";
            MemoryValue = sample.MemoryPercent;
            MemoryText = $"{sample.MemoryPercent:0}%";
            GpuValue = sample.GpuPercent;
            GpuText = $"{sample.GpuPercent:0}%";

            var elapsed = DateTimeOffset.Now - _started;
            SessionText = $"{elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
            OnPropertyChanged(nameof(ModeText));
        }
        catch
        {
            // Se conserva la última lectura válida.
        }
    }
}
