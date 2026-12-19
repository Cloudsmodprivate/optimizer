using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CloudModz.App.Mvvm;
using CloudModz.App.Views;
using CloudModz.App.Services;
using CloudModz.Backup;
using CloudModz.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

/// <summary>Centro de restauración: historial revertible y puntos reales de Windows.</summary>
public sealed class RestorationCenterViewModel : ObservableObject
{
    private readonly IJournal _journal;
    private readonly ISystemRestorer _restorer;
    private readonly RestorePointService _restorePoints;
    private readonly ConfirmationService _confirmation;
    private readonly ILogger<RestorationCenterViewModel> _logger;
    private bool _isBusy;
    private bool _isLoading;
    private string _status = "Leyendo el historial y los puntos de restauración…";
    private string _progressText = string.Empty;
    private double _progressValue;
    private double _progressMaximum = 1;
    private bool _protectionEnabled;
    private bool _hasPoints;

    public RestorationCenterViewModel(IJournal journal, ISystemRestorer restorer,
        RestorePointService restorePoints, ConfirmationService confirmation,
        ILogger<RestorationCenterViewModel> logger)
    {
        _journal = journal;
        _restorer = restorer;
        _restorePoints = restorePoints;
        _confirmation = confirmation;
        _logger = logger;

        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None), () => !IsBusy);
        RestoreAllCommand = new AsyncRelayCommand(RestoreAllAsync, () => !IsBusy && HasPending);
        RestoreSelectedCommand = new AsyncRelayCommand(RestoreSelectedAsync, () => !IsBusy && SelectedCount > 0);
        CreatePointCommand = new AsyncRelayCommand(CreatePointAsync, () => !IsBusy);
        OpenWindowsRestoreCommand = new RelayCommand(OpenWindowsRestore);
    }

    public ObservableCollection<HistoryRowViewModel> Entries { get; } = [];
    public ObservableCollection<RestorePointInfo> Points { get; } = [];
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand RestoreAllCommand { get; }
    public AsyncRelayCommand RestoreSelectedCommand { get; }
    public AsyncRelayCommand CreatePointCommand { get; }
    public RelayCommand OpenWindowsRestoreCommand { get; }

    public string Status { get => _status; private set => Set(ref _status, value); }
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public double ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }
    public double ProgressMaximum { get => _progressMaximum; private set => Set(ref _progressMaximum, value); }
    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public bool ProtectionEnabled { get => _protectionEnabled; private set => Set(ref _protectionEnabled, value); }
    public bool HasPoints { get => _hasPoints; private set => Set(ref _hasPoints, value); }
    public bool HasPending => Entries.Any(e => e.CanRestore);
    public int SelectedCount => Entries.Count(e => e.IsSelected && e.CanRestore);
    public string PendingLabel => HasPending
        ? $"{Entries.Count(e => e.CanRestore)} cambios se pueden revertir"
        : "No hay cambios pendientes de restaurar";
    public string ProtectionLabel => ProtectionEnabled
        ? "Protección del sistema activa"
        : "Protección del sistema desactivada";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            RefreshCommand.RaiseCanExecuteChanged();
            RestoreAllCommand.RaiseCanExecuteChanged();
            RestoreSelectedCommand.RaiseCanExecuteChanged();
            CreatePointCommand.RaiseCanExecuteChanged();
        }
    }

    public async Task LoadAsync(CancellationToken ct)
    {
        if (IsBusy) return;
        IsLoading = true;
        try
        {
            ProtectionEnabled = _restorePoints.IsSystemProtectionEnabled();
            var entries = await _journal.GetAppliedEntriesAsync(ct);
            Entries.Clear();
            foreach (var entry in entries.Where(e => !e.Reverted))
            {
                Entries.Add(new HistoryRowViewModel(entry, RestoreOneAsync, OnSelectionChanged));
            }

            Points.Clear();
            foreach (var point in await _restorePoints.GetRestorePointsAsync(ct)) Points.Add(point);
            HasPoints = Points.Count > 0;

            OnSelectionChanged();
            OnPropertyChanged(nameof(PendingLabel));
            OnPropertyChanged(nameof(ProtectionLabel));
            Status = $"{Entries.Count(e => e.CanRestore)} cambios revertibles · {Points.Count} puntos de restauración · {ProtectionLabel.ToLowerInvariant()}.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo cargar el centro de restauración.");
            Status = $"No se pudo leer el estado de restauración: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(PendingLabel));
        RestoreAllCommand.RaiseCanExecuteChanged();
        RestoreSelectedCommand.RaiseCanExecuteChanged();
    }

    private async Task RestoreOneAsync(HistoryRowViewModel row)
    {
        if (IsBusy || !row.CanRestore) return;
        if (!_confirmation.ConfirmRevert("Se restaurarán los valores anteriores de «" + row.TweakName + "».")) return;

        IsBusy = true;
        try
        {
            var report = await _restorer.UndoTweakAsync(row.TweakId, CancellationToken.None);
            Status = report.Success
                ? $"«{row.TweakName}» restaurado a sus valores anteriores."
                : $"No se pudo restaurar «{row.TweakName}». Revisa el registro para ver el detalle.";
            if (report.Success) row.Reverted = true;
            OnSelectionChanged();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo restaurar {Tweak}.", row.TweakId);
            Status = $"No se pudo restaurar «{row.TweakName}»: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreSelectedAsync()
    {
        var targets = Entries.Where(e => e.IsSelected && e.CanRestore).ToList();
        if (targets.Count == 0) return;
        if (!_confirmation.ConfirmRevert($"Se restaurarán {targets.Count} ajustes a sus valores anteriores.")) return;

        IsBusy = true;
        ProgressMaximum = targets.Count;
        var restored = 0;
        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                ProgressText = $"Restaurando {i + 1} de {targets.Count} · {targets[i].TweakName}";
                ProgressValue = i;
                var report = await _restorer.UndoTweakAsync(targets[i].TweakId, CancellationToken.None);
                if (report.Success) { restored++; targets[i].Reverted = true; }
            }
            Status = $"{restored} de {targets.Count} cambios restaurados.";
        }
        finally
        {
            ProgressText = string.Empty;
            IsBusy = false;
            OnSelectionChanged();
        }
    }

    private async Task RestoreAllAsync()
    {
        var pending = Entries.Count(e => e.CanRestore);
        if (pending == 0) return;
        if (!_confirmation.ConfirmRevert($"Se desharán {pending} cambios aplicados, en orden inverso.")) return;

        IsBusy = true;
        ProgressMaximum = pending;
        var progress = new Progress<TweakProgress>(p =>
        {
            ProgressText = $"{p.Phase} · {p.TweakName} ({p.Index}/{p.Total})";
            ProgressValue = p.Index;
        });

        try
        {
            var report = await _restorer.UndoAllAsync(progress, CancellationToken.None);
            Status = $"Restauración completa: {report.Restored} de {report.Total} restaurados · {report.Failed} con error.";
            await LoadAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al restaurar todo.");
            Status = $"No se pudo completar la restauración: {ex.Message}";
        }
        finally
        {
            ProgressText = string.Empty;
            IsBusy = false;
        }
    }

    private async Task CreatePointAsync()
    {
        if (IsBusy) return;
        var description = RestorePointWindow.Show(Application.Current?.MainWindow,
            $"Cloud Modz - Manual - {DateTime.Now:dd/MM/yyyy HH:mm}");
        if (string.IsNullOrWhiteSpace(description)) return;

        IsBusy = true;
        try
        {
            var result = await _restorePoints.CreateAsync(description.Trim(), CancellationToken.None);
            Status = result.Message;
            if (result.Created)
            {
                Points.Clear();
                foreach (var point in await _restorePoints.GetRestorePointsAsync(CancellationToken.None)) Points.Add(point);
                HasPoints = Points.Count > 0;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo crear el punto de restauración.");
            Status = $"No se pudo crear el punto: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenWindowsRestore()
    {
        try
        {
            Process.Start(new ProcessStartInfo("rstrui.exe") { UseShellExecute = true });
            Status = "Se abrió Restaurar sistema de Windows.";
        }
        catch (Exception ex)
        {
            Status = $"Windows no pudo abrir Restaurar sistema: {ex.Message}";
        }
    }
}