using System.Collections.ObjectModel;
using CloudModz.App.Mvvm;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Security;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

/// <summary>Perfil real del catálogo con su recuento medido en este equipo.</summary>
public sealed class QuickProfileOption : ObservableObject
{
    private readonly Action<QuickProfileOption> _select;
    private bool _isSelected;

    public QuickProfileOption(TweakProfile profile, string name, string description, int applied, int compatible,
        Action<QuickProfileOption> select)
    {
        Profile = profile;
        Name = name;
        Description = description;
        Applied = applied;
        Compatible = compatible;
        _select = select;
        SelectCommand = new RelayCommand(() => _select(this));
    }

    public TweakProfile Profile { get; }
    public string Name { get; }
    public string Description { get; }
    public int Applied { get; }
    public int Compatible { get; }
    public string CountLabel => $"{Applied} de {Compatible} aplicados";
    public RelayCommand SelectCommand { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }
}

/// <summary>Aplicación de un perfil completo con progreso real y resultado verificable.</summary>
public sealed class QuickOptimizationViewModel : ObservableObject
{
    private readonly ITweakEngine _engine;
    private readonly ILogger<QuickOptimizationViewModel> _logger;
    private QuickProfileOption? _selected;
    private string _status = "Elige un perfil y revisa cuántos ajustes son compatibles.";
    private string _progressText = string.Empty;
    private double _progressValue;
    private double _progressMaximum = 1;
    private bool _isBusy;
    private bool _isLoading;
    private bool _hasResult;
    private string _resultTitle = string.Empty;
    private string _resultDetail = string.Empty;
    private bool _resultSuccess;

    public QuickOptimizationViewModel(ITweakEngine engine, ILogger<QuickOptimizationViewModel> logger)
    {
        _engine = engine;
        _logger = logger;
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => !IsBusy && Selected is not null);
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None), () => !IsBusy);
    }

    public ObservableCollection<QuickProfileOption> Profiles { get; } = [];
    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }

    public string[] SafetyNotes { get; } =
    [
        "Se comprueba la compatibilidad de cada ajuste antes de tocarlo.",
        "Cada cambio queda en el historial y se puede revertir por separado.",
        "Los ajustes de riesgo alto nunca se aplican sin confirmación expresa."
    ];

    public QuickProfileOption? Selected
    {
        get => _selected;
        private set
        {
            if (!Set(ref _selected, value)) return;
            foreach (var option in Profiles) option.IsSelected = ReferenceEquals(option, value);
            OnPropertyChanged(nameof(SelectedName));
            OnPropertyChanged(nameof(SelectedDescription));
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(CanApply));
            ApplyCommand.RaiseCanExecuteChanged();
        }
    }

    public string SelectedName => Selected?.Name ?? "Sin perfil";
    public string SelectedDescription => Selected?.Description ?? "Selecciona un perfil para continuar.";
    public string SelectedCount => Selected?.CountLabel ?? string.Empty;
    public bool CanApply => Selected is not null && !IsBusy;
    public bool IsElevated => Elevation.IsElevated;
    public string ElevationText => IsElevated
        ? "Permisos de administrador disponibles."
        : "Sin permisos de administrador: los ajustes que los requieren se omitirán y se informará de ello.";

    public string Status { get => _status; private set => Set(ref _status, value); }
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public double ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }
    public double ProgressMaximum { get => _progressMaximum; private set => Set(ref _progressMaximum, value); }
    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public bool HasResult { get => _hasResult; private set => Set(ref _hasResult, value); }
    public string ResultTitle { get => _resultTitle; private set => Set(ref _resultTitle, value); }
    public string ResultDetail { get => _resultDetail; private set => Set(ref _resultDetail, value); }
    public bool ResultSuccess { get => _resultSuccess; private set => Set(ref _resultSuccess, value); }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            OnPropertyChanged(nameof(CanApply));
            ApplyCommand.RaiseCanExecuteChanged();
            RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    public async Task LoadAsync(CancellationToken ct)
    {
        if (IsBusy) return;
        IsLoading = true;
        try
        {
            var statuses = await _engine.GetAllStatusesAsync(ct);
            var previous = Selected?.Profile ?? TweakProfile.Balanced;
            Profiles.Clear();
            AddProfile(TweakProfile.Balanced, "Equilibrado",
                "Mejoras seguras de uso diario, sin sacrificar estabilidad ni funciones del sistema.", statuses);
            AddProfile(TweakProfile.Gaming, "Gaming",
                "Reduce latencia y prioriza la respuesta del juego sin desactivar protecciones esenciales.", statuses);
            AddProfile(TweakProfile.Competitive, "Competitivo",
                "Ajustes agresivos para máxima respuesta; revisa cada cambio antes de aplicarlo.", statuses);
            AddProfile(TweakProfile.Performance, "Rendimiento",
                "El conjunto más amplio de ajustes de rendimiento; algunos requieren reinicio.", statuses);
            Selected = Profiles.FirstOrDefault(p => p.Profile == previous) ?? Profiles.FirstOrDefault();
            Status = $"{statuses.Count} ajustes analizados · {statuses.Count(s => s.IsCompatible)} compatibles con este equipo.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudieron cargar los perfiles rápidos.");
            Status = $"No se pudo leer el catálogo: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void AddProfile(TweakProfile profile, string name, string description,
        IReadOnlyList<TweakStatus> statuses)
    {
        var members = statuses.Where(s => s.Definition.Profiles.Contains(profile)).ToList();
        var applied = members.Count(s => s.State == ApplyState.Applied);
        var compatible = members.Count(s => s.IsCompatible);
        var option = new QuickProfileOption(profile, name, description, applied, compatible, Select);
        Profiles.Add(option);
    }

    private void Select(QuickProfileOption option) => Selected = option;

    private async Task ApplyAsync()
    {
        if (IsBusy || Selected is null) return;

        IsBusy = true;
        HasResult = false;
        ProgressMaximum = Math.Max(1, Selected.Compatible);
        ProgressValue = 0;
        ProgressText = $"Preparando el perfil {Selected.Name}…";
        Status = "Aplicando cambios compatibles. No cierres la aplicación.";

        var progress = new Progress<TweakProgress>(p =>
        {
            ProgressText = $"{p.Phase} · {p.TweakName} ({p.Index}/{p.Total})";
            ProgressValue = p.Index;
        });

        try
        {
            var report = await _engine.ApplyProfileAsync(Selected.Profile, progress, CancellationToken.None);
            ResultSuccess = report.Failed == 0;
            ResultTitle = report.Failed == 0 ? "Perfil aplicado" : "Perfil aplicado con incidencias";
            ResultDetail = $"{report.Applied} aplicados · {report.Failed} con error · {report.Skipped} omitidos" +
                           (report.RestartRequired ? " · requiere reiniciar para completarse" : string.Empty);
            Status = $"Perfil {Selected.Name}: {report.Applied} de {report.Applied + report.Failed + report.Skipped} ajustes procesados.";
            HasResult = true;
            await RefreshCountsAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo aplicando el perfil {Profile}.", Selected.Profile);
            ResultSuccess = false;
            ResultTitle = "No se pudo completar";
            ResultDetail = ex.Message;
            HasResult = true;
            Status = $"Error al aplicar el perfil: {ex.Message}";
        }
        finally
        {
            ProgressText = string.Empty;
            IsBusy = false;
        }
    }

    private async Task RefreshCountsAsync()
    {
        try
        {
            var statuses = await _engine.GetAllStatusesAsync(CancellationToken.None);
            var selectedProfile = Selected?.Profile;
            Profiles.Clear();
            AddProfile(TweakProfile.Balanced, "Equilibrado",
                "Mejoras seguras de uso diario, sin sacrificar estabilidad ni funciones del sistema.", statuses);
            AddProfile(TweakProfile.Gaming, "Gaming",
                "Reduce latencia y prioriza la respuesta del juego sin desactivar protecciones esenciales.", statuses);
            AddProfile(TweakProfile.Competitive, "Competitivo",
                "Ajustes agresivos para máxima respuesta; revisa cada cambio antes de aplicarlo.", statuses);
            AddProfile(TweakProfile.Performance, "Rendimiento",
                "El conjunto más amplio de ajustes de rendimiento; algunos requieren reiniciar.", statuses);
            Selected = Profiles.FirstOrDefault(p => p.Profile == selectedProfile) ?? Profiles.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudieron refrescar los recuentos de perfiles.");
        }
    }
}