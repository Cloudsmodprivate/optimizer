using System.Collections.ObjectModel;
using CloudModz.App.Mvvm;
using CloudModz.App.Services;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Hardware;
using CloudModz.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

public sealed class ProfileCardViewModel : ObservableObject
{
    private int _applied;

    public ProfileCardViewModel(TweakProfile profile, string title, string description, string riskLabel, int total,
        Func<ProfileCardViewModel, Task> apply, Func<ProfileCardViewModel, Task> revert)
    {
        Profile = profile;
        Title = title;
        Description = description;
        RiskLabel = riskLabel;
        Total = total;
        ApplyCommand = new AsyncRelayCommand(() => apply(this));
        RevertCommand = new AsyncRelayCommand(() => revert(this));
    }

    public TweakProfile Profile { get; }
    public string Title { get; }
    public string Description { get; }
    public string RiskLabel { get; }
    public int Total { get; }
    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand RevertCommand { get; }

    public int Applied
    {
        get => _applied;
        set
        {
            if (!Set(ref _applied, value)) return;
            OnPropertyChanged(nameof(CountLabel));
            OnPropertyChanged(nameof(ProgressLabel));
        }
    }

    public string CountLabel => $"{Applied} de {Total} aplicados";
    public string ProgressLabel => Total == 0 ? "Sin ajustes" : $"{Applied * 100 / Total} %";
}

public sealed class RecommendationViewModel : ObservableObject
{
    public RecommendationViewModel(TweakDefinition tweak, string reason, string rating,
        Func<RecommendationViewModel, Task> apply, Action<RecommendationViewModel> dismiss)
    {
        Tweak = tweak;
        Reason = reason;
        Rating = rating;
        ApplyCommand = new AsyncRelayCommand(() => apply(this));
        DismissCommand = new RelayCommand(() => dismiss(this));
    }

    public TweakDefinition Tweak { get; }
    public string Reason { get; }
    public string Rating { get; }
    public string Name => Tweak.Name;
    public string RiskLabel => Tweak.RiskLabel;
    public string RiskKey => Tweak.Risk.ToString();
    public bool RequiresRestart => Tweak.RequiresRestart;
    public string Benefit => Tweak.ExpectedBenefit;
    public string ChangesLabel => Tweak.Changes.Count == 0
        ? Tweak.CategoryLabel
        : string.Join(" · ", Tweak.Changes.Take(2).Select(c => c.Title)) +
          (Tweak.Changes.Count > 2 ? $" y {Tweak.Changes.Count - 2} más" : string.Empty);
    public AsyncRelayCommand ApplyCommand { get; }
    public RelayCommand DismissCommand { get; }
}

public sealed class BundleCardViewModel : ObservableObject
{
    private int _applied;

    public BundleCardViewModel(
        string code,
        string title,
        string description,
        string riskLabel,
        int total,
        Func<BundleCardViewModel, Task>? apply,
        Func<BundleCardViewModel, Task>? revert,
        Action? open = null)
    {
        Code = code;
        Title = title;
        Description = description;
        RiskLabel = riskLabel;
        Total = total;
        IsManual = open is not null;
        ApplyCommand = apply is null ? null : new AsyncRelayCommand(() => apply(this));
        RevertCommand = revert is null ? null : new AsyncRelayCommand(() => revert(this));
        OpenCommand = open is null ? null : new RelayCommand(open);
    }

    public string Code { get; }
    public string Title { get; }
    public string Description { get; }
    public string RiskLabel { get; }
    public int Total { get; }
    public bool IsManual { get; }
    public bool ShowActions => !IsManual;
    public AsyncRelayCommand? ApplyCommand { get; }
    public AsyncRelayCommand? RevertCommand { get; }
    public RelayCommand? OpenCommand { get; }

    public int Applied
    {
        get => _applied;
        set
        {
            if (!Set(ref _applied, value)) return;
            OnPropertyChanged(nameof(CountLabel));
            OnPropertyChanged(nameof(ProgressLabel));
        }
    }

    public string CountLabel => IsManual ? "Selección manual" : $"{Applied} de {Total} aplicados";
    public string ProgressLabel => IsManual || Total == 0 ? string.Empty : $"{Applied * 100 / Total} %";
}

/// <summary>
/// Perfiles de aplicación y modo inteligente. Las recomendaciones se explican y se aceptan
/// una a una: nada se aplica sin que el usuario lo confirme.
/// </summary>
public sealed class ProfilesViewModel : ObservableObject
{
    private readonly ITweakEngine _engine;
    private readonly ConfirmationService _confirmation;
    private readonly IHardwareDetector _detector;
    private readonly MainViewModel _main;
    private readonly UserSettingsStore _settingsStore;
    private readonly ILogger<ProfilesViewModel> _logger;

    private HardwareSnapshot? _hardware;
    private IReadOnlyList<TweakStatus> _statuses = [];
    private string _status = "Elige un perfil o revisa las recomendaciones para este equipo.";
    private string _progressText = string.Empty;
    private bool _isBusy;
    private double _progressValue;
    private double _progressMaximum = 1;

    public ProfilesViewModel(ITweakEngine engine, ConfirmationService confirmation, IHardwareDetector detector,
        MainViewModel main, UserSettingsStore settingsStore, ILogger<ProfilesViewModel> logger)
    {
        _engine = engine;
        _confirmation = confirmation;
        _detector = detector;
        _main = main;
        _settingsStore = settingsStore;
        _logger = logger;

        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None), () => !IsBusy);
    }

    public ObservableCollection<ProfileCardViewModel> Cards { get; } = [];
    public ObservableCollection<BundleCardViewModel> SpecialCards { get; } = [];
    public ObservableCollection<BundleCardViewModel> CapacityCards { get; } = [];
    public ObservableCollection<RecommendationViewModel> Recommendations { get; } = [];

    public AsyncRelayCommand RefreshCommand { get; }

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

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    public double ProgressValue
    {
        get => _progressValue;
        private set => Set(ref _progressValue, value);
    }

    public double ProgressMaximum
    {
        get => _progressMaximum;
        private set => Set(ref _progressMaximum, value);
    }

    public bool HasRecommendations => Recommendations.Count > 0;

    public async Task LoadAsync(CancellationToken ct)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Status = "Leyendo hardware y estado de los ajustes…";

            _hardware = await _detector.DetectAsync(ct).ConfigureAwait(true);
            _statuses = await _engine.GetAllStatusesAsync(ct).ConfigureAwait(true);

            BuildCards();
            BuildBundles();
            BuildRecommendations();
            Status = $"{_statuses.Count} ajustes analizados · {Recommendations.Count} recomendaciones para este equipo.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al preparar los perfiles.");
            Status = $"No se pudieron preparar los perfiles: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void BuildCards()
    {
        Cards.Clear();

        AddCard(TweakProfile.Balanced, "EQUILIBRADO",
            "Ajustes seguros que ordenan el sistema sin cambiar tu forma de usarlo. Punto de partida recomendado.", "Riesgo bajo");
        AddCard(TweakProfile.Gaming, "GAMING",
            "Todo lo que ayuda a jugar: latencia, segundo plano y respuesta del sistema. No toca protecciones.", "Riesgo bajo y moderado");
        AddCard(TweakProfile.Competitive, "COMPETITIVO",
            "Respuesta y entrada al mínimo. Pensado para equipos de sobremesa y sesiones cortas.", "Riesgo moderado");
        AddCard(TweakProfile.Performance, "RENDIMIENTO",
            "Máxima potencia y menos funciones en segundo plano. Más consumo y más calor.", "Riesgo moderado y alto");

        void AddCard(TweakProfile profile, string title, string description, string risk)
        {
            var tweaks = _statuses.Where(s => s.Definition.Profiles.Contains(profile)).ToList();
            var card = new ProfileCardViewModel(profile, title, description, risk, tweaks.Count, ApplyProfileAsync, RevertProfileAsync)
            {
                Applied = tweaks.Count(s => s.State == ApplyState.Applied)
            };

            Cards.Add(card);
        }
    }


    private void BuildBundles()
    {
        SpecialCards.Clear();
        CapacityCards.Clear();

        var silent = _statuses.Where(IsSilentCandidate).ToList();
        SpecialCards.Add(new BundleCardViewModel(
            "SILENT",
            "SILENCIOSO",
            "Menos consumo y menos trabajo en segundo plano. No cambia la curva del ventilador: eso se ajusta en Refrigeración.",
            "Riesgo bajo",
            silent.Count,
            ApplyBundleAsync,
            RevertBundleAsync)
        {
            Applied = silent.Count(s => s.State == ApplyState.Applied)
        });

        SpecialCards.Add(new BundleCardViewModel(
            "CUSTOM",
            "PERSONALIZADO",
            "Elige los ajustes uno a uno en la biblioteca. Cada uno se aplica por separado, con su propio respaldo y reversión.",
            "Tú decides",
            0,
            null,
            null,
            () => _main.SelectedIndex = 1));

        AddCapacity("ULTRA LOW-END", "Equipo muy básico",
            "Solo ajustes seguros de respuesta, memoria y arranque. Pensado para 2 núcleos y 4 GB.",
            "Riesgo bajo",
            s => s.Definition.Risk <= RiskLevel.Low && s.Definition.Category is
                TweakCategory.WindowsResponsiveness or TweakCategory.BackgroundProcesses or
                TweakCategory.StartupOptimization or TweakCategory.RamOptimization or TweakCategory.Privacy);

        AddCapacity("LOW-END", "Equipo básico",
            "El perfil equilibrado limitado a cambios de bajo impacto. Nada que pueda romper funciones.",
            "Riesgo bajo",
            s => s.Definition.Risk <= RiskLevel.Low && s.Definition.Profiles.Contains(TweakProfile.Balanced));

        AddCapacity("OLD PC", "Equipo antiguo",
            "Mantenimiento de disco, arranque y respuesta para equipos con HDD o poca memoria.",
            "Riesgo bajo y moderado",
            s => s.Definition.Risk <= RiskLevel.Low && s.Definition.Category is
                TweakCategory.DiskOptimization or TweakCategory.HddOptimization or
                TweakCategory.SystemMaintenance or TweakCategory.StartupOptimization);

        AddCapacity("OFFICE PC", "Oficina",
            "Menos avisos, menos telemetría y menos procesos de fondo para trabajar sin distracciones.",
            "Riesgo bajo",
            s => s.Definition.Risk <= RiskLevel.Low && s.Definition.Category is
                TweakCategory.Privacy or TweakCategory.WindowsDebloat or
                TweakCategory.BackgroundProcesses or TweakCategory.WindowsResponsiveness);

        AddCapacity("LAPTOP LOW SPEC", "Portátil básico",
            "Energía y segundo plano controlados. En equipos sin batería se aplican solo los ajustes compatibles.",
            "Riesgo bajo",
            s => s.Definition.Risk <= RiskLevel.Low && s.Definition.Category is
                TweakCategory.PowerManagement or TweakCategory.LaptopOptimization or
                TweakCategory.BackgroundProcesses);

        AddCapacity("BUDGET GAMING", "Gaming económico",
            "Base Gaming sin ajustes agresivos: latencia y fondo, manteniendo estabilidad.",
            "Riesgo bajo y moderado",
            s => s.Definition.Profiles.Contains(TweakProfile.Gaming) && s.Definition.Risk <= RiskLevel.Moderate);

        AddCapacity("MID-RANGE", "Gama media",
            "Gaming más ajustes de rendimiento moderados. Equilibrio entre latencia y consumo.",
            "Riesgo bajo y moderado",
            s => (s.Definition.Profiles.Contains(TweakProfile.Gaming) || s.Definition.Profiles.Contains(TweakProfile.Performance)) &&
                 s.Definition.Risk <= RiskLevel.Moderate);

        AddCapacity("HIGH-END", "Alto rendimiento",
            "Perfil de rendimiento completo con riesgo moderado; los ajustes de riesgo alto quedan fuera.",
            "Riesgo moderado",
            s => s.Definition.Profiles.Contains(TweakProfile.Performance) && s.Definition.Risk <= RiskLevel.Moderate);

        AddCapacity("COMPETITIVE GAMING", "Gaming competitivo",
            "Respuesta y entrada, con los ajustes moderados del perfil competitivo.",
            "Riesgo moderado",
            s => s.Definition.Profiles.Contains(TweakProfile.Competitive) && s.Definition.Risk <= RiskLevel.Moderate);

        AddCapacity("EXTREME PERFORMANCE", "Rendimiento extremo",
            "Unión de rendimiento y competitivo, incluidos los ajustes avanzados. Requiere confirmación y reinicio cuando corresponda.",
            "Riesgo alto",
            s => (s.Definition.Profiles.Contains(TweakProfile.Performance) ||
                  s.Definition.Profiles.Contains(TweakProfile.Competitive)) &&
                 s.Definition.Risk <= RiskLevel.High);

        void AddCapacity(string code, string title, string description, string risk, Func<TweakStatus, bool> predicate)
        {
            var matches = _statuses.Where(predicate).ToList();
            CapacityCards.Add(new BundleCardViewModel(
                code, title, description, risk, matches.Count,
                ApplyBundleAsync, RevertBundleAsync)
            {
                Applied = matches.Count(s => s.State == ApplyState.Applied)
            });
        }
    }

    private static bool IsSilentCandidate(TweakStatus status) =>
        status.Definition.Risk <= RiskLevel.Low && status.Definition.Category is
            TweakCategory.PowerManagement or TweakCategory.BackgroundProcesses or
            TweakCategory.WindowsPerformance or TweakCategory.WindowsResponsiveness or
            TweakCategory.SystemMaintenance or TweakCategory.StartupOptimization;

    private async Task ApplyBundleAsync(BundleCardViewModel card)
    {
        if (IsBusy) return;

        var pending = _statuses
            .Where(s => MatchesBundle(card, s) && s.IsCompatible && s.State != ApplyState.Applied)
            .Select(s => s.Definition)
            .ToList();

        if (pending.Count == 0)
        {
            Status = $"El conjunto {card.Title} ya está aplicado o no tiene ajustes compatibles.";
            return;
        }

        if (!_confirmation.ConfirmApply(pending,
                $"Conjunto: {card.Title}{Environment.NewLine}Se aplicarán {pending.Count} ajustes compatibles."))
        {
            Status = "Conjunto cancelado. No se ha modificado nada.";
            return;
        }

        IsBusy = true;
        ProgressMaximum = pending.Count;
        ProgressValue = 0;
        var applied = 0;
        var failed = 0;

        try
        {
            for (var i = 0; i < pending.Count; i++)
            {
                ProgressText = $"{card.Title} · {pending[i].Name} ({i + 1}/{pending.Count})";
                ProgressValue = i + 1;
                var report = await _engine.ApplyAsync(pending[i].Id, CancellationToken.None).ConfigureAwait(true);
                if (report.Success) applied++; else failed++;
            }

            Status = $"{card.Title}: {applied} aplicados · {failed} con error.";
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al aplicar el conjunto {Bundle}.", card.Title);
            Status = $"No se pudo completar {card.Title}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RevertBundleAsync(BundleCardViewModel card)
    {
        if (IsBusy) return;

        var applied = _statuses
            .Where(s => MatchesBundle(card, s) && s.State == ApplyState.Applied)
            .Select(s => s.Definition)
            .ToList();

        if (applied.Count == 0)
        {
            Status = $"No hay ajustes aplicados del conjunto {card.Title}.";
            return;
        }

        if (!_confirmation.ConfirmRevert(applied, $"Deshacer el conjunto {card.Title}: {applied.Count} ajustes."))
        {
            Status = "Reversión cancelada.";
            return;
        }

        IsBusy = true;
        ProgressMaximum = applied.Count;
        ProgressValue = 0;
        var restored = 0;
        var failed = 0;

        try
        {
            for (var i = 0; i < applied.Count; i++)
            {
                ProgressText = $"{card.Title} · deshaciendo {applied[i].Name} ({i + 1}/{applied.Count})";
                ProgressValue = i + 1;
                var report = await _engine.RevertAsync(applied[i].Id, CancellationToken.None).ConfigureAwait(true);
                if (report.Success) restored++; else failed++;
            }

            Status = $"{card.Title}: {restored} restaurados · {failed} con error.";
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al revertir el conjunto {Bundle}.", card.Title);
            Status = $"No se pudo deshacer {card.Title}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool MatchesBundle(BundleCardViewModel card, TweakStatus status) => card.Code switch
    {
        "SILENT" => IsSilentCandidate(status),
        "ULTRA LOW-END" => status.Definition.Risk <= RiskLevel.Low && status.Definition.Category is
            TweakCategory.WindowsResponsiveness or TweakCategory.BackgroundProcesses or
            TweakCategory.StartupOptimization or TweakCategory.RamOptimization or TweakCategory.Privacy,
        "LOW-END" => status.Definition.Risk <= RiskLevel.Low && status.Definition.Profiles.Contains(TweakProfile.Balanced),
        "OLD PC" => status.Definition.Risk <= RiskLevel.Low && status.Definition.Category is
            TweakCategory.DiskOptimization or TweakCategory.HddOptimization or
            TweakCategory.SystemMaintenance or TweakCategory.StartupOptimization,
        "OFFICE PC" => status.Definition.Risk <= RiskLevel.Low && status.Definition.Category is
            TweakCategory.Privacy or TweakCategory.WindowsDebloat or
            TweakCategory.BackgroundProcesses or TweakCategory.WindowsResponsiveness,
        "LAPTOP LOW SPEC" => status.Definition.Risk <= RiskLevel.Low && status.Definition.Category is
            TweakCategory.PowerManagement or TweakCategory.LaptopOptimization or TweakCategory.BackgroundProcesses,
        "BUDGET GAMING" => status.Definition.Profiles.Contains(TweakProfile.Gaming) && status.Definition.Risk <= RiskLevel.Moderate,
        "MID-RANGE" => (status.Definition.Profiles.Contains(TweakProfile.Gaming) ||
                        status.Definition.Profiles.Contains(TweakProfile.Performance)) &&
                       status.Definition.Risk <= RiskLevel.Moderate,
        "HIGH-END" => status.Definition.Profiles.Contains(TweakProfile.Performance) && status.Definition.Risk <= RiskLevel.Moderate,
        "COMPETITIVE GAMING" => status.Definition.Profiles.Contains(TweakProfile.Competitive) && status.Definition.Risk <= RiskLevel.Moderate,
        "EXTREME PERFORMANCE" => (status.Definition.Profiles.Contains(TweakProfile.Performance) ||
                                   status.Definition.Profiles.Contains(TweakProfile.Competitive)) &&
                                  status.Definition.Risk <= RiskLevel.High,
        _ => false
    };

    private void BuildRecommendations()
    {
        Recommendations.Clear();
        if (_hardware is null) return;

        var settings = _settingsStore.Load();
        var dismissed = new HashSet<string>(settings.DismissedRecommendations, StringComparer.Ordinal);
        var build = _hardware.Os.BuildNumber.HasValue ? _hardware.Os.BuildNumber.Value : 0;
        var ramGb = _hardware.TotalMemoryBytes.HasValue ? _hardware.TotalMemoryBytes.Value / 1024d / 1024d / 1024d : 0;

        var rules = new (string Id, bool Applies, string Reason, string Rating)[]
        {
            ("gaming.game-dvr-off", true,
                "La grabación en segundo plano de Game DVR consume GPU y disco mientras juegas.",
                _hardware.Gpus.Count > 0 ? "MUY RECOMENDADO" : "RECOMENDADO"),
            ("perf.sysmain-off", _hardware.SystemDiskIsSsd,
                "SysMain está pensado para discos mecánicos; en un SSD no aporta y ocupa memoria.",
                "RECOMENDADO"),
            ("mem.large-system-cache", ramGb >= 15.5,
                $"Con {ramGb:0} GB de RAM hay margen para ampliar la caché del sistema y acelerar cargas repetidas.",
                "RECOMENDADO"),
            ("power.processor-max-100", !_hardware.HasBattery,
                "Es un equipo de sobremesa: no hay motivo para recortar la frecuencia máxima del procesador.",
                "RECOMENDADO"),
            ("net.tcp1323-opts", true,
                "El escalado de ventana TCP mejora la velocidad en conexiones con latencia, como los juegos en línea.",
                "OPCIONAL"),
            ("priv.telemetry-policy", true,
                "Reduce el tráfico de telemetría sin afectar a Windows Update ni a Defender.",
                "RECOMENDADO"),
            ("competitive.timer-resolution", true,
                "Permite que los juegos pidan un temporizador de 0,5 ms sin forzarlo en todo el sistema.",
                "RECOMENDADO"),
            ("gpu.flip-model", _hardware.PrimaryGpuVendor is GpuVendor.Nvidia or GpuVendor.Amd,
                "En DirectX 11 reduce el retraso entre el fotograma y su presentación en pantalla.",
                _hardware.Gpus.Count > 0 ? "MUY RECOMENDADO" : "OPCIONAL"),
            ("sys.taskbar-left", build >= 22000,
                "Evita que los iconos de la barra de tareas se muevan cada vez que abres una aplicación.",
                "OPCIONAL"),
            ("debloat.copilot", build >= 22000,
                "En Windows 11 Copilot añade procesos en segundo plano que no aportan nada a juegos ni a trabajo.",
                "OPCIONAL")
        };

        foreach (var rule in rules)
        {
            if (!rule.Applies || dismissed.Contains(rule.Id)) continue;

            var status = _statuses.FirstOrDefault(s => s.Definition.Id == rule.Id);
            if (status is null || !status.IsCompatible || status.State == ApplyState.Applied) continue;

            Recommendations.Add(new RecommendationViewModel(status.Definition, rule.Reason, rule.Rating,
                ApplyRecommendationAsync, DismissRecommendation));
            if (Recommendations.Count >= 8) break;
        }

        OnPropertyChanged(nameof(HasRecommendations));
    }

    private async Task ApplyProfileAsync(ProfileCardViewModel card)
    {
        if (IsBusy) return;

        var pending = _statuses
            .Where(s => s.Definition.Profiles.Contains(card.Profile) && s.IsCompatible && s.State != ApplyState.Applied)
            .Select(s => s.Definition)
            .ToList();

        if (pending.Count == 0)
        {
            Status = $"El perfil {card.Title} ya está aplicado en este equipo.";
            return;
        }

        var detail = $"Perfil: {card.Title}" + Environment.NewLine +
                     $"Se aplicarán {pending.Count} ajustes compatibles. Los no compatibles se omiten.";

        if (!_confirmation.ConfirmApply(pending, detail))
        {
            Status = "Perfil cancelado. No se ha modificado nada.";
            return;
        }

        IsBusy = true;
        ProgressMaximum = pending.Count;
        ProgressValue = 0;

        var progress = new Progress<TweakProgress>(p =>
        {
            ProgressText = $"{p.Phase} · {p.TweakName} ({p.Index}/{p.Total})";
            ProgressValue = p.Index;
        });

        try
        {
            var report = await _engine.ApplyProfileAsync(card.Profile, progress, CancellationToken.None);
            Status = $"Perfil {card.Title}: {report.Applied} aplicados · {report.Failed} con error · {report.Skipped} omitidos." +
                     (report.RestartRequired ? " Algunos ajustes requieren reiniciar." : string.Empty);
            await LoadAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al aplicar el perfil {Profile}", card.Profile);
            Status = $"No se pudo aplicar el perfil: {ex.Message}";
        }
        finally
        {
            ProgressText = string.Empty;
            IsBusy = false;
        }
    }

    private async Task RevertProfileAsync(ProfileCardViewModel card)
    {
        if (IsBusy) return;

        var applied = _statuses
            .Where(s => s.Definition.Profiles.Contains(card.Profile) && s.State == ApplyState.Applied)
            .Select(s => s.Definition)
            .ToList();

        if (applied.Count == 0)
        {
            Status = $"El perfil {card.Title} no tiene ajustes aplicados.";
            return;
        }

        if (!_confirmation.ConfirmRevert(applied, $"Se restaurarán los {applied.Count} ajustes del perfil {card.Title}."))
        {
            Status = "Reversión cancelada.";
            return;
        }

        IsBusy = true;
        ProgressMaximum = applied.Count;
        var reverted = 0;

        try
        {
            for (var i = 0; i < applied.Count; i++)
            {
                ProgressText = $"Restaurando {i + 1} de {applied.Count} · {applied[i].Name}";
                ProgressValue = i;
                try
                {
                    var report = await _engine.RevertAsync(applied[i].Id, CancellationToken.None);
                    if (report.Success) reverted++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error revirtiendo {Tweak}", applied[i].Id);
                }
            }

            Status = $"Perfil {card.Title}: {reverted} ajustes restaurados.";
            await LoadAsync(CancellationToken.None);
        }
        finally
        {
            ProgressText = string.Empty;
            IsBusy = false;
        }
    }

    private async Task ApplyRecommendationAsync(RecommendationViewModel recommendation)
    {
        if (IsBusy) return;

        if (!_confirmation.ConfirmApply([recommendation.Tweak], recommendation.Reason))
        {
            Status = "Recomendación cancelada.";
            return;
        }

        IsBusy = true;
        try
        {
            var report = await _engine.ApplyAsync(recommendation.Tweak.Id, CancellationToken.None);
            Status = $"{recommendation.Name}: {report.Summary}";
            await LoadAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            Status = $"No se pudo aplicar: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void DismissRecommendation(RecommendationViewModel recommendation)
    {
        var settings = _settingsStore.Load();
        if (!settings.DismissedRecommendations.Contains(recommendation.Tweak.Id))
        {
            settings.DismissedRecommendations.Add(recommendation.Tweak.Id);
            _settingsStore.Save(settings);
        }

        Recommendations.Remove(recommendation);
        OnPropertyChanged(nameof(HasRecommendations));
        Status = $"Recomendación descartada: {recommendation.Name}. Puedes aplicarla manualmente desde Optimizar.";
    }
}