using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CloudModz.App.Mvvm;
using CloudModz.App.Services;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Security;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

/// <summary>Fila del catálogo: un ajuste real con su estado, su riesgo y su selección.</summary>
public sealed class TweakRowViewModel : ObservableObject
{
    private readonly ITweakEngine _engine;
    private readonly ConfirmationService _confirmation;
    private ApplyState _state;
    private bool _isBusy;
    private bool _isSelected;
    private bool _isDisabledByServer;
    private string _detail = string.Empty;

    public TweakRowViewModel(TweakDefinition tweak, TweakStatus status,
        ITweakEngine engine, ConfirmationService confirmation, Action? selectionChanged = null)
    {
        Tweak = tweak;
        _engine = engine;
        _confirmation = confirmation;
        _state = status.State;
        IsCompatible = status.IsCompatible;
        IncompatibilityReason = status.BlockReason ?? string.Empty;
        SelectionChanged = selectionChanged;

        _isDisabledByServer = ServerContentState.IsDisabled(tweak.Id);
        ToggleCommand = new AsyncRelayCommand(ToggleAsync, () => !IsBusy && IsCompatible && (!IsDisabledByServer || IsApplied));
    }

    public TweakDefinition Tweak { get; }
    public AsyncRelayCommand ToggleCommand { get; }
    public Action? SelectionChanged { get; }

    public string Name => Tweak.Name;
    public string Description => Tweak.Description;
    public string CategoryLabel => Tweak.CategoryLabel;
    public string Benefit => Tweak.ExpectedBenefit;
    public string RiskLabel => Tweak.RiskLabel;
    public string RiskKey => Tweak.Risk.ToString();
    public bool RequiresConfirmation => Tweak.RequiresExplicitConfirmation;
    public bool RequiresRestart => Tweak.RequiresRestart;
    public bool IsCompatible { get; }
    public string IncompatibilityReason { get; }
    public bool HasIncompatibility => !IsCompatible;
    public bool IsDisabledByServer
    {
        get => _isDisabledByServer;
        private set
        {
            if (!Set(ref _isDisabledByServer, value)) return;
            OnPropertyChanged(nameof(HasServerDisabled));
            OnPropertyChanged(nameof(StateLabel));
            ToggleCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasServerDisabled => IsDisabledByServer;

    public void RefreshServerDisabled() => IsDisabledByServer = ServerContentState.IsDisabled(Tweak.Id);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!Set(ref _isSelected, value)) return;
            SelectionChanged?.Invoke();
        }
    }

    public ApplyState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value)) return;
            OnPropertyChanged(nameof(IsApplied));
            OnPropertyChanged(nameof(StateLabel));
            ToggleCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsApplied => State == ApplyState.Applied;

    public string StateLabel => IsDisabledByServer
        ? "Desactivada por el servidor"
        : State switch
        {
            ApplyState.Applied => "Aplicado",
            ApplyState.Partial => "Parcial",
            ApplyState.NotApplied => "Sin aplicar",
            _ => "Desconocido"
        };

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            ToggleCommand.RaiseCanExecuteChanged();
        }
    }

    public string Detail
    {
        get => _detail;
        private set => Set(ref _detail, value);
    }

    public void SetState(ApplyState state) => State = state;

    public void SetDetail(string detail) => Detail = detail;

    private async Task ToggleAsync()
    {
        RefreshServerDisabled();
        if (!IsApplied && IsDisabledByServer)
        {
            Detail = "Esta optimización está desactivada por el servidor.";
            ToggleCommand.RaiseCanExecuteChanged();
            return;
        }

        if (!IsApplied && _confirmation.SkipApplyConfirmation && RequiresConfirmation)
        {
            // El riesgo alto se confirma siempre; el servicio ya lo impone.
        }

        if (!IsApplied && !_confirmation.ConfirmApply([Tweak], DescribeChanges()))
        {
            Detail = "Cancelado por el usuario.";
            return;
        }

        if (IsApplied && !_confirmation.ConfirmRevert([Tweak], "Se restaurarán los valores anteriores de este ajuste."))
        {
            Detail = "Reversión cancelada por el usuario.";
            return;
        }

        IsBusy = true;
        Detail = string.Empty;
        try
        {
            if (IsApplied)
            {
                var revert = await _engine.RevertAsync(Tweak.Id, CancellationToken.None);
                Detail = revert.Summary;
                if (revert.Success) State = ApplyState.NotApplied;
            }
            else
            {
                var apply = await _engine.ApplyAsync(Tweak.Id, CancellationToken.None);
                Detail = apply.Summary;
                State = apply.Success ? ApplyState.Applied : State;
                if (apply.Success && apply.RestartRequired) Detail += " Requiere reiniciar para completarse.";
            }
        }
        catch (Exception ex)
        {
            Detail = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private string DescribeChanges()
    {
        var lines = Tweak.Changes.Select(c => "· " + c.Title).ToList();
        if (Tweak.RequiresRestart) lines.Add("· Requiere reiniciar el equipo.");
        return string.Join(Environment.NewLine, lines);
    }
}

public sealed record CategoryOption(TweakCategory? Value, string Label, int Count);

public sealed class TweaksViewModel : ObservableObject
{
    private static readonly string[] StatusFilters = ["Todos", "Sin aplicar", "Aplicados", "No compatibles"];

    private readonly ITweakEngine _engine;
    private readonly ConfirmationService _confirmation;
    private readonly ILogger<TweaksViewModel> _logger;

    private TweakRowViewModel? _selected;
    private CategoryOption? _selectedCategory;
    private string _selectedStatus = "Todos";
    private string _searchText = string.Empty;
    private string _status = "Selecciona un ajuste para ver qué cambia exactamente antes de aplicarlo.";
    private string _preflightText = string.Empty;
    private string _progressText = string.Empty;
    private string _restartNotice = string.Empty;
    private bool _isLoading;
    private bool _isBusy;
    private double _progressValue;
    private double _progressMaximum = 1;
    private TweakCategory[] _focusCategories = [];
    private string _pageTitle = "Biblioteca de optimización";
    private string _pageSubtitle = "Cada ajuste es independiente, se aplica solo y se puede revertir por separado.";

    public TweaksViewModel(ITweakEngine engine, ConfirmationService confirmation, ILogger<TweaksViewModel> logger)
    {
        _engine = engine;
        _confirmation = confirmation;
        _logger = logger;

        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None), () => !IsBusy);
        SelectAllCommand = new RelayCommand(SelectAllVisible, () => !IsBusy && Visible.Count > 0);
        ClearSelectionCommand = new RelayCommand(ClearSelection, () => !IsBusy && SelectedCount > 0);
        ApplySelectedCommand = new AsyncRelayCommand(ApplySelectedAsync, () => !IsBusy && SelectedCount > 0);
        RevertSelectedCommand = new AsyncRelayCommand(RevertSelectedAsync, () => !IsBusy && SelectedCount > 0);
        DismissRestartCommand = new RelayCommand(() => RestartNotice = string.Empty, () => RestartNotice.Length > 0);
        RebootNowCommand = new RelayCommand(RebootNow, () => RestartNotice.Length > 0 && !IsBusy);
        ClearFocusCommand = new RelayCommand(ClearFocus, () => IsFocused);
    }

    public ObservableCollection<TweakRowViewModel> All { get; } = [];
    public ObservableCollection<TweakRowViewModel> Visible { get; } = [];
    public ObservableCollection<CategoryOption> Categories { get; } = [];
    public ObservableCollection<string> Statuses { get; } = new(StatusFilters);

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public AsyncRelayCommand ApplySelectedCommand { get; }
    public AsyncRelayCommand RevertSelectedCommand { get; }
    public RelayCommand DismissRestartCommand { get; }
    public RelayCommand RebootNowCommand { get; }
    public RelayCommand ClearFocusCommand { get; }

    public string PageTitle { get => _pageTitle; private set => Set(ref _pageTitle, value); }
    public string PageSubtitle { get => _pageSubtitle; private set => Set(ref _pageSubtitle, value); }
    public bool IsFocused => _focusCategories.Length > 0;
    public string FocusScope
    {
        get
        {
            if (_focusCategories.Length == 0) return string.Empty;

            var labels = All.Where(r => _focusCategories.Contains(r.Tweak.Category))
                .Select(r => r.CategoryLabel)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return labels.Count switch
            {
                0 => string.Empty,
                <= 4 => string.Join(" · ", labels),
                _ => $"{labels.Count} categorías"
            };
        }
    }
    public int FocusCount => Visible.Count;
    public string FocusLabel => !IsFocused
        ? string.Empty
        : string.IsNullOrWhiteSpace(FocusScope) ? PageTitle : FocusScope;

    /// <summary>Abre la biblioteca acotada a una sección (Red, Windows…) sin duplicar la vista.</summary>
    public void SetFocus(string title, string subtitle, params TweakCategory[] categories)
    {
        _focusCategories = categories ?? [];
        PageTitle = title;
        PageSubtitle = subtitle;
        _searchText = string.Empty;
        _selectedStatus = "Todos";
        _selectedCategory = Categories.FirstOrDefault();
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(SelectedStatus));
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(IsFocused));
        OnPropertyChanged(nameof(FocusScope));
        OnPropertyChanged(nameof(FocusLabel));
        ClearFocusCommand.RaiseCanExecuteChanged();
        ApplyFilter();
    }

    public void ClearFocus()
    {
        _focusCategories = [];
        PageTitle = "Biblioteca de optimización";
        PageSubtitle = "Cada ajuste es independiente, se aplica solo y se puede revertir por separado.";
        _selectedCategory = Categories.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(IsFocused));
        OnPropertyChanged(nameof(FocusScope));
        OnPropertyChanged(nameof(FocusLabel));
        ClearFocusCommand.RaiseCanExecuteChanged();
        ApplyFilter();
    }

    public TweakRowViewModel? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            _ = LoadPreflightAsync(value);
        }
    }

    public CategoryOption? SelectedCategory
    {
        get => _selectedCategory;
        set { if (Set(ref _selectedCategory, value)) ApplyFilter(); }
    }

    public string SelectedStatus
    {
        get => _selectedStatus;
        set { if (Set(ref _selectedStatus, value)) ApplyFilter(); }
    }

    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) ApplyFilter(); }
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public string PreflightText
    {
        get => _preflightText;
        private set => Set(ref _preflightText, value);
    }

    public string ProgressText
    {
        get => _progressText;
        private set => Set(ref _progressText, value);
    }

    public string RestartNotice
    {
        get => _restartNotice;
        private set
        {
            if (!Set(ref _restartNotice, value)) return;
            DismissRestartCommand.RaiseCanExecuteChanged();
            RebootNowCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            RefreshCommand.RaiseCanExecuteChanged();
            SelectAllCommand.RaiseCanExecuteChanged();
            ClearSelectionCommand.RaiseCanExecuteChanged();
            ApplySelectedCommand.RaiseCanExecuteChanged();
            RevertSelectedCommand.RaiseCanExecuteChanged();
            RebootNowCommand.RaiseCanExecuteChanged();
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

    public int SelectedCount => All.Count(r => r.IsSelected);

    public string SelectionSummary => SelectedCount == 0
        ? "Ningún ajuste seleccionado"
        : SelectedCount == 1 ? "1 ajuste seleccionado" : $"{SelectedCount} ajustes seleccionados";

    public bool IsElevated => Elevation.IsElevated;

    public async Task LoadAsync(CancellationToken ct)
    {
        IsLoading = true;
        try
        {
            Status = "Leyendo el estado real de cada ajuste…";
            var statuses = await _engine.GetAllStatusesAsync(ct);

            All.Clear();
            foreach (var status in statuses)
            {
                All.Add(new TweakRowViewModel(status.Definition, status, _engine, _confirmation, OnSelectionChanged));
            }

            foreach (var row in All) row.RefreshServerDisabled();

            var previousCategory = SelectedCategory?.Value;
            Categories.Clear();
            Categories.Add(new CategoryOption(null, $"Todas ({All.Count})", All.Count));
            foreach (var group in All.GroupBy(r => r.Tweak.Category).OrderBy(g => (int)g.Key))
            {
                Categories.Add(new CategoryOption(group.Key, $"{group.First().CategoryLabel} ({group.Count()})", group.Count()));
            }

            SelectedCategory = Categories.FirstOrDefault(c => c.Value == previousCategory) ?? Categories[0];

            ApplyFilter();
            Status = $"{All.Count} ajustes · {All.Count(r => r.IsApplied)} aplicados · {All.Count(r => !r.IsCompatible)} no compatibles con este equipo.";
            OnSelectionChanged();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al cargar los ajustes.");
            Status = $"No se pudieron leer los ajustes: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectionSummary));
        ClearSelectionCommand.RaiseCanExecuteChanged();
        ApplySelectedCommand.RaiseCanExecuteChanged();
        RevertSelectedCommand.RaiseCanExecuteChanged();
    }

    private void SelectAllVisible()
    {
        foreach (var row in Visible.Where(r => r.IsCompatible && !r.IsDisabledByServer)) row.IsSelected = true;
        Status = $"Seleccionados {SelectedCount} ajustes compatibles de esta vista.";
    }

    private void ClearSelection()
    {
        foreach (var row in All) row.IsSelected = false;
        Status = "Selección vacía.";
    }

    private void ApplyFilter()
    {
        Visible.Clear();
        foreach (var row in All)
        {
            if (_focusCategories.Length > 0 && !_focusCategories.Contains(row.Tweak.Category)) continue;
            if (SelectedCategory?.Value is { } category && row.Tweak.Category != category) continue;

            if (SelectedStatus == "Sin aplicar" && row.IsApplied) continue;
            if (SelectedStatus == "Aplicados" && !row.IsApplied) continue;
            if (SelectedStatus == "No compatibles" && row.IsCompatible) continue;

            if (!string.IsNullOrWhiteSpace(SearchText)
                && !row.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                && !row.Benefit.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                && !row.Description.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                && !row.CategoryLabel.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Visible.Add(row);
        }
        OnPropertyChanged(nameof(FocusCount));
        OnPropertyChanged(nameof(FocusLabel));
    }

    private async Task LoadPreflightAsync(TweakRowViewModel? row)
    {
        if (row is null)
        {
            PreflightText = string.Empty;
            return;
        }

        try
        {
            var preflight = await _engine.PreflightAsync(row.Tweak.Id, CancellationToken.None);
            var lines = new List<string>();

            if (!preflight.CanApply) lines.Add("NO COMPATIBLE: " + preflight.BlockReason);
            if (preflight.RequiresElevation && !Elevation.IsElevated) lines.Add("Requiere permisos de administrador.");

            lines.Add("Cambios que se harán:");
            foreach (var change in preflight.Changes) lines.Add($"  · {change.Title}   (actual: {change.CurrentState})");

            if (preflight.Definition.RequiresRestart) lines.Add("Requiere reiniciar el equipo.");
            lines.Add($"Riesgo: {preflight.Definition.RiskLabel}");
            lines.Add($"Categoría: {preflight.Definition.CategoryLabel}");

            PreflightText = string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            PreflightText = $"No se pudo preparar la vista previa: {ex.Message}";
        }
    }

    private async Task ApplySelectedAsync()
    {
        foreach (var row in All) row.RefreshServerDisabled();
        var targets = All.Where(r => r.IsSelected && r.IsCompatible && !r.IsApplied && !r.IsDisabledByServer).ToList();
        if (targets.Count == 0)
        {
            Status = "Los ajustes seleccionados ya están aplicados, no son compatibles o están desactivados por el servidor.";
            return;
        }

        var detail = BuildDetail(targets);
        if (!_confirmation.ConfirmApply(targets.Select(r => r.Tweak).ToList(), detail))
        {
            Status = "Aplicación cancelada. No se ha modificado nada.";
            return;
        }

        IsBusy = true;
        ProgressMaximum = targets.Count;
        ProgressValue = 0;

        var applied = 0;
        var failed = 0;
        var restarts = new List<string>();
        var problems = new List<string>();

        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var row = targets[i];
                ProgressText = $"Aplicando {i + 1} de {targets.Count} · {row.Name}";
                ProgressValue = i;

                try
                {
                    var report = await _engine.ApplyAsync(row.Tweak.Id, CancellationToken.None);
                    row.SetDetail(report.Summary);
                    row.SetState(report.Success ? ApplyState.Applied : ApplyState.Partial);

                    if (report.Success)
                    {
                        applied++;
                        if (report.RestartRequired) restarts.Add(row.Name);
                    }
                    else
                    {
                        failed++;
                        problems.Add($"{row.Name}: {report.Summary}");
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    problems.Add($"{row.Name}: {ex.Message}");
                    _logger.LogError(ex, "Error aplicando {Tweak}", row.Tweak.Id);
                }
            }
        }
        finally
        {
            ProgressValue = targets.Count;
            ProgressText = string.Empty;
            IsBusy = false;
        }

        Status = $"{applied} aplicados · {failed} con error · {targets.Count} procesados.";
        if (problems.Count > 0) Status += " " + string.Join(" | ", problems.Take(3));
        RestartNotice = restarts.Count == 0
            ? string.Empty
            : $"{restarts.Count} ajustes necesitan reiniciar para completarse: {string.Join(", ", restarts.Take(6))}. No se reiniciará sin tu autorización.";
    }

    private async Task RevertSelectedAsync()
    {
        var targets = All.Where(r => r.IsSelected && r.IsApplied).ToList();
        if (targets.Count == 0)
        {
            Status = "Ninguno de los ajustes seleccionados está aplicado.";
            return;
        }

        if (!_confirmation.ConfirmRevert(targets.Select(r => r.Tweak).ToList(), "Se restaurarán los valores que tenía el equipo antes de aplicar cada ajuste."))
        {
            Status = "Reversión cancelada.";
            return;
        }

        IsBusy = true;
        ProgressMaximum = targets.Count;
        ProgressValue = 0;
        var reverted = 0;
        var failed = 0;

        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var row = targets[i];
                ProgressText = $"Restaurando {i + 1} de {targets.Count} · {row.Name}";
                ProgressValue = i;

                try
                {
                    var report = await _engine.RevertAsync(row.Tweak.Id, CancellationToken.None);
                    row.SetDetail(report.Summary);
                    if (report.Success)
                    {
                        reverted++;
                        row.SetState(ApplyState.NotApplied);
                    }
                    else
                    {
                        failed++;
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    _logger.LogError(ex, "Error revirtiendo {Tweak}", row.Tweak.Id);
                }
            }
        }
        finally
        {
            ProgressValue = targets.Count;
            ProgressText = string.Empty;
            IsBusy = false;
        }

        Status = $"{reverted} restaurados · {failed} con error.";
    }

    private static string BuildDetail(IReadOnlyList<TweakRowViewModel> targets)
    {
        var restarts = targets.Count(r => r.RequiresRestart);
        var high = targets.Count(r => r.RequiresConfirmation);
        var lines = new List<string>
        {
            targets.Count == 1 ? "1 cambio en el sistema" : $"{targets.Count} cambios en el sistema",
            restarts == 0 ? "No hace falta reiniciar." : $"{restarts} cambios requieren reiniciar.",
            high == 0 ? "Ningún ajuste es de riesgo alto." : $"{high} ajustes son de riesgo alto.",
            string.Empty
        };

        lines.AddRange(targets.Take(12).Select(r => $"· {r.CategoryLabel} · {r.Name}"));
        if (targets.Count > 12) lines.Add($"… y {targets.Count - 12} más.");
        return string.Join(Environment.NewLine, lines);
    }

    private void RebootNow()
    {
        var confirm = MessageBox.Show(
            "Se reiniciará el equipo en 60 segundos para completar los cambios pendientes." + Environment.NewLine + Environment.NewLine +
            "Podrás cancelarlo con el comando shutdown /a o cerrando esta ventana.",
            "Reiniciar el equipo", MessageBoxButton.OKCancel, MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.OK) return;

        try
        {
            Process.Start(new ProcessStartInfo("shutdown", "/r /t 60 /c \"Cloud Modz Optimizer: reinicio para completar ajustes\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
            Status = "Reinicio programado en 60 segundos. Usa shutdown /a para cancelarlo.";
        }
        catch (Exception ex)
        {
            Status = $"No se pudo programar el reinicio: {ex.Message}";
        }
    }
}