using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CloudModz.App.Mvvm;
using CloudModz.Core.Models;
using CloudModz.Hardware.Cooling;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

public sealed record TemperatureRow(string Zone, string Value, string Source, string State);
public sealed record FanRow(string Name, string Control, string Rpm, string Percent, string Note);
public sealed record CoolingProfileOption(CoolingProfile Profile, string Label, string Description);

public sealed class CurvePointViewModel : ObservableObject
{
    private int _temperatureC;
    private int _percent;

    public CurvePointViewModel(int temperatureC, int percent)
    {
        _temperatureC = temperatureC;
        _percent = percent;
    }

    public int TemperatureC
    {
        get => _temperatureC;
        set
        {
            var clamped = Math.Clamp(value, FanCurve.MinTemperatureC, FanCurve.MaxTemperatureC);
            if (Set(ref _temperatureC, clamped))
            {
                OnPropertyChanged(nameof(Label));
                OnPropertyChanged(nameof(X));
                OnPropertyChanged(nameof(Y));
            }
        }
    }

    public int Percent
    {
        get => _percent;
        set
        {
            var clamped = Math.Clamp(value, FanCurve.MinPercent, FanCurve.MaxPercent);
            if (Set(ref _percent, clamped))
            {
                OnPropertyChanged(nameof(Label));
                OnPropertyChanged(nameof(X));
                OnPropertyChanged(nameof(Y));
            }
        }
    }

    public string Label => $"{TemperatureC} °C · {Percent} %";

    public double X => CoolingViewModel.GraphX(TemperatureC) - 6;
    public double Y => CoolingViewModel.GraphY(Percent) - 6;
}

/// <summary>
/// Curva editable y monitor en vivo. La UI dibuja lo que el servicio ha detectado:
/// si un ventilador no expone control, se muestra como solo lectura y nunca se simula.
/// </summary>
public sealed class CoolingViewModel : ObservableObject, IDisposable
{
    public const double GraphWidth = 480;
    public const double GraphHeight = 200;

    private readonly CoolingService _cooling;
    private readonly ILogger<CoolingViewModel> _logger;
    private readonly DispatcherTimer _timer;
    private CoolingSnapshot? _snapshot;
    private CoolingProfile _selectedProfile;
    private string _status = "Leyendo sensores…";
    private string _capabilitySummary = "Detectando canales de refrigeración…";
    private string? _limitation;
    private bool _isBusy;
    private bool _canControl;
    private bool _isRunning;
    private bool _refreshInFlight;

    public CoolingViewModel(CoolingService cooling, ILogger<CoolingViewModel> logger)
    {
        _cooling = cooling;
        _logger = logger;
        _selectedProfile = cooling.SavedProfile;

        foreach (var point in cooling.SavedCurve.Points)
        {
            CurvePoints.Add(new CurvePointViewModel(point.TemperatureC, point.Percent));
        }

        CurvePoints.CollectionChanged += OnCurveChanged;
        RebuildPolyline();

        Profiles =
        [
            new(CoolingProfile.Silent, "SILENCIOSO", "Prioriza el ruido mínimo con límites térmicos seguros."),
            new(CoolingProfile.Normal, "NORMAL", "Equilibrio entre temperatura y acústica."),
            new(CoolingProfile.Performance, "RENDIMIENTO", "Más flujo de aire para cargas sostenidas."),
            new(CoolingProfile.Gaming, "GAMING", "Curva agresiva para sesiones largas de juego."),
            new(CoolingProfile.MaxCooling, "MÁXIMA REFRIGERACIÓN", "Ventiladores altos desde temperaturas bajas."),
            new(CoolingProfile.Custom, "PERSONALIZADO", "Edita la curva punto a punto en el gráfico.")
        ];

        ApplyCommand = new AsyncRelayCommand(ApplyAsync);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync);
        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(CancellationToken.None));
        ResetCommand = new RelayCommand(ResetCurve);

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += async (_, _) => await RefreshAsync(CancellationToken.None);
    }

    public ObservableCollection<TemperatureRow> Temperatures { get; } = [];
    public ObservableCollection<FanRow> Fans { get; } = [];
    public ObservableCollection<CurvePointViewModel> CurvePoints { get; } = [];
    public IReadOnlyList<CoolingProfileOption> Profiles { get; }
    public PointCollection CurvePolyline { get; } = [];

    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand ResetCommand { get; }

    public CoolingProfile SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (!Set(ref _selectedProfile, value)) return;
            OnPropertyChanged(nameof(IsCustom));
            OnPropertyChanged(nameof(ProfileDescription));

            if (value != CoolingProfile.Custom)
            {
                LoadCurve(FanCurve.Default(value));
            }
        }
    }

    public bool IsCustom => SelectedProfile == CoolingProfile.Custom;

    public string ProfileDescription => Profiles.FirstOrDefault(p => p.Profile == SelectedProfile)?.Description ?? string.Empty;

    public string SafetyText =>
        "Límites: 20–100 % de PWM, 20–95 °C de curva. El watchdog restaura el automático a 90 °C, " +
        "y al cerrar la aplicación se devuelve el control a la BIOS. La protección térmica nunca se desactiva.";

    public string WatchdogText => _cooling.IsControlling
        ? "Watchdog activo · revisión cada 5 s · restauración automática si la temperatura llega a 90 °C."
        : "Watchdog en espera. Se activa solo cuando una curva se aplica con éxito.";

    public string Status { get => _status; private set => Set(ref _status, value); }
    public string CapabilitySummary { get => _capabilitySummary; private set => Set(ref _capabilitySummary, value); }
    public string? Limitation { get => _limitation; private set { if (Set(ref _limitation, value)) OnPropertyChanged(nameof(HasLimitation)); } }
    public bool HasLimitation => !string.IsNullOrWhiteSpace(Limitation);
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public bool CanControl { get => _canControl; private set => Set(ref _canControl, value); }

    public void Start()
    {
        if (_isRunning) return;
        _isRunning = true;

        // En modo ligero se lee una vez al abrir la página, sin temporizador de fondo.
        if (!App.Lightweight) _timer.Start();
        _ = RefreshAsync(CancellationToken.None);
    }

    public void Stop()
    {
        _isRunning = false;
        _timer.Stop();
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        if (_refreshInFlight) return;
        _refreshInFlight = true;

        try
        {
            var snapshot = await _cooling.RefreshAsync(ct).ConfigureAwait(true);
            _snapshot = snapshot;
            CanControl = snapshot.CanControl;
            CapabilitySummary = snapshot.CapabilitySummary;
            Limitation = snapshot.Limitation;
            OnPropertyChanged(nameof(WatchdogText));

            Temperatures.Clear();
            if (snapshot.Temperatures.Count == 0)
            {
                Temperatures.Add(new TemperatureRow("Sin sensores", "No disponible", "—",
                    "El hardware no expone temperatura por WMI/NVML."));
            }
            else
            {
                foreach (var temperature in snapshot.Temperatures)
                {
                    var value = temperature.Celsius.HasValue
                        ? $"{temperature.Celsius.Value:0.0} °C"
                        : "No disponible";
                    var state = temperature.Celsius.HasValue && temperature.Celsius.Value >= 80
                        ? "Alta"
                        : temperature.Celsius.HasValue ? "Normal" : "Sin lectura";
                    Temperatures.Add(new TemperatureRow(temperature.Zone, value, temperature.Source, state));
                }
            }

            Fans.Clear();
            if (snapshot.Fans.Count == 0)
            {
                Fans.Add(new FanRow("Sin ventiladores expuestos", "—", "—", "—",
                    "Windows no reporta ventiladores. El control corresponde a la BIOS/UEFI."));
            }
            else
            {
                foreach (var fan in snapshot.Fans)
                {
                    Fans.Add(new FanRow(
                        fan.Name,
                        fan.Control switch
                        {
                            FanControlKind.Pwm => "PWM / NVML",
                            FanControlKind.Dc => "DC",
                            FanControlKind.Usb => "USB",
                            FanControlKind.Ec => "EC",
                            _ => "Solo lectura"
                        },
                        fan.Rpm.HasValue ? $"{fan.Rpm.Value} RPM" : "No disponible",
                        fan.Percent.HasValue ? $"{fan.Percent.Value} %" : "No disponible",
                        fan.Note));
                }
            }

            Status = $"Lectura real a las {snapshot.CapturedAt:HH:mm:ss}. " +
                     $"{snapshot.Temperatures.Count(t => t.Celsius.HasValue)} sensores y {snapshot.Fans.Count} ventiladores.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo leer la refrigeración.");
            Status = $"No se pudo leer la refrigeración: {ex.Message}";
        }
        finally
        {
            _refreshInFlight = false;
        }
    }

    public async Task ApplyAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Status = "Aplicando curva con verificación térmica…";
            var result = await _cooling.ApplyAsync(SelectedProfile, BuildCurve()).ConfigureAwait(true);
            Status = result.Message;
            await RefreshAsync(CancellationToken.None).ConfigureAwait(true);
            OnPropertyChanged(nameof(WatchdogText));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al aplicar la curva de ventilación.");
            Status = $"No se aplicó la curva: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Status = await _cooling.RestoreAutomaticAsync().ConfigureAwait(true);
            OnPropertyChanged(nameof(WatchdogText));
            await RefreshAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Status = $"No se pudo restaurar el automático: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ResetCurve()
    {
        LoadCurve(FanCurve.Default(SelectedProfile == CoolingProfile.Custom ? CoolingProfile.Normal : SelectedProfile));
        Status = "Curva restablecida a los valores seguros del perfil.";
    }

    private void LoadCurve(FanCurve curve)
    {
        CurvePoints.CollectionChanged -= OnCurveChanged;
        CurvePoints.Clear();
        foreach (var point in curve.Points)
        {
            CurvePoints.Add(new CurvePointViewModel(point.TemperatureC, point.Percent));
        }
        CurvePoints.CollectionChanged += OnCurveChanged;
        RebuildPolyline();
    }

    private FanCurve BuildCurve() => new(CurvePoints.Select(p => new FanCurvePoint(p.TemperatureC, p.Percent)));

    private void OnCurveChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildPolyline();

    /// <summary>Se llama desde el editor gráfico cuando el usuario mueve o crea un punto.</summary>
    public void UpdatePoint(int index, int temperatureC, int percent)
    {
        if (index < 0 || index >= CurvePoints.Count) return;

        CurvePoints[index].TemperatureC = temperatureC;
        CurvePoints[index].Percent = percent;

        // Un arrastre puede adelantar un punto a otro: se reordena y se normaliza la curva.
        var normalized = BuildCurve();
        LoadCurve(normalized);
        SelectedProfile = CoolingProfile.Custom;
    }

    public void AddPoint(int temperatureC, int percent)
    {
        if (CurvePoints.Count >= 10) return;
        if (CurvePoints.Any(p => Math.Abs(p.TemperatureC - temperatureC) <= 1)) return;

        CurvePoints.Add(new CurvePointViewModel(
            Math.Clamp(temperatureC, FanCurve.MinTemperatureC, FanCurve.MaxTemperatureC),
            Math.Clamp(percent, FanCurve.MinPercent, FanCurve.MaxPercent)));
        LoadCurve(BuildCurve());
        SelectedProfile = CoolingProfile.Custom;
    }

    public void RemovePoint(int index)
    {
        if (index < 0 || index >= CurvePoints.Count || CurvePoints.Count <= 2) return;
        CurvePoints.RemoveAt(index);
        LoadCurve(BuildCurve());
        SelectedProfile = CoolingProfile.Custom;
    }

    public static double GraphX(int temperatureC) =>
        Math.Clamp((temperatureC - FanCurve.MinTemperatureC) / 75.0, 0, 1) * GraphWidth;

    public static double GraphY(int percent) =>
        GraphHeight - Math.Clamp((percent - FanCurve.MinPercent) / 80.0, 0, 1) * GraphHeight;

    private void RebuildPolyline()
    {
        CurvePolyline.Clear();
        foreach (var point in CurvePoints.OrderBy(p => p.TemperatureC))
        {
            CurvePolyline.Add(new Point(GraphX(point.TemperatureC), GraphY(point.Percent)));
        }

        OnPropertyChanged(nameof(CurveSummary));
    }

    public string CurveSummary
    {
        get
        {
            var ordered = CurvePoints.OrderBy(p => p.TemperatureC).ToArray();
            return ordered.Length == 0
                ? "Sin puntos"
                : $"{ordered.Length} puntos · {ordered[0].TemperatureC}–{ordered[^1].TemperatureC} °C · " +
                  $"{ordered[0].Percent}–{ordered[^1].Percent} %";
        }
    }

    public void Dispose()
    {
        Stop();
    }
}