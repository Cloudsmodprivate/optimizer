using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Threading;
using CloudModz.App.Mvvm;
using CloudModz.App.Services;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

/// <summary>Tarjeta de un hilo lógico del procesador con su uso más reciente.</summary>
public sealed class CpuCoreItem : ObservableObject
{
    private static readonly Color LowColor = Color.FromRgb(10, 20, 34);
    private static readonly Color HighColor = Color.FromRgb(27, 92, 184);
    private static readonly Brush[] Palette = BuildPalette();

    private double _usage;

    public CpuCoreItem(int index)
    {
        Index = index;
        Label = $"Núcleo {index + 1}";
    }

    public int Index { get; }
    public string Label { get; }
    public double Usage
    {
        get => _usage;
        set
        {
            if (!Set(ref _usage, Math.Clamp(value, 0, 100))) return;
            OnPropertyChanged(nameof(UsageText));
            OnPropertyChanged(nameof(TileBrush));
        }
    }

    public string UsageText => string.Format(CultureInfo.CurrentCulture, "{0:0} %", Usage);
    public Brush TileBrush => Palette[(int)Math.Round(Usage / 10d)];

    private static Brush[] BuildPalette()
    {
        var brushes = new Brush[11];
        for (var index = 0; index <= 10; index++)
        {
            var ratio = index / 10d;
            var color = Color.FromRgb(
                (byte)Math.Round(LowColor.R + (HighColor.R - LowColor.R) * ratio),
                (byte)Math.Round(LowColor.G + (HighColor.G - LowColor.G) * ratio),
                (byte)Math.Round(LowColor.B + (HighColor.B - LowColor.B) * ratio));
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            brushes[index] = brush;
        }

        return brushes;
    }
}

/// <summary>
/// Monitor real del procesador: uso por hilo lógico, temperatura, frecuencia actual y plan de energía.
/// Solo se muestrea mientras la sección está visible.
/// </summary>
public sealed class CpuMonitorViewModel : ObservableObject
{
    private readonly CpuMonitorService _service;
    private readonly ILogger<CpuMonitorViewModel> _logger;
    private readonly DispatcherTimer _timer;
    private bool _sampling;
    private bool _busy;
    private string _cpuName = "Leyendo procesador…";
    private string _cpuDetail = "Consultando hardware";
    private string _maxClockText = "—";
    private string _overallText = "—";
    private double _overallValue;
    private string _temperatureText = "—";
    private string _temperatureDetail = "Sin lectura";
    private string _clockText = "—";
    private string _clockDetail = "Frecuencia actual";
    private string _powerPlanName = "—";
    private string _powerPlanDetail = "Plan activo de Windows";
    private string _status = "Leyendo contadores del procesador…";
    private bool _hasPerCore = true;
    private bool _isRunning;

    public CpuMonitorViewModel(CpuMonitorService service, ILogger<CpuMonitorViewModel> logger)
    {
        _service = service;
        _logger = logger;

        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        OpenPowerSettingsCommand = new RelayCommand(OpenPowerSettings);
        GoToOptimizationCommand = new RelayCommand(() => Navigate?.Invoke(1));

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public ObservableCollection<CpuCoreItem> Cores { get; } = [];

    /// <summary>Permite abrir la optimización rápida sin acoplar el view model a la ventana principal.</summary>
    public Action<int>? Navigate { get; set; }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand OpenPowerSettingsCommand { get; }
    public RelayCommand GoToOptimizationCommand { get; }

    public string CpuName { get => _cpuName; private set => Set(ref _cpuName, value); }
    public string CpuDetail { get => _cpuDetail; private set => Set(ref _cpuDetail, value); }
    public string MaxClockText { get => _maxClockText; private set => Set(ref _maxClockText, value); }
    public string OverallText { get => _overallText; private set => Set(ref _overallText, value); }
    public double OverallValue { get => _overallValue; private set => Set(ref _overallValue, value); }
    public string TemperatureText { get => _temperatureText; private set => Set(ref _temperatureText, value); }
    public string TemperatureDetail { get => _temperatureDetail; private set => Set(ref _temperatureDetail, value); }
    public string ClockText { get => _clockText; private set => Set(ref _clockText, value); }
    public string ClockDetail { get => _clockDetail; private set => Set(ref _clockDetail, value); }
    public string PowerPlanName { get => _powerPlanName; private set => Set(ref _powerPlanName, value); }
    public string PowerPlanDetail { get => _powerPlanDetail; private set => Set(ref _powerPlanDetail, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }

    public bool HasPerCore
    {
        get => _hasPerCore;
        private set
        {
            if (!Set(ref _hasPerCore, value)) return;
            OnPropertyChanged(nameof(NoPerCoreMessage));
        }
    }

    public bool HasNoPerCore => !HasPerCore;
    public string NoPerCoreMessage =>
        "Windows no expone los contadores por núcleo en este equipo. Se muestra la media global del procesador.";

    public bool IsBusy
    {
        get => _busy;
        private set => Set(ref _busy, value);
    }

    public void Start()
    {
        if (_isRunning) return;
        _isRunning = true;
        _timer.Start();
        _ = RefreshAsync();
    }

    public void Stop()
    {
        _isRunning = false;
        _timer.Stop();
    }

    public async Task RefreshAsync()
    {
        if (_sampling) return;
        _sampling = true;
        IsBusy = true;
        try
        {
            var snapshot = await _service.SampleAsync(CancellationToken.None);
            Apply(snapshot);
            Status = $"Actualizado a las {DateTime.Now:HH:mm:ss} · contadores reales de Windows";
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No se pudo muestrear el procesador.");
            Status = "No se pudo leer el procesador en este momento.";
        }
        finally
        {
            IsBusy = false;
            _sampling = false;
        }
    }

    private void Apply(CpuMonitorSnapshot snapshot)
    {
        CpuName = snapshot.Hardware.Model;

        var cores = snapshot.Hardware.PhysicalCores;
        var threads = snapshot.Hardware.LogicalThreads ?? (snapshot.CoreUsage.Count > 0 ? snapshot.CoreUsage.Count : null);
        CpuDetail = cores.HasValue && threads.HasValue
            ? $"{cores} núcleos · {threads} hilos lógicos"
            : threads.HasValue
                ? $"{threads} hilos lógicos"
                : "Núcleos no reportados por el sistema";

        if (snapshot.Hardware.MaxClockMhz is { } maxClock && maxClock > 0)
            MaxClockText = $"{maxClock / 1000d:0.00} GHz máx.";

        if (snapshot.OverallPercent is { } overall)
        {
            OverallValue = Math.Clamp(overall, 0, 100);
            OverallText = string.Format(CultureInfo.CurrentCulture, "{0:0} %", overall);
        }
        else
        {
            OverallValue = 0;
            OverallText = "N/D";
        }

        if (snapshot.TemperatureCelsius is { } temperature)
        {
            TemperatureText = string.Format(CultureInfo.CurrentCulture, "{0:0.0} °C", temperature);
            TemperatureDetail = string.IsNullOrWhiteSpace(snapshot.TemperatureZone)
                ? "Sensor del sistema"
                : snapshot.TemperatureZone!;
        }
        else
        {
            TemperatureText = "N/D";
            TemperatureDetail = "Sin sensor de temperatura expuesto";
        }

        if (snapshot.CurrentClockMhz is { } current && current > 0)
        {
            ClockText = $"{current / 1000d:0.00} GHz";
            ClockDetail = "Frecuencia actual";
        }
        else if (snapshot.Hardware.MaxClockMhz is { } maximum && maximum > 0)
        {
            ClockText = $"{maximum / 1000d:0.00} GHz";
            ClockDetail = "Frecuencia máxima";
        }
        else
        {
            ClockText = "N/D";
            ClockDetail = "Frecuencia no reportada";
        }

        PowerPlanName = string.IsNullOrWhiteSpace(snapshot.PowerPlanName) ? "No disponible" : snapshot.PowerPlanName;
        PowerPlanDetail = string.IsNullOrWhiteSpace(snapshot.PowerPlanGuid) ? "Plan activo de Windows" : snapshot.PowerPlanGuid;

        Cores.Clear();
        foreach (var reading in snapshot.CoreUsage)
        {
            Cores.Add(new CpuCoreItem(reading.Index) { Usage = reading.UsagePercent });
        }

        HasPerCore = Cores.Count > 0;
    }

    private void OpenPowerSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:powersleep") { UseShellExecute = true });
            Status = "Se abrieron las opciones de energía de Windows.";
        }
        catch (Exception ex)
        {
            Status = $"Windows no pudo abrir las opciones de energía: {ex.Message}";
        }
    }
}
