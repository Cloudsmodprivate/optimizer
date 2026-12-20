using System.Collections.ObjectModel;
using System.IO;
using CloudModz.App.Diagnostics;
using CloudModz.App.Services;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Hardware;
using CloudModz.Infrastructure.Security;
using CloudModz.Optimization.Maintenance;
using CloudModz.App.Mvvm;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

/// <summary>Notificación activa enviada por el servidor para mostrarla en la campana.</summary>
public sealed class ServerNotificationItem
{
    public ServerNotificationItem(string title, string body, string priority, DateTimeOffset? publishUtc)
    {
        Title = title;
        Body = body;
        PriorityLabel = priority switch
        {
            "critical" => "Crítica",
            "high" => "Alta",
            "low" => "Baja",
            _ => "Normal"
        };
        TimeLabel = publishUtc is { } published
            ? published.ToLocalTime().ToString("dd/MM/yyyy HH:mm")
            : string.Empty;
    }

    public string Title { get; }
    public string Body { get; }
    public string PriorityLabel { get; }
    public string TimeLabel { get; }
}

public sealed class MainViewModel : ObservableObject
{
    /// <summary>Índice de la sección "Cloud Modz Updater" en la navegación lateral.</summary>
    public const int UpdaterRoute = 17;

    /// <summary>Índice de la sección "Procesador" en la navegación lateral.</summary>
    public const int CpuRoute = 18;

    private readonly IServiceProvider _services;
    private readonly IHardwareDetector _detector;
    private readonly ILogger<MainViewModel> _logger;

    private readonly Dictionary<int, object> _views = [];
    private object? _currentView;
    private int _selectedIndex = -1;
    private HardwareSnapshot? _hardware;
    private string _statusMessage = "Listo.";
    private bool _isBusy;

    public MainViewModel(
        IServiceProvider services,
        IHardwareDetector detector,
        ILogger<MainViewModel> logger)
    {
        _services = services;
        _detector = detector;
        _logger = logger;

        OpenLogsCommand = new RelayCommand(OpenLogsFolder);
        ToggleElevationCommand = new AsyncRelayCommand(RestartElevatedAsync);
        OpenSettingsCommand = new RelayCommand(() => SelectedIndex = 16);
        OpenDiagnosticsCommand = new RelayCommand(() => SelectedIndex = 11);

        ServerContentState.Changed += OnServerContentChanged;
        SyncServerNotifications();
    }

    public RelayCommand OpenLogsCommand { get; }
    public AsyncRelayCommand ToggleElevationCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand OpenDiagnosticsCommand { get; }

    public ObservableCollection<ServerNotificationItem> ServerNotifications { get; } = [];
    public bool HasServerNotifications => ServerNotifications.Count > 0;

    private void OnServerContentChanged()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        if (dispatcher.CheckAccess()) SyncServerNotifications();
        else dispatcher.InvokeAsync(SyncServerNotifications);
    }

    private void SyncServerNotifications()
    {
        ServerNotifications.Clear();
        foreach (var item in ServerContentState.Notifications)
        {
            ServerNotifications.Add(new ServerNotificationItem(item.Title, item.Body, item.Priority, item.PublishUtc));
        }

        OnPropertyChanged(nameof(HasServerNotifications));
    }

    public bool IsElevated => Elevation.IsElevated;
    public string ElevationLabel => IsElevated ? "Administrador" : "Modo limitado";
    public string UserName => App.Session?.UserName ?? Environment.UserName;
    public string UserInitial => App.Session?.Initial
        ?? (string.IsNullOrWhiteSpace(Environment.UserName) ? "U" : Environment.UserName[..1].ToUpperInvariant());
    public string UserRole => App.Session is { } session
        ? IsElevated ? $"{session.CompactPlan} · Admin" : session.CompactPlan
        : IsElevated ? "Administrador local" : "Sesión limitada";
    public string ElevationHint => IsElevated
        ? "Todos los ajustes están disponibles."
        : "Pulsa aquí para reiniciar con permisos de administrador.";
    public string Version => "v1.3.2 · Win10 22H2 / Win11";

    public HardwareSnapshot? Hardware
    {
        get => _hardware;
        private set
        {
            if (Set(ref _hardware, value))
            {
                OnPropertyChanged(nameof(PcName));
                OnPropertyChanged(nameof(PcSummary));
            }
        }
    }

    public string PcName => Hardware?.Cpu.Name.Display ?? "Detectando…";
    public string PcSummary => Hardware is null
        ? "Leyendo hardware"
        : $"{Hardware.PrimaryGpuName} · {FormatBytes(Hardware.TotalMemoryBytes.Value)}";

    public string StatusMessage
    {
        get => _statusMessage;
        set => Set(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set => Set(ref _isBusy, value);
    }

    public object? CurrentView
    {
        get => _currentView;
        private set => Set(ref _currentView, value);
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            var previousIndex = _selectedIndex;
            if (!Set(ref _selectedIndex, value)) return;

            if (_views.TryGetValue(previousIndex, out var previous))
            {
                Deactivate(previous);
            }

            if (!_views.TryGetValue(value, out var view))
            {
                view = value switch
                {
                    0 => _services.GetRequiredService<DashboardViewModel>(),
                    1 => _services.GetRequiredService<QuickOptimizationViewModel>(),
                    2 => _services.GetRequiredService<TweaksViewModel>(),
                    3 => _services.GetRequiredService<SmartRecommendationsViewModel>(),
                    4 => _services.GetRequiredService<ProfilesViewModel>(),
                    5 => _services.GetRequiredService<GamingViewModel>(),
                    6 => _services.GetRequiredService<TweaksViewModel>(),
                    7 => _services.GetRequiredService<TweaksViewModel>(),
                    8 => _services.GetRequiredService<BenchmarksViewModel>(),
                    9 => _services.GetRequiredService<CoolingViewModel>(),
                    10 => _services.GetRequiredService<HardwareViewModel>(),
                    11 => _services.GetRequiredService<DiagnosticsViewModel>(),
                    12 => _services.GetRequiredService<HistoryViewModel>(),
                    13 => _services.GetRequiredService<RestorationCenterViewModel>(),
                    14 => _services.GetRequiredService<PcRecoveryViewModel>(),
                    15 => _services.GetRequiredService<CleanupViewModel>(),
                    16 => _services.GetRequiredService<SettingsViewModel>(),
                    17 => _services.GetRequiredService<UpdaterViewModel>(),
                    18 => _services.GetRequiredService<CpuMonitorViewModel>(),
                    _ => null
                };

                if (view is not null) _views[value] = view;
            }

            ConfigureRoute(value, view);
            CurrentView = view ?? CurrentView;
            WarmUp(view);
        }
    }

    private static void ConfigureRoute(int index, object? view)
    {
        if (view is not TweaksViewModel tweaks) return;

        switch (index)
        {
            case 6:
                tweaks.SetFocus("Optimización de red",
                    "Ajustes de red, Internet, DNS y TCP/IP aplicables a este equipo.",
                    TweakCategory.NetworkOptimization, TweakCategory.InternetOptimization,
                    TweakCategory.DnsOptimization, TweakCategory.TcpIpConfiguration);
                break;
            case 7:
                tweaks.SetFocus("Optimización de Windows",
                    "Rendimiento, respuesta, servicios y mantenimiento del sistema.",
                    TweakCategory.WindowsPerformance, TweakCategory.WindowsResponsiveness,
                    TweakCategory.WindowsServices, TweakCategory.WindowsDebloat,
                    TweakCategory.StartupOptimization, TweakCategory.SystemMaintenance,
                    TweakCategory.PowerManagement);
                break;
            default:
                if (tweaks.IsFocused) tweaks.ClearFocus();
                break;
        }
    }

    private static void Deactivate(object? view)
    {
        switch (view)
        {
            case CoolingViewModel cooling:
                cooling.Stop();
                break;
            case GamingViewModel gaming:
                gaming.Stop();
                break;
            case CpuMonitorViewModel cpu:
                cpu.Stop();
                break;
        }
    }

    private void WarmUp(object? view)
    {
        // La vista pide sus datos al mostrarse; nunca se bloquea la interfaz.
        switch (view)
        {
            case DashboardViewModel dashboard:
                dashboard.Navigate ??= route => SelectedIndex = route;
                _ = dashboard.AnalyzeAsync(CancellationToken.None);
                break;
            case QuickOptimizationViewModel quick:
                _ = quick.LoadAsync(CancellationToken.None);
                break;
            case SmartRecommendationsViewModel smart:
                _ = smart.LoadAsync(CancellationToken.None);
                break;
            case TweaksViewModel tweaks:
                _ = tweaks.LoadAsync(CancellationToken.None);
                break;
            case RestorationCenterViewModel restoration:
                _ = restoration.LoadAsync(CancellationToken.None);
                break;
            case PcRecoveryViewModel recovery:
                _ = recovery.LoadAsync(CancellationToken.None);
                break;
            case HardwareViewModel hardware:
                _ = hardware.LoadAsync(CancellationToken.None);
                break;
            case ProfilesViewModel profiles:
                _ = profiles.LoadAsync(CancellationToken.None);
                break;
            case HistoryViewModel history:
                _ = history.LoadAsync(CancellationToken.None);
                break;
            case BenchmarksViewModel benchmarks:
                _ = benchmarks.LoadAsync(CancellationToken.None);
                break;
            case GamingViewModel gaming:
                gaming.Start();
                break;
            case CoolingViewModel cooling:
                cooling.Start();
                break;
            case DiagnosticsViewModel diagnostics:
                _ = diagnostics.RefreshAsync(CancellationToken.None);
                break;
            case CpuMonitorViewModel cpu:
                cpu.Navigate ??= route => SelectedIndex = route;
                cpu.Start();
                break;
        }
    }

    public async Task InitializeAsync(IProgress<StartupProgress>? progress = null)
    {
        try
        {
            IsBusy = true;
            progress?.Report(new StartupProgress(42, "LEYENDO HARDWARE Y SISTEMA"));
            StatusMessage = "Detectando hardware…";
            Hardware = await _detector.DetectAsync(CancellationToken.None);
            progress?.Report(new StartupProgress(74, "HARDWARE DETECTADO"));

            StatusMessage = IsElevated
                ? "Hardware detectado · sesión con privilegios."
                : "Hardware detectado · sesión limitada.";

            progress?.Report(new StartupProgress(82, "PREPARANDO PANEL"));
            SelectedIndex = 0;
            progress?.Report(new StartupProgress(88, "PANEL LISTO"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al inicializar el panel principal.");
            StatusMessage = $"No se pudo leer el hardware: {ex.Message}";
            progress?.Report(new StartupProgress(82, "HARDWARE NO DISPONIBLE"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task RestartElevatedAsync()
    {
        if (IsElevated)
        {
            StatusMessage = "Ya se está ejecutando con permisos de administrador.";
            return Task.CompletedTask;
        }

        if (!Elevation.TryRestartElevated(null))
        {
            StatusMessage = "No se pudo solicitar la elevación o se canceló el aviso de Windows.";
            return Task.CompletedTask;
        }

        System.Windows.Application.Current.Shutdown();
        return Task.CompletedTask;
    }

    private void OpenLogsFolder()
    {
        try
        {
            var path = Path.Combine(App.DataDirectory, "logs");
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = $"No se pudo abrir la carpeta de registros: {ex.Message}";
        }
    }

    public static string FormatBytes(long? bytes) => bytes switch
    {
        null => "No disponible",
        < 1024L * 1024 * 1024 => $"{bytes.Value / 1024 / 1024} MB",
        _ => $"{bytes.Value / 1024.0 / 1024.0 / 1024.0:0.#} GB"
    };
}
