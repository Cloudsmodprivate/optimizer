using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using CloudModz.App.Diagnostics;
using CloudModz.App.Mvvm;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Hardware;
using CloudModz.Hardware.Cooling;
using CloudModz.Infrastructure.Security;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

public sealed record StartupStepRow(string Label, string Status, string Duration, string? Detail);
public sealed record ModuleRow(string Module, string State, string Detail, string Severity);
public sealed record DiagnosisRow(string Area, string State, string Detail, string Action);

/// <summary>
/// Diagnóstico real del arranque y del entorno: no inventa estados. Si un dato no se
/// pudo leer, lo dice y ofrece la ruta del informe o del registro correspondiente.
/// </summary>
public sealed class DiagnosticsViewModel : ObservableObject
{
    private readonly IReadOnlyList<TweakDefinition> _catalog;
    private readonly IHardwareDetector _detector;
    private readonly IJournal _journal;
    private readonly CoolingService _cooling;
    private readonly ILogger<DiagnosticsViewModel> _logger;

    private string _startupState = "Leyendo informe…";
    private string _startupDetail = string.Empty;
    private string _environment = string.Empty;
    private string _status = "Pulsa Actualizar para volver a comprobar.";
    private string _disk = "No disponible";
    private bool _isBusy;
    private bool _hasFailure;

    public DiagnosticsViewModel(
        IReadOnlyList<TweakDefinition> catalog,
        IHardwareDetector detector,
        IJournal journal,
        CoolingService cooling,
        ILogger<DiagnosticsViewModel> logger)
    {
        _catalog = catalog;
        _detector = detector;
        _journal = journal;
        _cooling = cooling;
        _logger = logger;

        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(CancellationToken.None));
        OpenLogsCommand = new RelayCommand(OpenLogs);
        OpenReportCommand = new RelayCommand(OpenReport);
        CopyReportCommand = new RelayCommand(CopyReport);
        ExportReportCommand = new RelayCommand(ExportReport);
    }

    public ObservableCollection<StartupStepRow> Steps { get; } = [];
    public ObservableCollection<ModuleRow> Modules { get; } = [];
    public ObservableCollection<DiagnosisRow> Findings { get; } = [];

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand OpenLogsCommand { get; }
    public RelayCommand OpenReportCommand { get; }
    public RelayCommand CopyReportCommand { get; }
    public RelayCommand ExportReportCommand { get; }

    public string StartupState { get => _startupState; private set => Set(ref _startupState, value); }
    public string StartupDetail { get => _startupDetail; private set => Set(ref _startupDetail, value); }
    public string Environment { get => _environment; private set => Set(ref _environment, value); }
    public string StatusText { get => _status; private set => Set(ref _status, value); }
    public string DiskText { get => _disk; private set => Set(ref _disk, value); }
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public bool HasFailure { get => _hasFailure; private set => Set(ref _hasFailure, value); }
    public string DataDirectory => App.DataDirectory;
    public string ReportPath => Path.Combine(App.DataDirectory, "startup.json");
    public string LogsPath => Path.Combine(App.DataDirectory, "logs");

    public async Task RefreshAsync(CancellationToken ct)
    {
        IsBusy = true;
        try
        {
            StatusText = "Comprobando arranque, hardware y registro…";
            var lastReport = StartupSession.LoadLast();
            var snapshot = lastReport ?? StartupSession.Current.Snapshot();
            var hasReport = lastReport is not null ||
                            snapshot.Failure is not null ||
                            snapshot.Steps.Count >= 2;

            HasFailure = snapshot.Failure is not null;
            if (hasReport)
            {
                StartupState = snapshot.Failure is null
                    ? $"Arranque correcto · {snapshot.TotalMs:0} ms · {snapshot.Steps.Count} " +
                      $"{(snapshot.Steps.Count == 1 ? "etapa" : "etapas")}" +
                      (lastReport is null ? " · ejecución actual" : " · última ejecución")
                    : $"Arranque con error · {snapshot.TotalMs:0} ms";
                StartupDetail = snapshot.Failure ?? "Todas las etapas medidas terminaron sin error.";
            }
            else
            {
                StartupState = "Sin informe de arranque";
                StartupDetail = "Abre la aplicación con normalidad para medir las etapas reales del arranque. " +
                                "Esta ejecución es una verificación automática y no genera un informe completo.";
            }

            Steps.Clear();
            if (hasReport)
            {
                foreach (var step in snapshot.Steps)
                {
                    Steps.Add(new StartupStepRow(
                        step.Label,
                        step.Status == "OK" ? "Correcto" : "Error",
                        $"{step.DurationMs:0} ms",
                        step.Detail));
                }
            }

            if (Steps.Count == 0)
            {
                Steps.Add(new StartupStepRow("Sin etapas registradas", "Sin datos", "—",
                    "Ejecuta la aplicación de forma normal para generar startup.json."));
            }

            var free = GetFreeSpace();
            DiskText = free;

            Environment = string.Join(System.Environment.NewLine,
                $"{snapshot.OperatingSystem} · build {System.Environment.OSVersion.Version.Build}",
                $".NET {System.Environment.Version} · {(System.Environment.Is64BitProcess ? "x64" : "x86")}",
                $"Sesión: {(Elevation.IsElevated ? "Administrador" : "Usuario estándar")}",
                $"Datos: {App.DataDirectory}");

            Findings.Clear();

            Modules.Clear();
            Modules.Add(new ModuleRow("Catálogo de ajustes", "Operativo",
                $"{_catalog.Count} ajustes en {_catalog.Select(t => t.Category).Distinct().Count()} categorías.", "OK"));
            Modules.Add(new ModuleRow("Registro de operaciones", "Operativo", "Journal JSON con escritura atómica.", "OK"));

            try
            {
                var applied = await _journal.GetAppliedEntriesAsync(ct).ConfigureAwait(true);
                Modules.Add(new ModuleRow("Historial", applied.Count == 0 ? "Sin operaciones" : "Operativo",
                    $"{applied.Count} ajustes aplicados y reversibles.", "OK"));
            }
            catch (Exception ex)
            {
                Modules.Add(new ModuleRow("Historial", "Error", ex.Message, "ERROR"));
            }

            try
            {
                var hw = await _detector.DetectAsync(ct).ConfigureAwait(true);
                Modules.Add(new ModuleRow("Hardware", "Operativo",
                    $"{hw.Cpu.Name.Display} · {hw.PrimaryGpuName} · {MainViewModel.FormatBytes(hw.TotalMemoryBytes.HasValue ? hw.TotalMemoryBytes.Value : null)}", "OK"));

                var gpu = hw.Gpus.FirstOrDefault();
                if (gpu is not null)
                {
                    Modules.Add(new ModuleRow("Controlador de gráficos", "Operativo",
                        $"{gpu.Name} · driver {gpu.DriverVersion.Display}", "OK"));
                }
            }
            catch (Exception ex)
            {
                Modules.Add(new ModuleRow("Hardware", "Error", ex.Message, "ERROR"));
                Findings.Add(new DiagnosisRow("Hardware", "Error",
                    "No se pudo leer WMI o el registro de hardware.", "Reinicia como administrador y revisa el registro."));
            }

            try
            {
                var cooling = await _cooling.RefreshAsync(ct).ConfigureAwait(true);
                var temperatures = cooling.Temperatures.Count(t => t.Celsius.HasValue);
                Modules.Add(new ModuleRow("Sensores y refrigeración",
                    cooling.CanControl ? "Operativo" : "Solo lectura",
                    $"{temperatures} temperatura(s), {cooling.Fans.Count} ventilador(es); " +
                    (cooling.CanControl ? "control NVML expuesto" : "sin control directo"),
                    "OK"));
            }
            catch (Exception ex)
            {
                Modules.Add(new ModuleRow("Sensores y refrigeración", "No disponible", ex.Message, "AVISO"));
            }

            if (snapshot.Failure is not null)
            {
                Findings.Add(new DiagnosisRow("Arranque", "Error", snapshot.Failure,
                    "Abre startup.json: identifica la etapa en error y revisa logs."));
            }

            if (!Elevation.IsElevated)
            {
                Findings.Add(new DiagnosisRow("Permisos", "Aviso",
                    "La sesión no es de administrador: los ajustes de equipo y el control de ventiladores estarán limitados.",
                    "Usa Ejecutar como administrador desde la barra lateral."));
            }

            if (!free.Contains("GB", StringComparison.Ordinal))
            {
                Findings.Add(new DiagnosisRow("Almacenamiento", "No disponible",
                    "No se pudo leer el espacio libre del volumen del sistema.", "Comprueba la ruta de datos y los permisos."));
            }

            if (Findings.Count == 0)
            {
                Findings.Add(new DiagnosisRow("Sistema", "Correcto",
                    "No se detectaron fallos de arranque, permisos o hardware.", "Sin acción necesaria."));
            }

            StatusText = $"Diagnóstico actualizado a las {DateTimeOffset.Now:HH:mm:ss}.";
            _logger.LogInformation("Diagnóstico ejecutado. Error de arranque: {Failure}", snapshot.Failure ?? "ninguno");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo completar el diagnóstico.");
            StatusText = $"Diagnóstico incompleto: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string GetFreeSpace()
    {
        try
        {
            var root = Path.GetPathRoot(System.Environment.SystemDirectory) ?? "C:\\";
            var drive = new DriveInfo(root);
            return drive.IsReady
                ? $"{drive.AvailableFreeSpace / 1024.0 / 1024 / 1024:0.0} GB libres de {drive.TotalSize / 1024.0 / 1024 / 1024:0.0} GB"
                : "No disponible";
        }
        catch
        {
            return "No disponible";
        }
    }

    private void OpenLogs() => OpenFolder(LogsPath);

    private void OpenReport()
    {
        try
        {
            if (!File.Exists(ReportPath))
            {
                StartupSession.Current.Write();
            }

            if (File.Exists(ReportPath))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ReportPath) { UseShellExecute = true });
            }
            else
            {
                StatusText = "Todavía no hay un informe de arranque escrito.";
            }
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo abrir el informe: {ex.Message}";
        }
    }

    private void CopyReport()
    {
        try
        {
            Clipboard.SetText(BuildReport());
            StatusText = "Informe copiado al portapapeles.";
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo copiar el informe: {ex.Message}";
        }
    }

    private void ExportReport()
    {
        try
        {
            Directory.CreateDirectory(App.DataDirectory);
            var path = Path.Combine(App.DataDirectory, $"diagnostico-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, BuildReport(), Encoding.UTF8);
            StatusText = $"Informe exportado en {path}";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo exportar el informe: {ex.Message}";
        }
    }

    private string BuildReport()
    {
        var builder = new StringBuilder();
        builder.AppendLine("CLOUD MODZ OPTIMIZER · DIAGNÓSTICO");
        builder.AppendLine($"Generado: {DateTimeOffset.Now:O}");
        builder.AppendLine($"Arranque: {StartupState}");
        builder.AppendLine(StartupDetail);
        builder.AppendLine();
        builder.AppendLine("ENTORNO");
        builder.AppendLine(Environment);
        builder.AppendLine($"Disco: {DiskText}");
        builder.AppendLine();
        builder.AppendLine("ETAPAS");
        foreach (var step in Steps)
        {
            builder.AppendLine($"- {step.Label}: {step.Status} ({step.Duration}) {step.Detail}");
        }
        builder.AppendLine();
        builder.AppendLine("MÓDULOS");
        foreach (var module in Modules)
        {
            builder.AppendLine($"- {module.Module}: {module.State}. {module.Detail}");
        }
        builder.AppendLine();
        builder.AppendLine("HALLAZGOS");
        foreach (var finding in Findings)
        {
            builder.AppendLine($"- [{finding.State}] {finding.Area}: {finding.Detail} Acción: {finding.Action}");
        }

        return builder.ToString();
    }

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo abrir la carpeta: {ex.Message}";
        }
    }
}