using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CloudModz.App.Mvvm;
using CloudModz.App.Views;
using CloudModz.App.Services;
using CloudModz.Backup;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Hardware;
using CloudModz.Hardware.Cooling;
using CloudModz.Infrastructure.Persistence;
using CloudModz.Infrastructure.Security;
using CloudModz.Optimization.Maintenance;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

public sealed class FindingItem
{
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public required bool IsPositive { get; init; }
    public required int Points { get; init; }
}

public sealed record DashboardActivity(string Time, string Message, string Tone);

/// <summary>Resumen real de una familia de ajustes para las tarjetas del panel.</summary>
public sealed record DashboardCategory(string Name, int Applied, int Compatible, int Total)
{
    public string CountText => $"{Applied}/{Compatible}";
    public string Detail => Compatible == 0
        ? "Sin ajustes compatibles"
        : $"{Compatible} compatibles · {Total} en catálogo";
    public double Percent => Compatible == 0 ? 0 : Math.Clamp(Applied * 100d / Compatible, 0, 100);
}

public sealed class DashboardViewModel : ObservableObject
{
    private readonly ITweakEngine _engine;
    private readonly ISystemRestorer _restorer;
    private readonly CleanupService _cleanup;
    private readonly MemoryOptimizer _memory;
    private readonly RestorePointService _restorePoints;
    private readonly IHardwareDetector _hardware;
    private readonly CoolingService _cooling;
    private readonly UserSettingsStore _settings;
    private readonly LiveMetricsService _live;
    private readonly ILogger<DashboardViewModel> _logger;
    private readonly DispatcherTimer _liveTimer;
    private bool _liveSampling;

    private int _healthScore;
    private string _healthLabel = "Analizando";
    private long _ramBefore;
    private long _ramAfter;
    private long _freedByCleanup;
    private bool _isBusy;
    private string _status = "Pulsa Analizar para medir el estado actual del equipo.";
    private string _progressText = string.Empty;
    private double _progressValue;
    private bool _hasProgress;
    private string _cpuText = "Leyendo…";
    private string _gpuText = "Leyendo…";
    private string _memoryText = "Leyendo…";
    private string _diskText = "Leyendo…";
    private string _windowsText = "Leyendo…";
    private string _boardText = "Leyendo…";
    private string _storageText = "Leyendo…";
    private string _temperatureText = "Sin lectura";
    private string _fanText = "Sin lectura";
    private string _coolingState = "Detectando canales…";
    private string _appliedTweaksText = "—";
    private bool _showDetails = true;

    private int _totalTweaks;
    private int _compatibleTweaks;
    private int _appliedTweaks;
    private int _pendingTweaks;
    private string _lastAnalysisText = "Pendiente";
    private string _uptimeText = "—";

    private double _cpuGauge;
    private double _ramGauge;
    private double _gpuGauge;
    private double _diskGauge;
    private string _cpuValueText = "—";
    private string _ramValueText = "—";
    private string _gpuValueText = "N/D";
    private string _gpuNote = "Windows no expone el contador de GPU en este equipo.";
    private bool _hasGpuNote = true;
    private string _diskValueText = "—";
    private string _ramDetailText = "Leyendo memoria";
    private string _diskDetailText = "Leyendo disco";

    public DashboardViewModel(
        ITweakEngine engine,
        ISystemRestorer restorer,
        CleanupService cleanup,
        MemoryOptimizer memory,
        RestorePointService restorePoints,
        IHardwareDetector hardware,
        CoolingService cooling,
        UserSettingsStore settings,
        LiveMetricsService live,
        ILogger<DashboardViewModel> logger)
    {
        _engine = engine;
        _restorer = restorer;
        _cleanup = cleanup;
        _memory = memory;
        _restorePoints = restorePoints;
        _hardware = hardware;
        _cooling = cooling;
        _settings = settings;
        _live = live;
        _logger = logger;

        var saved = _settings.Load();
        _showDetails = !saved.CompactDashboard;

        _liveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _liveTimer.Tick += async (_, _) => await RefreshLiveAsync();

        AnalyzeCommand = new AsyncRelayCommand(() => AnalyzeAsync(CancellationToken.None));
        OneClickCommand = new AsyncRelayCommand(OneClickAsync, () => !IsBusy);
        ReleaseRamCommand = new AsyncRelayCommand(ReleaseRamAsync, () => !IsBusy);
        DeepCleanCommand = new AsyncRelayCommand(DeepCleanAsync, () => !IsBusy);
        RestorePointCommand = new AsyncRelayCommand(CreateRestorePointAsync, () => !IsBusy);
        UndoAllCommand = new AsyncRelayCommand(UndoAllAsync, () => !IsBusy);
        ToggleDetailsCommand = new RelayCommand(ToggleDetails);
        OpenProcessorCommand = new RelayCommand(() => Navigate?.Invoke(MainViewModel.CpuRoute));
        OpenSettingsCommand = new RelayCommand(() => Navigate?.Invoke(16));
    }

    /// <summary>Permite abrir otras secciones sin acoplar el panel a la ventana principal.</summary>
    public Action<int>? Navigate { get; set; }

    public ObservableCollection<FindingItem> Findings { get; } = [];
    public ObservableCollection<string> Activity { get; } = [];
    public ObservableCollection<DashboardActivity> RecentActivity { get; } = [];
    public ObservableCollection<DashboardCategory> Categories { get; } = [];

    private static readonly (string Name, TweakCategory[] Categories)[] CategoryGroups =
    [
        ("Sistema", [
            TweakCategory.CpuOptimization, TweakCategory.GpuOptimization, TweakCategory.RamOptimization,
            TweakCategory.WindowsPerformance, TweakCategory.WindowsResponsiveness, TweakCategory.PowerManagement,
            TweakCategory.SystemConfiguration, TweakCategory.SystemStability, TweakCategory.ResourceManagement,
            TweakCategory.AdvancedConfiguration, TweakCategory.MultimediaOptimization, TweakCategory.AudioOptimization,
            TweakCategory.LaptopOptimization, TweakCategory.DesktopOptimization
        ]),
        ("Red", [
            TweakCategory.NetworkOptimization, TweakCategory.InternetOptimization,
            TweakCategory.DnsOptimization, TweakCategory.TcpIpConfiguration
        ]),
        ("Almacenamiento", [
            TweakCategory.DiskOptimization, TweakCategory.SsdOptimization,
            TweakCategory.HddOptimization, TweakCategory.SystemMaintenance
        ]),
        ("Juegos", [
            TweakCategory.GamingOptimization, TweakCategory.CompetitiveGaming, TweakCategory.InputLatency,
            TweakCategory.MouseOptimization, TweakCategory.KeyboardOptimization,
            TweakCategory.DirectXOptimization, TweakCategory.GraphicsConfiguration
        ]),
        ("Privacidad", [
            TweakCategory.Privacy, TweakCategory.Security, TweakCategory.WindowsDebloat,
            TweakCategory.WindowsServices, TweakCategory.BackgroundProcesses, TweakCategory.StartupOptimization
        ])
    ];

    public bool ShowDetails
    {
        get => _showDetails;
        private set
        {
            if (!Set(ref _showDetails, value)) return;
            OnPropertyChanged(nameof(DetailsToggleText));
        }
    }

    public string DetailsToggleText => ShowDetails ? "Ocultar detalle" : "Mostrar detalle";

    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public string MemoryText { get => _memoryText; private set => Set(ref _memoryText, value); }
    public string DiskText { get => _diskText; private set => Set(ref _diskText, value); }
    public string WindowsText { get => _windowsText; private set => Set(ref _windowsText, value); }
    public string BoardText { get => _boardText; private set => Set(ref _boardText, value); }
    public string StorageText { get => _storageText; private set => Set(ref _storageText, value); }
    public string TemperatureText { get => _temperatureText; private set => Set(ref _temperatureText, value); }
    public string FanText { get => _fanText; private set => Set(ref _fanText, value); }
    public string CoolingState { get => _coolingState; private set => Set(ref _coolingState, value); }
    public string AppliedTweaksText { get => _appliedTweaksText; private set => Set(ref _appliedTweaksText, value); }

    public int TotalTweaks { get => _totalTweaks; private set => Set(ref _totalTweaks, value); }
    public int CompatibleTweaks { get => _compatibleTweaks; private set => Set(ref _compatibleTweaks, value); }
    public int AppliedTweaks { get => _appliedTweaks; private set => Set(ref _appliedTweaks, value); }
    public int PendingTweaks
    {
        get => _pendingTweaks;
        private set
        {
            if (!Set(ref _pendingTweaks, value)) return;
            OnPropertyChanged(nameof(SmartTitle));
            OnPropertyChanged(nameof(SmartDetail));
            OnPropertyChanged(nameof(SmartTone));
        }
    }

    public string SamplingText => App.Lightweight ? "Modo ligero · muestreo puntual" : "Actualización cada 3 segundos";
    public bool HasRecentActivity => RecentActivity.Count > 0;
    public string SmartTitle => PendingTweaks == 0 ? "Equipo al día" : $"{PendingTweaks} mejoras compatibles";
    public string SmartDetail => PendingTweaks == 0
        ? "No quedan ajustes compatibles pendientes. Revisa el historial antes de reiniciar si aplicaste cambios."
        : $"Hay {PendingTweaks} ajustes compatibles sin aplicar de {CompatibleTweaks} posibles. La optimización en un clic usa el perfil seguro.";
    public string SmartTone => PendingTweaks == 0 ? "Success" : "Accent";

    public string LastAnalysisText { get => _lastAnalysisText; private set => Set(ref _lastAnalysisText, value); }
    public string UptimeText { get => _uptimeText; private set => Set(ref _uptimeText, value); }

    public double CpuGauge { get => _cpuGauge; private set => Set(ref _cpuGauge, value); }
    public double RamGauge { get => _ramGauge; private set => Set(ref _ramGauge, value); }
    public double GpuGauge { get => _gpuGauge; private set => Set(ref _gpuGauge, value); }
    public double DiskGauge { get => _diskGauge; private set => Set(ref _diskGauge, value); }
    public string CpuValueText { get => _cpuValueText; private set => Set(ref _cpuValueText, value); }
    public string RamValueText { get => _ramValueText; private set => Set(ref _ramValueText, value); }
    public string GpuValueText { get => _gpuValueText; private set => Set(ref _gpuValueText, value); }
    public string GpuNote { get => _gpuNote; private set => Set(ref _gpuNote, value); }
    public bool HasGpuNote { get => _hasGpuNote; private set => Set(ref _hasGpuNote, value); }
    public string DiskValueText { get => _diskValueText; private set => Set(ref _diskValueText, value); }
    public string RamDetailText { get => _ramDetailText; private set => Set(ref _ramDetailText, value); }
    public string DiskDetailText { get => _diskDetailText; private set => Set(ref _diskDetailText, value); }

    public bool IsElevated => Elevation.IsElevated;
    public string ElevationText => IsElevated ? "Permisos de administrador" : "Sin permisos elevados";

    public AsyncRelayCommand AnalyzeCommand { get; }
    public AsyncRelayCommand OneClickCommand { get; }
    public AsyncRelayCommand ReleaseRamCommand { get; }
    public AsyncRelayCommand DeepCleanCommand { get; }
    public AsyncRelayCommand RestorePointCommand { get; }
    public AsyncRelayCommand UndoAllCommand { get; }
    public RelayCommand ToggleDetailsCommand { get; }
    public RelayCommand OpenProcessorCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }

    public int HealthScore
    {
        get => _healthScore;
        private set
        {
            if (!Set(ref _healthScore, value)) return;
            OnPropertyChanged(nameof(ScoreBrushKey));
            OnPropertyChanged(nameof(ScoreSoftBrushKey));
            OnPropertyChanged(nameof(HealthNote));
        }
    }

    public string ScoreBrushKey => HealthScore switch
    {
        >= 80 => "Success",
        >= 50 => "Warning",
        _ => "Danger"
    };

    public string ScoreSoftBrushKey => HealthScore switch
    {
        >= 80 => "SuccessSurface",
        >= 50 => "WarningSurface",
        _ => "DangerSurface"
    };

    public string HealthLabel
    {
        get => _healthLabel;
        private set
        {
            if (!Set(ref _healthLabel, value)) return;
            OnPropertyChanged(nameof(HealthNote));
        }
    }

    public string HealthNote => HealthScore switch
    {
        >= 85 => "El equipo está en buen estado. Mantén el perfil seguro y revisa los cambios antes de reiniciar.",
        >= 70 => "El estado es correcto, aunque quedan ajustes compatibles y espacio por recuperar.",
        >= 50 => "Hay margen de mejora. Optimiza, libera espacio y revisa los avisos del análisis.",
        _ => "El equipo necesita atención. Revisa el disco, la memoria disponible y la protección del sistema."
    };

    public long RamBefore
    {
        get => _ramBefore;
        private set { if (Set(ref _ramBefore, value)) OnPropertyChanged(nameof(RamBeforeText)); }
    }

    public long RamAfter
    {
        get => _ramAfter;
        private set { if (Set(ref _ramAfter, value)) OnPropertyChanged(nameof(RamAfterText)); }
    }

    public long FreedByCleanup
    {
        get => _freedByCleanup;
        private set { if (Set(ref _freedByCleanup, value)) OnPropertyChanged(nameof(FreedByCleanupText)); }
    }

    public string RamBeforeText => Maintenance.Format(RamBefore);
    public string RamAfterText => Maintenance.Format(RamAfter);
    public string FreedByCleanupText => Maintenance.Format(FreedByCleanup);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            OneClickCommand.RaiseCanExecuteChanged();
            ReleaseRamCommand.RaiseCanExecuteChanged();
            DeepCleanCommand.RaiseCanExecuteChanged();
            RestorePointCommand.RaiseCanExecuteChanged();
            UndoAllCommand.RaiseCanExecuteChanged();
        }
    }

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public string ProgressText
    {
        get => _progressText;
        private set => Set(ref _progressText, value);
    }

    public double ProgressValue
    {
        get => _progressValue;
        private set => Set(ref _progressValue, value);
    }

    public bool HasProgress
    {
        get => _hasProgress;
        private set => Set(ref _hasProgress, value);
    }

    /// <summary>Activa el muestreo solo mientras el panel está visible.</summary>
    public void StartLiveUpdates()
    {
        if (App.Lightweight)
        {
            _ = RefreshLiveAsync();
            return;
        }
        if (!_liveTimer.IsEnabled) _liveTimer.Start();
        _ = RefreshLiveAsync();
    }

    public void StopLiveUpdates() => _liveTimer.Stop();

    public async Task AnalyzeAsync(CancellationToken ct)
    {
        IsBusy = true;
        try
        {
            Status = "Analizando el equipo…";
            Findings.Clear();

            var metrics = SystemMetrics.Capture();
            var statuses = await _engine.GetAllStatusesAsync(ct);

            TotalTweaks = statuses.Count;
            CompatibleTweaks = statuses.Count(s => s.IsCompatible);
            AppliedTweaks = statuses.Count(s => s.State == ApplyState.Applied);
            PendingTweaks = Math.Max(0, CompatibleTweaks - AppliedTweaks);
            AppliedTweaksText = $"{AppliedTweaks} aplicados de {TotalTweaks} detectados";

            Categories.Clear();
            foreach (var (name, categories) in CategoryGroups)
            {
                var group = categories.ToHashSet();
                var inGroup = statuses.Where(s => group.Contains(s.Definition.Category)).ToList();
                var groupCompatible = inGroup.Where(s => s.IsCompatible).ToList();
                var groupApplied = groupCompatible.Count(s => s.State == ApplyState.Applied);
                Categories.Add(new DashboardCategory(name, groupApplied, groupCompatible.Count, inGroup.Count));
            }

            UptimeText = FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64));

            try
            {
                var hardware = await _hardware.DetectAsync(ct);
                CpuText = $"{hardware.Cpu.Name.Display} · {hardware.Cpu.Cores.Display} núcleos / {hardware.Cpu.Threads.Display} hilos";
                var gpu = hardware.Gpus.FirstOrDefault();
                GpuText = gpu is null
                    ? "No detectada"
                    : gpu.MemoryBytes.HasValue
                        ? $"{hardware.PrimaryGpuName} · {gpu.MemoryBytes.Value / 1024d / 1024d / 1024d:0.#} GB"
                        : $"{hardware.PrimaryGpuName} · memoria no disponible";
                MemoryText = $"{Maintenance.Format((long)hardware.TotalMemoryBytes.Value)} · {hardware.MemorySpeedMhz.Display} MHz";
                BoardText = hardware.Motherboard.Display;
                var systemDisk = hardware.Disks.FirstOrDefault(d => d.IsSystemDisk);
                StorageText = systemDisk is null
                    ? "No detectado"
                    : $"{systemDisk.Model} · {Maintenance.Format(systemDisk.FreeBytes.Value)} libres de {Maintenance.Format(systemDisk.SizeBytes.Value)}";
                DiskText = StorageText;
                WindowsText = $"{hardware.Os.Caption.Display} · build {hardware.Os.BuildNumber.Display} · {hardware.Os.Architecture.Display}";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "El panel no pudo leer el hardware.");
                CpuText = GpuText = MemoryText = DiskText = WindowsText = BoardText = StorageText = "No disponible";
            }

            try
            {
                var cooling = await _cooling.RefreshAsync(ct);
                var hottest = cooling.Temperatures
                    .Where(t => t.Celsius.HasValue)
                    .OrderByDescending(t => t.Celsius.Value)
                    .FirstOrDefault();
                TemperatureText = hottest is null
                    ? "El hardware no expone temperatura por WMI/NVML"
                    : $"{hottest.Zone}: {hottest.Celsius.Value:0.0} °C";
                FanText = cooling.Fans.Count == 0
                    ? "Windows no expone ventiladores"
                    : cooling.Fans.Count == 1
                        ? "1 ventilador detectado"
                        : $"{cooling.Fans.Count} ventiladores detectados";
                CoolingState = cooling.CanControl
                    ? "Control NVML expuesto · watchdog térmico activo"
                    : cooling.Limitation ?? "Supervisión de solo lectura";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "El panel no pudo leer la refrigeración.");
                TemperatureText = "No disponible";
                FanText = "No disponible";
                CoolingState = "Sin lectura de sensores";
            }

            var score = 0.0;
            var findings = new List<FindingItem>();

            // 1) Espacio libre (35 puntos)
            var freePercent = metrics.FreeDiskRatio * 100;
            var diskPoints = (int)Math.Round(35 * Math.Clamp(metrics.FreeDiskRatio / 0.20, 0, 1));
            score += diskPoints;
            findings.Add(new FindingItem
            {
                Title = $"Disco del sistema: {freePercent:0}% libre",
                Detail = diskPoints == 35
                    ? $"Espacio suficiente ({Maintenance.Format(metrics.SystemDiskFreeBytes)} libres)."
                    : $"Queda poco espacio ({Maintenance.Format(metrics.SystemDiskFreeBytes)} libres). Conviene liberar disco.",
                IsPositive = diskPoints >= 28,
                Points = diskPoints
            });

            // 2) Memoria disponible (30 puntos)
            var availablePercent = metrics.AvailableMemoryRatio * 100;
            var memPoints = (int)Math.Round(30 * Math.Clamp(metrics.AvailableMemoryRatio / 0.40, 0, 1));
            score += memPoints;
            findings.Add(new FindingItem
            {
                Title = $"Memoria disponible: {Maintenance.Format(metrics.AvailablePhysicalBytes)}",
                Detail = $"{availablePercent:0}% de {Maintenance.Format(metrics.TotalPhysicalBytes)} libre. Carga del sistema: {metrics.MemoryLoadPercent}%.",
                IsPositive = memPoints >= 24,
                Points = memPoints
            });

            // 3) Ajustes seguros aplicados (25 puntos)
            var compatible = statuses.Where(s => s.IsCompatible).ToList();
            var applied = compatible.Count(s => s.State == ApplyState.Applied);
            var ratio = compatible.Count == 0 ? 1.0 : (double)applied / compatible.Count;
            var tweakPoints = (int)Math.Round(25 * ratio);
            score += tweakPoints;
            findings.Add(new FindingItem
            {
                Title = $"{applied} de {compatible.Count} ajustes compatibles aplicados",
                Detail = applied == 0
                    ? "Todavía no has aplicado ninguna optimización. Ejecuta la optimización en un clic."
                    : $"Hay {compatible.Count - applied} ajustes compatibles sin aplicar.",
                IsPositive = ratio >= 0.8,
                Points = tweakPoints
            });

            // 4) Protección del sistema (10 puntos)
            var protection = _restorePoints.IsSystemProtectionEnabled();
            score += protection ? 10 : 0;
            findings.Add(new FindingItem
            {
                Title = protection ? "Punto de restauración disponible" : "Protección del sistema desactivada",
                Detail = protection
                    ? "Puedes crear un punto de restauración antes de aplicar cambios."
                    : "Actívala en Propiedades del sistema para tener una segunda red de seguridad.",
                IsPositive = protection,
                Points = protection ? 10 : 0
            });

            foreach (var finding in findings.OrderBy(f => f.Points)) Findings.Add(finding);

            HealthScore = (int)Math.Round(score);
            HealthLabel = HealthScore switch
            {
                >= 85 => "Excelente",
                >= 70 => "Bien",
                >= 50 => "Mejorable",
                _ => "Necesita atención"
            };

            RamBefore = metrics.AvailablePhysicalBytes;
            LastAnalysisText = $"Hoy, {DateTime.Now:HH:mm}";
            Status = $"Análisis completado. Puntuación {HealthScore}/100 · {HealthLabel}.";
            AddActivity($"Análisis completado: {HealthScore}/100 ({HealthLabel}).");

            await RefreshLiveAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo en el análisis del panel.");
            Status = $"No se pudo completar el análisis: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Mide CPU, RAM, GPU y disco. Si un dato no existe, lo declara ausente.</summary>
    public async Task RefreshLiveAsync(CancellationToken ct = default)
    {
        if (_liveSampling) return;
        _liveSampling = true;
        try
        {
            var sample = await _live.SampleAsync(ct).ConfigureAwait(true);

            if (sample.CpuPercent is { } cpu)
            {
                CpuGauge = cpu;
                CpuValueText = $"{cpu:0}%";
            }
            else
            {
                CpuGauge = 0;
                CpuValueText = "—";
            }

            RamGauge = sample.MemoryUsedPercent;
            RamValueText = $"{sample.MemoryUsedPercent:0}%";
            RamDetailText = $"{Maintenance.Format(sample.AvailableMemoryBytes)} libres de {Maintenance.Format(sample.TotalMemoryBytes)}";

            if (sample.GpuPercent is { } gpu)
            {
                GpuGauge = gpu;
                GpuValueText = $"{gpu:0}%";
                HasGpuNote = false;
            }
            else
            {
                GpuGauge = 0;
                GpuValueText = "N/D";
                GpuNote = "Windows no expone el contador de GPU en este equipo.";
                HasGpuNote = true;
            }

            if (sample.DiskUsedPercent is { } disk)
            {
                DiskGauge = disk;
                DiskValueText = $"{disk:0}%";
                DiskDetailText = $"{Maintenance.Format(sample.FreeDiskBytes)} libres en el sistema";
            }
            else
            {
                DiskGauge = 0;
                DiskValueText = "—";
                DiskDetailText = "Disco del sistema no disponible";
            }

            UptimeText = FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No se pudo muestrear el rendimiento en vivo.");
        }
        finally
        {
            _liveSampling = false;
        }
    }

    private async Task OneClickAsync()
    {
        IsBusy = true;
        HasProgress = true;
        ProgressValue = 0;
        try
        {
            Status = "Creando punto de restauración…";
            AddActivity("Solicitando punto de restauración.");
            var restore = await _restorePoints.CreateAsync("Cloud Modz Optimizer - Optimización automática", CancellationToken.None);
            AddActivity(restore.Message);

            if (!Elevation.IsElevated)
            {
                Status = "La optimización requiere permisos de administrador. Reinicia la aplicación como administrador.";
                return;
            }

            var progress = new Progress<TweakProgress>(p =>
            {
                ProgressValue = p.Total == 0 ? 0 : p.Index * 100.0 / p.Total;
                ProgressText = $"{p.Phase}: {p.TweakName} ({p.Index}/{p.Total})";
                Status = ProgressText;
            });

            Status = "Aplicando perfil seguro…";
            var report = await _engine.ApplyProfileAsync(TweakProfile.Balanced, progress, CancellationToken.None);

            AddActivity($"Optimización segura: {report.Applied} aplicados, {report.Failed} con error, {report.Skipped} omitidos.");
            Status = $"Optimización completada: {report.Applied} ajustes aplicados. {report.Failed} con error.";
            if (report.Skipped > 0)
                Status += $" {report.Skipped} omitidos por compatibilidad o porque ya estaban activos.";
            if (report.RestartRequired)
                Status += " Algunos cambios requieren reiniciar.";

            await AnalyzeAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo en la optimización en un clic.");
            Status = $"La optimización se detuvo: {ex.Message}";
        }
        finally
        {
            HasProgress = false;
            IsBusy = false;
        }
    }

    private async Task ReleaseRamAsync()
    {
        IsBusy = true;
        try
        {
            Status = "Liberando memoria en espera…";
            var report = await _memory.ReleaseStandbyListAsync(CancellationToken.None);
            RamBefore = report.AvailableBefore;
            RamAfter = report.AvailableAfter;
            Status = report.Message;
            AddActivity(report.Message);
            await RefreshLiveAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al liberar memoria.");
            Status = $"No se pudo liberar memoria: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeepCleanAsync()
    {
        IsBusy = true;
        HasProgress = true;
        ProgressValue = 0;
        try
        {
            Status = "Analizando archivos temporales…";
            var targets = new[] { "temp-user", "temp-windows", "thumbnails", "icon-cache", "crash-dumps", "wer-reports", "shader-d3d", "browser-edge", "browser-chrome", "dns-cache" };

            var done = 0;
            long freed = 0;
            var progress = new Progress<CleanupOutcome>(o =>
            {
                done++;
                ProgressValue = done * 100.0 / targets.Length;
                ProgressText = $"{o.Name}: {o.Detail}";
                Status = ProgressText;
                freed += o.BytesFreed;
            });

            var outcomes = await _cleanup.CleanAsync(targets, progress, CancellationToken.None);
            FreedByCleanup = outcomes.Sum(o => o.BytesFreed);
            Status = $"Limpieza completada. Liberados {Maintenance.Format(FreedByCleanup)}.";
            AddActivity($"Limpieza: {Maintenance.Format(FreedByCleanup)} liberados en {outcomes.Count(o => o.Success)} tareas.");
            await RefreshLiveAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo en la limpieza profunda.");
            Status = $"La limpieza se detuvo: {ex.Message}";
        }
        finally
        {
            HasProgress = false;
            IsBusy = false;
        }
    }

    private async Task CreateRestorePointAsync()
    {
        var description = RestorePointWindow.Show(Application.Current?.MainWindow,
            $"Cloud Modz - Antes de optimizar - {DateTime.Now:dd/MM/yyyy HH:mm}");
        if (string.IsNullOrWhiteSpace(description)) return;

        IsBusy = true;
        try
        {
            Status = "Creando punto de restauración…";
            var result = await _restorePoints.CreateAsync(description.Trim(), CancellationToken.None);
            Status = result.Message;
            AddActivity(result.Message);
        }
        catch (Exception ex)
        {
            Status = $"No se pudo crear el punto de restauración: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task UndoAllAsync()
    {
        IsBusy = true;
        HasProgress = true;
        ProgressValue = 0;
        try
        {
            Status = "Restaurando todos los cambios aplicados…";
            var progress = new Progress<TweakProgress>(p =>
            {
                ProgressValue = p.Total == 0 ? 0 : p.Index * 100.0 / p.Total;
                ProgressText = $"{p.Phase}: {p.TweakName} ({p.Index}/{p.Total})";
                Status = ProgressText;
            });

            var report = await _restorer.UndoAllAsync(progress, CancellationToken.None);

            if (report.Total == 0)
            {
                Status = "No hay cambios pendientes de restaurar.";
            }
            else if (report.Success)
            {
                Status = $"Restaurado: {report.Restored} de {report.Total} operaciones vuelven al estado original.";
            }
            else
            {
                Status = $"Restauradas {report.Restored} de {report.Total}. {report.Failed} con problemas.";
                foreach (var error in report.Errors.Take(5)) AddActivity("Reversión incompleta: " + error);
            }

            AddActivity($"Deshacer todo: {report.Restored}/{report.Total}.");
            await AnalyzeAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al deshacer los cambios.");
            Status = $"No se pudieron deshacer los cambios: {ex.Message}";
        }
        finally
        {
            HasProgress = false;
            IsBusy = false;
        }
    }

    private void ToggleDetails()
    {
        ShowDetails = !ShowDetails;
        var settings = _settings.Load();
        settings.CompactDashboard = !ShowDetails;
        _settings.Save(settings);
    }

    private void AddActivity(string message)
    {
        var stamp = DateTime.Now.ToString("HH:mm");
        Activity.Insert(0, $"{stamp} · {message}");
        while (Activity.Count > 40) Activity.RemoveAt(Activity.Count - 1);

        var tone = message.Contains("error", StringComparison.OrdinalIgnoreCase)
            || message.Contains("fallo", StringComparison.OrdinalIgnoreCase)
            || message.Contains("no se pudo", StringComparison.OrdinalIgnoreCase)
            || message.Contains("incompleta", StringComparison.OrdinalIgnoreCase)
            ? "Danger"
            : message.Contains("completado", StringComparison.OrdinalIgnoreCase)
              || message.Contains("liberados", StringComparison.OrdinalIgnoreCase)
              || message.Contains("aplicados", StringComparison.OrdinalIgnoreCase)
              ? "Success"
              : "Accent";

        RecentActivity.Insert(0, new DashboardActivity(stamp, message, tone));
        while (RecentActivity.Count > 6) RecentActivity.RemoveAt(RecentActivity.Count - 1);
        OnPropertyChanged(nameof(HasRecentActivity));
    }

    private static string FormatUptime(TimeSpan uptime)
    {
        if (uptime.TotalMinutes < 1) return "Hace menos de un minuto";
        if (uptime.TotalHours < 1) return $"{(int)uptime.TotalMinutes} min encendido";
        if (uptime.TotalDays < 1) return $"{(int)uptime.TotalHours} h {uptime.Minutes} min encendido";
        return $"{(int)uptime.TotalDays} d {uptime.Hours} h encendido";
    }
}