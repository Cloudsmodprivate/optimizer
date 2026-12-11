using System.Collections.ObjectModel;
using CloudModz.App.Mvvm;
using CloudModz.Core.Models;
using CloudModz.Hardware;

namespace CloudModz.App.ViewModels;

public sealed record HardwareRow(string Group, string Label, string Value, bool Estimated, string Note);

public sealed class HardwareViewModel : ObservableObject
{
    private readonly IHardwareDetector _detector;
    private bool _isLoading;
    private string _status = "Pulsa Actualizar para volver a leer el hardware.";
    private HardwareClassification? _classification;

    public HardwareViewModel(IHardwareDetector detector)
    {
        _detector = detector;
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None));
    }

    public ObservableCollection<HardwareRow> Rows { get; } = [];
    public AsyncRelayCommand RefreshCommand { get; }

    public HardwareClassification? Classification
    {
        get => _classification;
        private set
        {
            if (!Set(ref _classification, value)) return;
            OnPropertyChanged(nameof(HasClassification));
            OnPropertyChanged(nameof(TierLabel));
            OnPropertyChanged(nameof(TierCode));
            OnPropertyChanged(nameof(TierExplanation));
            OnPropertyChanged(nameof(ScoreText));
            OnPropertyChanged(nameof(SuggestedProfile));
        }
    }

    public bool HasClassification => Classification is not null;
    public string TierLabel => Classification?.Label ?? "Sin clasificar";
    public string TierCode => Classification?.Code ?? "—";
    public string TierExplanation => Classification?.Explanation ?? "Pulsa Actualizar para clasificar el equipo.";
    public string ScoreText => Classification is null
        ? "—"
        : $"{Classification.Score} / {Classification.MaxScore} puntos de capacidad";
    public string SuggestedProfile => Classification?.SuggestedProfile ?? "—";

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public async Task LoadAsync(CancellationToken ct)
    {
        IsLoading = true;
        try
        {
            Status = "Consultando WMI y el registro…";
            var hw = await _detector.DetectAsync(ct);
            Rows.Clear();

            Add("Procesador", "Modelo", hw.Cpu.Name);
            Add("Procesador", "Núcleos", hw.Cpu.Cores, v => v.ToString());
            Add("Procesador", "Hilos", hw.Cpu.Threads, v => v.ToString());
            Add("Procesador", "Frecuencia máx.", hw.Cpu.MaxClockMhz, v => $"{v} MHz");

            foreach (var gpu in hw.Gpus)
            {
                Add("Gráficos", "GPU", DetectedValue<string>.Detected(gpu.Name));
                Add("Gráficos", "Fabricante", DetectedValue<string>.Detected(gpu.Vendor.ToString()));
                Add("Gráficos", "Controlador", gpu.DriverVersion);
                Add("Gráficos", "Memoria", gpu.MemoryBytes, MainViewModel.FormatBytes);
            }

            Add("Memoria", "Total", hw.TotalMemoryBytes, MainViewModel.FormatBytes);
            Add("Memoria", "Velocidad", hw.MemorySpeedMhz, v => $"{v} MHz");
            Add("Memoria", "Módulos", DetectedValue<string>.Detected(hw.Modules.Count.ToString()));
            foreach (var module in hw.Modules.Take(4))
            {
                Add("Memoria", "Módulo", module.CapacityBytes, MainViewModel.FormatBytes);
            }

            Add("Placa", "Placa base", hw.Motherboard);
            Add("Placa", "BIOS", hw.Bios);

            foreach (var disk in hw.Disks)
            {
                Add("Almacenamiento", $"{disk.Model}", disk.SizeBytes, MainViewModel.FormatBytes);
                Add("Almacenamiento", "Tipo", DetectedValue<string>.Detected(disk.Media.ToString()));
                Add("Almacenamiento", "Libre", disk.FreeBytes, MainViewModel.FormatBytes);
            }

            foreach (var monitor in hw.Monitors)
            {
                Add("Pantalla", "Monitor", monitor.Name);
                Add("Pantalla", "Resolución", DetectedValue<string>.Detected($"{monitor.Width.Value}x{monitor.Height.Value}"));
                Add("Pantalla", "Refresco actual", monitor.CurrentRefreshHz, v => $"{v} Hz");
                Add("Pantalla", "Refresco máximo", monitor.MaxRefreshHz, v => $"{v} Hz");
            }

            Add("Sistema", "Windows", hw.Os.Caption);
            Add("Sistema", "Versión", hw.Os.Version);
            Add("Sistema", "Build", hw.Os.BuildNumber, v => v.ToString());
            Add("Sistema", "Arquitectura", hw.Os.Architecture);
            Add("Sistema", "Portátil detectado", DetectedValue<string>.Detected(hw.HasBattery ? "Sí" : "No"));
            Add("Sistema", "Sesión", DetectedValue<string>.Detected(hw.IsElevated ? "Administrador" : "Usuario"));

            Classification = HardwareClassifier.Classify(hw);
            Status = $"Hardware leído a las {hw.CapturedAt:HH:mm:ss}. {Rows.Count} datos. " +
                     $"Clasificación: {Classification.Label}.";
        }
        catch (Exception ex)
        {
            Status = $"No se pudo leer el hardware: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Add(string group, string label, DetectedValue<string> value)
        => Rows.Add(new HardwareRow(group, label, value.Display, value.Source == ValueSource.Estimated, value.Note ?? string.Empty));

    private void Add(string group, string label, DetectedValue<int> value, Func<int, string> format)
        => Rows.Add(new HardwareRow(group, label,
            value.HasValue ? format(value.Value) : "No disponible",
            value.Source == ValueSource.Estimated, value.Note ?? string.Empty));

    private void Add(string group, string label, DetectedValue<long> value, Func<long?, string> format)
        => Rows.Add(new HardwareRow(group, label,
            value.HasValue ? format(value.Value) : "No disponible",
            value.Source == ValueSource.Estimated, value.Note ?? string.Empty));
}
