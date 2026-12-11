using System.Collections.ObjectModel;
using CloudModz.App.Mvvm;
using CloudModz.Core.Models;
using CloudModz.Optimization.Maintenance;

namespace CloudModz.App.ViewModels;

public sealed class CleanupRowViewModel : ObservableObject
{
    private bool _isSelected;
    private long _bytes;

    public CleanupRowViewModel(CleanupTargetInfo info)
    {
        Info = info;
        _isSelected = info.Risk <= RiskLevel.Low;
    }

    public CleanupTargetInfo Info { get; }
    public string Name => Info.Name;
    public string Description => Info.Description;
    public string RiskLabel => Info.Risk switch
    {
        RiskLevel.Safe => "Seguro",
        RiskLevel.Low => "Bajo",
        RiskLevel.Moderate => "Moderado",
        _ => "Alto"
    };

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public long Bytes
    {
        get => _bytes;
        set
        {
            if (Set(ref _bytes, value)) OnPropertyChanged(nameof(SizeText));
        }
    }

    public string SizeText => Bytes == 0 ? "—" : Maintenance.Format(Bytes);
}

public sealed class CleanupViewModel : ObservableObject
{
    private readonly CleanupService _cleanup;
    private bool _isBusy;
    private string _status = "Pulsa Analizar para medir cuánto espacio puedes recuperar.";
    private long _totalFreed;

    public CleanupViewModel(CleanupService cleanup)
    {
        _cleanup = cleanup;

        foreach (var target in _cleanup.GetTargets())
        {
            Rows.Add(new CleanupRowViewModel(target));
        }

        ScanCommand = new AsyncRelayCommand(() => ScanAsync(CancellationToken.None), () => !IsBusy);
        CleanCommand = new AsyncRelayCommand(() => CleanAsync(CancellationToken.None), () => !IsBusy);
        SelectAllCommand = new RelayCommand(() => { foreach (var row in Rows) row.IsSelected = true; });
        SelectNoneCommand = new RelayCommand(() => { foreach (var row in Rows) row.IsSelected = false; });
    }

    public ObservableCollection<CleanupRowViewModel> Rows { get; } = [];
    public AsyncRelayCommand ScanCommand { get; }
    public AsyncRelayCommand CleanCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            ScanCommand.RaiseCanExecuteChanged();
            CleanCommand.RaiseCanExecuteChanged();
        }
    }

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public long TotalFreed
    {
        get => _totalFreed;
        private set
        {
            if (Set(ref _totalFreed, value)) OnPropertyChanged(nameof(TotalFreedText));
        }
    }

    public string TotalFreedText => TotalFreed == 0 ? "" : $"Recuperado en total: {Maintenance.Format(TotalFreed)}";

    public async Task ScanAsync(CancellationToken ct)
    {
        IsBusy = true;
        try
        {
            Status = "Midiendo archivos…";
            var scans = await _cleanup.MeasureAsync(ct);
            foreach (var scan in scans)
            {
                var row = Rows.FirstOrDefault(r => r.Info.Id == scan.Id);
                if (row is not null) row.Bytes = scan.Bytes;
            }

            var total = scans.Sum(s => s.Bytes);
            Status = $"Se pueden recuperar hasta {Maintenance.Format(total)}. Marca las casillas y pulsa Limpiar.";
        }
        catch (Exception ex)
        {
            Status = $"No se pudo medir: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task CleanAsync(CancellationToken ct)
    {
        var selected = Rows.Where(r => r.IsSelected).Select(r => r.Info.Id).ToList();
        if (selected.Count == 0)
        {
            Status = "No has seleccionado ninguna tarea de limpieza.";
            return;
        }

        IsBusy = true;
        long freed = 0;
        try
        {
            var done = 0;
            var progress = new Progress<CleanupOutcome>(o =>
            {
                done++;
                freed += o.BytesFreed;
                Status = $"({done}/{selected.Count}) {o.Name}: {o.Detail}";
            });

            await _cleanup.CleanAsync(selected, progress, ct);
            TotalFreed = freed;
            Status = $"Limpieza terminada. {Maintenance.Format(freed)} liberados de {selected.Count} tareas.";

            var scans = await _cleanup.MeasureAsync(ct);
            foreach (var scan in scans)
            {
                var row = Rows.FirstOrDefault(r => r.Info.Id == scan.Id);
                if (row is not null) row.Bytes = scan.Bytes;
            }
        }
        catch (Exception ex)
        {
            Status = $"La limpieza se detuvo: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
