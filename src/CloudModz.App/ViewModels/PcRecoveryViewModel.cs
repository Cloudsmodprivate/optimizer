using System.Diagnostics;
using System.Windows;
using CloudModz.App.Mvvm;
using CloudModz.App.Views;
using CloudModz.Backup;
using CloudModz.Infrastructure.Security;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

/// <summary>Recuperación del equipo con herramientas reales de Windows, sin acciones destructivas automáticas.</summary>
public sealed class PcRecoveryViewModel : ObservableObject
{
    private readonly RestorePointService _restorePoints;
    private readonly ILogger<PcRecoveryViewModel> _logger;
    private string _status = "Comprobando el entorno de recuperación de Windows…";
    private string _winReStatus = "Comprobando…";
    private string _winReDetail = string.Empty;
    private string _pointStatus = string.Empty;
    private bool _isBusy;
    private bool _protectionEnabled;

    public PcRecoveryViewModel(RestorePointService restorePoints, ILogger<PcRecoveryViewModel> logger)
    {
        _restorePoints = restorePoints;
        _logger = logger;
        OpenRecoverySettingsCommand = new RelayCommand(OpenRecoverySettings);
        OpenSystemRestoreCommand = new RelayCommand(OpenSystemRestore);
        CreatePointCommand = new AsyncRelayCommand(CreatePointAsync, () => !IsBusy);
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None), () => !IsBusy);
    }

    public RelayCommand OpenRecoverySettingsCommand { get; }
    public RelayCommand OpenSystemRestoreCommand { get; }
    public AsyncRelayCommand CreatePointCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public bool IsElevated => Elevation.IsElevated;
    public string AdminLabel => IsElevated ? "Administrador" : "Sesión limitada";

    public string Status { get => _status; private set => Set(ref _status, value); }
    public string WinReStatus { get => _winReStatus; private set => Set(ref _winReStatus, value); }
    public string WinReDetail { get => _winReDetail; private set => Set(ref _winReDetail, value); }
    public string PointStatus { get => _pointStatus; private set => Set(ref _pointStatus, value); }
    public bool ProtectionEnabled { get => _protectionEnabled; private set => Set(ref _protectionEnabled, value); }
    public string ProtectionLabel => ProtectionEnabled ? "Protección del sistema activa" : "Protección del sistema desactivada";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            CreatePointCommand.RaiseCanExecuteChanged();
            RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    public async Task LoadAsync(CancellationToken ct)
    {
        IsBusy = true;
        try
        {
            ProtectionEnabled = _restorePoints.IsSystemProtectionEnabled();
            OnPropertyChanged(nameof(ProtectionLabel));
            var info = await ReadWinReAsync(ct);
            WinReStatus = info.Enabled switch
            {
                true => "Entorno de recuperación habilitado",
                false => "Entorno de recuperación deshabilitado",
                null => "Estado no disponible"
            };
            WinReDetail = info.Enabled switch
            {
                true => "El entorno de recuperación de Windows está disponible para reparar el arranque y el sistema.",
                false => "El entorno de recuperación no está habilitado. Windows puede reactivarlo desde sus opciones.",
                null => info.Detail
            };
            Status = info.Enabled is null
                ? "Windows no permitió leer el estado del entorno de recuperación. Puedes abrir las opciones de recuperación igualmente."
                : "Estado comprobado con la herramienta oficial de Windows.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo leer el estado de recuperación.");
            WinReStatus = "Estado no disponible";
            Status = $"No se pudo comprobar la recuperación: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static async Task<(bool? Enabled, string Detail)> ReadWinReAsync(CancellationToken ct)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo("reagentc.exe", "/info")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync(ct);
            var errorTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var output = (await outputTask) + (await errorTask);
            var normalized = output.ToLowerInvariant();
            var enabledLine = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(line => line.Contains("windows recovery environment", StringComparison.OrdinalIgnoreCase)
                                     || line.Contains("entorno de recuperación", StringComparison.OrdinalIgnoreCase));
            var detail = string.IsNullOrWhiteSpace(output)
                ? "reagentc no devolvió información. Puede requerir permisos de administrador."
                : (enabledLine ?? output.Trim());
            if (detail.Length > 220) detail = detail[..220] + "…";

            if (normalized.Contains("disabled") || normalized.Contains("deshabilitado")) return (false, detail);
            if (normalized.Contains("enabled") || normalized.Contains("habilitado")) return (true, detail);
            return (null, detail);
        }
        catch (Exception ex)
        {
            return (null, $"No se pudo ejecutar reagentc: {ex.Message}");
        }
    }

    private async Task CreatePointAsync()
    {
        if (IsBusy) return;
        var description = RestorePointWindow.Show(Application.Current?.MainWindow,
            $"Cloud Modz - Recuperación - {DateTime.Now:dd/MM/yyyy HH:mm}");
        if (string.IsNullOrWhiteSpace(description)) return;

        IsBusy = true;
        PointStatus = "Creando punto de restauración…";
        try
        {
            var result = await _restorePoints.CreateAsync(description.Trim(), CancellationToken.None);
            PointStatus = result.Message;
            Status = result.Message;
            ProtectionEnabled = result.SystemProtectionEnabled;
            OnPropertyChanged(nameof(ProtectionLabel));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo crear el punto de recuperación.");
            PointStatus = $"No se pudo crear el punto: {ex.Message}";
            Status = PointStatus;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenRecoverySettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:recovery") { UseShellExecute = true });
            Status = "Se abrieron las opciones de recuperación de Windows.";
        }
        catch (Exception ex)
        {
            Status = $"Windows no pudo abrir las opciones de recuperación: {ex.Message}";
        }
    }

    private void OpenSystemRestore()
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