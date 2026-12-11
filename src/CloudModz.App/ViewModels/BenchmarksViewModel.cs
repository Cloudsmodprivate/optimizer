using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CloudModz.App.Mvvm;
using CloudModz.Benchmark;
using CloudModz.Hardware;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

public sealed class MetricRowViewModel
{
    public MetricRowViewModel(BenchmarkMetric current, BenchmarkMetric? baseline, bool baselineAvailable)
    {
        Metric = current;
        Name = current.Name;
        Unit = current.Unit;
        ValueLabel = current.HasValue ? $"{current.Value:0.##} {current.Unit}" : "No disponible";
        SourceLabel = current.Source switch
        {
            MetricSource.Measured => "MEDIDO",
            MetricSource.Estimated => "ESTIMADO",
            _ => "NO DISPONIBLE"
        };
        Detail = current.Detail;

        if (baseline is null || !baselineAvailable || !baseline.HasValue || !current.HasValue || baseline.Value <= 0)
        {
            DeltaLabel = baselineAvailable ? "Sin referencia" : "Primera prueba";
            StateLabel = "Base";
            StateKey = "Muted";
            return;
        }

        var change = (current.Value - baseline.Value) / baseline.Value * 100d;
        DeltaLabel = (change >= 0 ? "+" : string.Empty) + $"{change:0.#} %";
        BeforeLabel = $"{baseline.Value:0.##}";

        if (Math.Abs(change) < 1)
        {
            StateLabel = "Sin cambio";
            StateKey = "Muted";
        }
        else if (BenchmarkSuite.HigherIsBetter(current.Id) == change > 0)
        {
            StateLabel = "Mejora";
            StateKey = "Success";
        }
        else
        {
            StateLabel = "Regresión";
            StateKey = "Danger";
        }
    }

    public BenchmarkMetric Metric { get; }
    public string Name { get; }
    public string Unit { get; }
    public string ValueLabel { get; }
    public string BeforeLabel { get; } = "—";
    public string SourceLabel { get; }
    public string Detail { get; }
    public string DeltaLabel { get; private set; } = "—";
    public string StateLabel { get; private set; } = "Base";
    public string StateKey { get; private set; } = "Muted";
    public bool IsRegression => StateKey == "Danger";
}

public sealed class BenchmarksViewModel : ObservableObject
{
    private readonly BenchmarkSuite _suite;
    private readonly BenchmarkStore _store;
    private readonly IHardwareDetector _detector;
    private readonly ILogger<BenchmarksViewModel> _logger;

    private BenchmarkRun? _current;
    private BenchmarkRun? _baseline;
    private string _status = "Ejecuta una prueba antes de optimizar para tener una referencia real.";
    private string _progressText = string.Empty;
    private string _baselineLabel = "Sin referencia";
    private bool _isBusy;
    private double _progressValue;
    private double _progressMaximum = 1;

    public BenchmarksViewModel(BenchmarkSuite suite, BenchmarkStore store, IHardwareDetector detector,
        ILogger<BenchmarksViewModel> logger)
    {
        _suite = suite;
        _store = store;
        _detector = detector;
        _logger = logger;

        RunCommand = new AsyncRelayCommand(RunAsync, () => !IsBusy);
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None), () => !IsBusy);
        OpenFolderCommand = new RelayCommand(OpenFolder);
    }

    public ObservableCollection<MetricRowViewModel> Metrics { get; } = [];
    public ObservableCollection<string> Runs { get; } = [];

    public AsyncRelayCommand RunCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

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

    public string BaselineLabel
    {
        get => _baselineLabel;
        private set => Set(ref _baselineLabel, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            RunCommand.RaiseCanExecuteChanged();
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

    public bool HasResults => Metrics.Count > 0;

    public async Task LoadAsync(CancellationToken ct)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var runs = await _store.LoadAsync(20, ct).ConfigureAwait(true);

            Runs.Clear();
            foreach (var run in runs)
            {
                Runs.Add($"{run.Timestamp.ToLocalTime():dd/MM HH:mm} · {Shorten(run.Machine)}");
            }

            _current = runs.FirstOrDefault();
            _baseline = runs.Skip(1).FirstOrDefault();

            BuildRows();

            Status = runs.Count == 0
                ? "Todavía no hay mediciones guardadas. Ejecuta la primera prueba para tener una referencia."
                : $"Última medición: {_current!.Timestamp.ToLocalTime():dd/MM/yyyy HH:mm} en {_current.Machine}.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al leer las mediciones.");
            Status = $"No se pudieron leer las mediciones: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Shorten(string machine) => machine.Length <= 42 ? machine : machine[..42] + "…";

    private void BuildRows()
    {
        Metrics.Clear();
        if (_current is null)
        {
            BaselineLabel = "Sin referencia";
            OnPropertyChanged(nameof(HasResults));
            return;
        }

        foreach (var metric in _current.Metrics)
        {
            var baselineMetric = _baseline?.Metrics.FirstOrDefault(m => m.Id == metric.Id);
            Metrics.Add(new MetricRowViewModel(metric, baselineMetric, _baseline is not null));
        }

        BaselineLabel = _baseline is null
            ? "No hay medición anterior para comparar"
            : $"Comparado con la prueba del {_baseline.Timestamp.ToLocalTime():dd/MM/yyyy HH:mm}";

        OnPropertyChanged(nameof(HasResults));
    }

    private async Task RunAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        ProgressMaximum = 8;
        ProgressValue = 0;

        var progress = new Progress<string>(text =>
        {
            ProgressText = text;
            ProgressValue = Math.Min(ProgressValue + 1, ProgressMaximum);
        });

        try
        {
            var hardware = await _detector.DetectAsync(CancellationToken.None).ConfigureAwait(true);
            var machine = $"{hardware.Cpu.Name.Display} · {hardware.PrimaryGpuName} · {hardware.TotalMemoryBytes.Value / 1024 / 1024 / 1024} GB";

            var run = await _suite.RunAsync(machine, progress, CancellationToken.None).ConfigureAwait(true);
            await _store.SaveAsync(run, CancellationToken.None).ConfigureAwait(true);

            Status = "Prueba completada y guardada.";
            await LoadAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al ejecutar la prueba.");
            Status = $"La prueba no se pudo completar: {ex.Message}";
        }
        finally
        {
            ProgressText = string.Empty;
            ProgressValue = 0;
            IsBusy = false;
        }
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_store.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_store.Folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = $"No se pudo abrir la carpeta: {ex.Message}";
        }
    }
}
