using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CloudModz.App.Mvvm;
using CloudModz.App.Services;
using CloudModz.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

public sealed class HistoryRowViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _reverted;

    public HistoryRowViewModel(JournalEntry entry, Func<HistoryRowViewModel, Task> restore, Action selectionChanged)
    {
        Entry = entry;
        _reverted = entry.Reverted;
        RestoreCommand = new AsyncRelayCommand(() => restore(this));
        SelectionChanged = selectionChanged;
    }

    public JournalEntry Entry { get; }
    public AsyncRelayCommand RestoreCommand { get; }
    public Action SelectionChanged { get; }

    public string TweakName => Entry.TweakName;
    public string TweakId => Entry.TweakId;
    public string When => Entry.Timestamp.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    public string KindLabel => Entry.Kind switch
    {
        OperationKind.Apply => "Aplicado",
        OperationKind.Revert => "Restaurado",
        _ => "Deshacer todo"
    };

    public string Result => Entry.Result;
    public string Error => Entry.Error ?? string.Empty;
    public bool HasError => !string.IsNullOrWhiteSpace(Entry.Error);
    public string ChangesLabel => Entry.Changes.Count == 1
        ? "1 cambio"
        : $"{Entry.Changes.Count} cambios";

    public string ChangesDetail => string.Join(Environment.NewLine, Entry.Changes.Select(c => "· " + c.Title));

    public bool CanRestore => Entry.Kind == OperationKind.Apply && !Reverted;

    public bool Reverted
    {
        get => _reverted;
        set
        {
            if (!Set(ref _reverted, value)) return;
            OnPropertyChanged(nameof(StateLabel));
            OnPropertyChanged(nameof(CanRestore));
            RestoreCommand.RaiseCanExecuteChanged();
        }
    }

    public string StateLabel => Reverted ? "Revertido" : KindLabel;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!Set(ref _isSelected, value)) return;
            SelectionChanged();
        }
    }
}

/// <summary>
/// Historial local: qué se aplicó, cuándo, con qué valores anteriores y si se puede deshacer.
/// </summary>
public sealed class HistoryViewModel : ObservableObject
{
    private readonly IJournal _journal;
    private readonly ITweakEngine _engine;
    private readonly ISystemRestorer _restorer;
    private readonly ConfirmationService _confirmation;
    private readonly ILogger<HistoryViewModel> _logger;

    private string _searchText = string.Empty;
    private string _status = "Leyendo el historial local…";
    private string _storageLabel = string.Empty;
    private bool _onlyPending;
    private bool _isBusy;
    private string _progressText = string.Empty;
    private double _progressValue;
    private double _progressMaximum = 1;

    public HistoryViewModel(IJournal journal, ITweakEngine engine, ISystemRestorer restorer,
        ConfirmationService confirmation, ILogger<HistoryViewModel> logger)
    {
        _journal = journal;
        _engine = engine;
        _restorer = restorer;
        _confirmation = confirmation;
        _logger = logger;

        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None), () => !IsBusy);
        RestoreSelectedCommand = new AsyncRelayCommand(RestoreSelectedAsync, () => !IsBusy && SelectedCount > 0);
        UndoAllCommand = new AsyncRelayCommand(UndoAllAsync, () => !IsBusy && HasPending);
        OpenDataFolderCommand = new RelayCommand(OpenDataFolder);
    }

    public ObservableCollection<HistoryRowViewModel> Entries { get; } = [];
    public ObservableCollection<HistoryRowViewModel> Visible { get; } = [];

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand RestoreSelectedCommand { get; }
    public AsyncRelayCommand UndoAllCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) ApplyFilter(); }
    }

    public bool OnlyPending
    {
        get => _onlyPending;
        set { if (Set(ref _onlyPending, value)) ApplyFilter(); }
    }

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public string StorageLabel
    {
        get => _storageLabel;
        private set => Set(ref _storageLabel, value);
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
            RestoreSelectedCommand.RaiseCanExecuteChanged();
            UndoAllCommand.RaiseCanExecuteChanged();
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

    public int SelectedCount => Entries.Count(e => e.IsSelected);
    public bool HasPending => Entries.Any(e => e.CanRestore);

    public async Task LoadAsync(CancellationToken ct)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Status = "Leyendo el historial local…";
            var entries = await _journal.GetAllEntriesAsync(500, ct).ConfigureAwait(true);

            Entries.Clear();
            foreach (var entry in entries)
            {
                Entries.Add(new HistoryRowViewModel(entry, RestoreEntryAsync, OnSelectionChanged));
            }

            ApplyFilter();
            StorageLabel = BuildStorageLabel(entries.Count);
            Status = entries.Count == 0
                ? "Todavía no hay operaciones registradas."
                : $"{entries.Count} operaciones registradas · {entries.Count(e => !e.Reverted && e.Kind == OperationKind.Apply)} pendientes de deshacer.";
            OnSelectionChanged();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al leer el historial.");
            Status = $"No se pudo leer el historial: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string BuildStorageLabel(int count)
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CloudModz", "Optimizer", "Journal");

        try
        {
            if (!Directory.Exists(folder)) return $"Datos locales: {folder}";

            var info = new DirectoryInfo(folder);
            var bytes = info.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            return $"Datos locales: {folder} · {count} operaciones · {bytes / 1024d:0.0} KB";
        }
        catch
        {
            return $"Datos locales: {folder}";
        }
    }

    private void ApplyFilter()
    {
        Visible.Clear();
        foreach (var row in Entries)
        {
            if (OnlyPending && !row.CanRestore) continue;

            if (!string.IsNullOrWhiteSpace(SearchText)
                && !row.TweakName.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                && !row.KindLabel.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                && !row.Result.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Visible.Add(row);
        }
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasPending));
        RestoreSelectedCommand.RaiseCanExecuteChanged();
        UndoAllCommand.RaiseCanExecuteChanged();
    }

    private async Task RestoreEntryAsync(HistoryRowViewModel row)
    {
        if (IsBusy || !row.CanRestore) return;

        if (!_confirmation.ConfirmRevert("Se restaurarán los valores anteriores de «" + row.TweakName + "»."))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var report = await _engine.RevertAsync(row.TweakId, CancellationToken.None);
            Status = $"{row.TweakName}: {report.Summary}";
            if (report.Success) row.Reverted = true;
            OnSelectionChanged();
        }
        catch (Exception ex)
        {
            Status = $"No se pudo restaurar: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreSelectedAsync()
    {
        var targets = Entries.Where(e => e.IsSelected && e.CanRestore).ToList();
        if (targets.Count == 0)
        {
            Status = "Las operaciones seleccionadas no se pueden deshacer.";
            return;
        }

        if (!_confirmation.ConfirmRevert($"Se restaurarán {targets.Count} ajustes a sus valores anteriores."))
        {
            return;
        }

        IsBusy = true;
        ProgressMaximum = targets.Count;
        ProgressValue = 0;
        var restored = 0;

        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                ProgressText = $"Restaurando {i + 1} de {targets.Count} · {targets[i].TweakName}";
                ProgressValue = i;
                try
                {
                    var report = await _engine.RevertAsync(targets[i].TweakId, CancellationToken.None);
                    if (report.Success)
                    {
                        restored++;
                        targets[i].Reverted = true;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error restaurando {Tweak}", targets[i].TweakId);
                }
            }

            Status = $"{restored} de {targets.Count} restaurados.";
        }
        finally
        {
            ProgressText = string.Empty;
            IsBusy = false;
            OnSelectionChanged();
        }
    }

    private async Task UndoAllAsync()
    {
        var pending = Entries.Count(e => e.CanRestore);
        if (pending == 0) return;

        if (!_confirmation.ConfirmRevert($"Se desharán {pending} ajustes aplicados, en orden inverso al que se aplicaron."))
        {
            return;
        }

        IsBusy = true;
        ProgressMaximum = pending;
        ProgressValue = 0;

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
            _logger.LogError(ex, "Fallo al deshacer todo.");
            Status = $"No se pudo completar la restauración: {ex.Message}";
        }
        finally
        {
            ProgressText = string.Empty;
            IsBusy = false;
        }
    }

    private void OpenDataFolder()
    {
        try
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CloudModz", "Optimizer");

            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = $"No se pudo abrir la carpeta: {ex.Message}";
        }
    }
}
