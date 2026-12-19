using System.Diagnostics;
using System.IO;
using System.Windows;
using CloudModz.App.Mvvm;
using CloudModz.App.Services;
using CloudModz.App.Views;
using CloudModz.Infrastructure.Licensing;
using CloudModz.Infrastructure.Persistence;
using CloudModz.Infrastructure.Registry;
using CloudModz.Infrastructure.Security;
using CloudModz.Update;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace CloudModz.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CloudModzOptimizer";

    private readonly UpdateService _updates;
    private readonly UserSettingsStore _settings;
    private readonly ILogger<SettingsViewModel> _logger;

    private bool _startWithWindows;
    private bool _lightweight;
    private string _status = string.Empty;
    private string _serverUrl;
    private string _manifestUrl;
    private string _updateStatus = "Pulsa «Buscar actualización» cuando quieras comprobar si hay una versión nueva.";
    private string _changelog = string.Empty;
    private string _availableVersion = string.Empty;
    private bool _isChecking;
    private bool _isDownloading;
    private double _downloadProgress;
    private UpdateManifest? _manifest;
    private string? _downloadedPath;
    private bool _staged;

    public SettingsViewModel(UpdateService updates, UserSettingsStore settings, ILogger<SettingsViewModel> logger)
    {
        _updates = updates;
        _settings = settings;
        _logger = logger;

        _startWithWindows = IsRegisteredForStartup();
        var loaded = settings.Load();
        // Se muestra la dirección que la app usa de verdad: la guardada o, si está vacía, la de por defecto.
        _serverUrl = App.ResolveServerUrl(loaded.ServerUrl, CloudModz.Licensing.LicenseServerOptions.DefaultBaseUrl);
        _manifestUrl = loaded.UpdateManifestUrl;
        _lightweight = loaded.LightweightMode;

        ToggleStartupCommand = new AsyncRelayCommand(ToggleStartupAsync);
        ToggleLightweightCommand = new RelayCommand(ToggleLightweight);
        OpenDataFolderCommand = new RelayCommand(OpenDataFolder);
        SaveServerUrlCommand = new RelayCommand(SaveServerUrl);
        SaveUrlCommand = new RelayCommand(SaveManifestUrl);
        CheckUpdatesCommand = new AsyncRelayCommand(CheckUpdatesAsync, () => !IsChecking && !IsDownloading);
        DownloadUpdateCommand = new AsyncRelayCommand(DownloadUpdateAsync, () => CanDownload);
        InstallUpdateCommand = new AsyncRelayCommand(InstallUpdateAsync, () => _downloadedPath is not null && !IsDownloading);
        RestartCommand = new RelayCommand(Restart, () => _staged);
        SignOutCommand = new RelayCommand(SignOut, () => App.Session is not null);
        RenewCommand = new RelayCommand(Renew, () => CanRenew);
    }

    public AsyncRelayCommand ToggleStartupCommand { get; }
    public RelayCommand ToggleLightweightCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }
    public RelayCommand SaveServerUrlCommand { get; }
    public RelayCommand SaveUrlCommand { get; }
    public AsyncRelayCommand CheckUpdatesCommand { get; }
    public AsyncRelayCommand DownloadUpdateCommand { get; }
    public AsyncRelayCommand InstallUpdateCommand { get; }
    public RelayCommand RestartCommand { get; }
    public RelayCommand SignOutCommand { get; }
    public RelayCommand RenewCommand { get; }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        private set => Set(ref _startWithWindows, value);
    }

    public bool Lightweight
    {
        get => _lightweight;
        private set => Set(ref _lightweight, value);
    }

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public string ServerUrl
    {
        get => _serverUrl;
        set => Set(ref _serverUrl, value);
    }

    public string ServerUrlHint =>
        $"Servidor en uso. Si lo dejas vacío se usa {CloudModz.Licensing.LicenseServerOptions.DefaultBaseUrl}. " +
        "Reinicia la aplicación después de cambiarlo.";

    public string ManifestUrl
    {
        get => _manifestUrl;
        set
        {
            if (!Set(ref _manifestUrl, value)) return;
            CheckUpdatesCommand.RaiseCanExecuteChanged();
        }
    }

    public string UpdateStatus
    {
        get => _updateStatus;
        private set => Set(ref _updateStatus, value);
    }

    public string Changelog
    {
        get => _changelog;
        private set => Set(ref _changelog, value);
    }

    public string AvailableVersion
    {
        get => _availableVersion;
        private set => Set(ref _availableVersion, value);
    }

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (!Set(ref _isChecking, value)) return;
            CheckUpdatesCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsDownloading
    {
        get => _isDownloading;
        private set
        {
            if (!Set(ref _isDownloading, value)) return;
            CheckUpdatesCommand.RaiseCanExecuteChanged();
            DownloadUpdateCommand.RaiseCanExecuteChanged();
            InstallUpdateCommand.RaiseCanExecuteChanged();
        }
    }

    public double DownloadProgress
    {
        get => _downloadProgress;
        private set => Set(ref _downloadProgress, value);
    }

    public bool CanDownload => _manifest is not null && _downloadedPath is null && !IsDownloading;

    public string Version => "Cloud Modz Optimizer " + UpdateService.CurrentVersion;
    public string DataPath => CloudModz.App.App.DataDirectory;
    public bool IsElevated => Elevation.IsElevated;

    public bool HasSession => App.Session is not null;
    public bool CanRenew => App.Session?.Plan == LicensePlan.Weekly;

    public string LicenseState => App.Session is { } session
        ? session.IsExpired ? "Acceso caducado" : $"Acceso {session.PlanLabel.ToLowerInvariant()} activo"
        : "Sin sesión iniciada";

    public string LicenseDetail => App.Session is { } session
        ? $"Cuenta: {session.UserName} · Plan: {session.PlanLabel} · {session.ExpiryLabel}. " +
          "La key está vinculada a esta cuenta en este equipo y no se guarda en claro."
        : "No hay una cuenta autenticada en esta sesión. Vuelve a abrir la aplicación para entrar.";

    public string SupportNote =>
        "Windows 10 22H2 dejó de recibir soporte de seguridad el 14 de octubre de 2025. " +
        "La aplicación funciona, pero este equipo debe actualizarse a Windows 11 para seguir recibiendo parches.";

    public string UpdatePolicy =>
        "Las actualizaciones se gestionan en la sección Cloud Modz Updater: se consulta GitHub, solo se instala con tu autorización " +
        "y se verifican el hash SHA-256 publicado, la firma del ejecutable y su versión interna. " +
        "La actualización solo reemplaza el EXE: no borra copias de seguridad, perfiles ni historial.";

    private static void Renew()
    {
        if (App.TryRenewAccess()) App.Relaunch();
    }

    private static void SignOut()
    {
        var confirmation = MessageBox.Show(
            "Se cerrará la sesión actual y se volverá a abrir la pantalla de acceso.\n\n¿Quieres continuar?",
            "Cerrar sesión",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);

        if (confirmation == MessageBoxResult.Yes) App.SignOut();
    }

    private static bool IsRegisteredForStartup()
        => RegistryReader.GetString(RegistryHive.CurrentUser, RunKey, ValueName) is not null;

    private void ToggleLightweight()
    {
        var settings = _settings.Load();
        settings.LightweightMode = !settings.LightweightMode;
        _settings.Save(settings);
        Lightweight = settings.LightweightMode;
        App.Lightweight = Lightweight;
        Status = Lightweight
            ? "Modo ligero activado: el próximo arranque no mostrará splash y la monitorización será bajo demanda."
            : "Modo ligero desactivado.";
    }

    private Task ToggleStartupAsync()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                Status = "No se puede registrar el inicio automático desde este ejecutable.";
                return Task.CompletedTask;
            }

            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey(RunKey, writable: true);

            if (key is null)
            {
                Status = "No se pudo abrir la clave de inicio automático.";
                return Task.CompletedTask;
            }

            if (IsRegisteredForStartup())
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                StartWithWindows = false;
                Status = "Cloud Modz Optimizer ya no se abrirá con Windows.";
            }
            else
            {
                key.SetValue(ValueName, $"\"{exe}\" /background", RegistryValueKind.String);
                StartWithWindows = true;
                Status = "Cloud Modz Optimizer se abrirá con Windows.";
            }
        }
        catch (Exception ex)
        {
            Status = $"No se pudo cambiar el inicio automático: {ex.Message}";
        }

        return Task.CompletedTask;
    }

    private void SaveServerUrl()
    {
        var value = (ServerUrl ?? string.Empty).Trim();
        if (value.Length > 0 &&
            (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
             (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
        {
            Status = "El servidor debe ser una URL http:// o https:// válida.";
            return;
        }

        var settings = _settings.Load();
        settings.ServerUrl = value;
        _settings.Save(settings);
        ServerUrl = value;
        Status = value.Length == 0
            ? $"Servidor vacío: se usa {CloudModz.Licensing.LicenseServerOptions.DefaultBaseUrl}."
            : "Servidor de licencias guardado. Reinicia la aplicación para usarlo.";
    }

    private void SaveManifestUrl()
    {
        var settings = _settings.Load();
        settings.UpdateManifestUrl = ManifestUrl.Trim();
        _settings.Save(settings);
        UpdateStatus = string.IsNullOrWhiteSpace(settings.UpdateManifestUrl)
            ? "Sin URL de manifiesto configurada."
            : "URL del manifiesto guardada en la configuración local.";
    }

    private async Task CheckUpdatesAsync()
    {
        SaveManifestUrl();

        if (string.IsNullOrWhiteSpace(ManifestUrl))
        {
            UpdateStatus = "Escribe la URL del manifiesto de actualizaciones (por ejemplo https://tu-servidor/updates/manifest.json).";
            return;
        }

        IsChecking = true;
        UpdateStatus = "Consultando el manifiesto…";
        Changelog = string.Empty;
        AvailableVersion = string.Empty;

        try
        {
            var result = await _updates.CheckAsync(ManifestUrl.Trim(), CancellationToken.None).ConfigureAwait(true);
            UpdateStatus = result.Message;

            if (!result.Ok || result.Manifest is null) return;

            _manifest = result.Manifest;
            AvailableVersion = $"Publicada {result.Manifest.Version}" +
                               (result.Manifest.PublishedUtc is { } published ? $" · {published.ToLocalTime():dd/MM/yyyy}" : string.Empty);
            Changelog = string.IsNullOrWhiteSpace(result.Manifest.Changelog)
                ? "El manifiesto no incluye notas de la versión."
                : result.Manifest.Changelog;

            if (!result.IsNewer)
            {
                _manifest = null;
                AvailableVersion = string.Empty;
            }

            DownloadUpdateCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al comprobar actualizaciones.");
            UpdateStatus = "No se pudo comprobar la actualización: " + ex.Message;
        }
        finally
        {
            IsChecking = false;
            OnPropertyChanged(nameof(CanDownload));
        }
    }

    private async Task DownloadUpdateAsync()
    {
        if (_manifest is null) return;

        IsDownloading = true;
        DownloadProgress = 0;
        UpdateStatus = "Descargando…";

        try
        {
            var progress = new Progress<double>(value => DownloadProgress = Math.Clamp(value, 0, 100));
            var result = await _updates.DownloadAsync(_manifest, progress, CancellationToken.None).ConfigureAwait(true);

            UpdateStatus = result.Message;
            _downloadedPath = result.Ok ? result.Path : null;
            InstallUpdateCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al descargar la actualización.");
            UpdateStatus = "No se pudo descargar la actualización: " + ex.Message;
        }
        finally
        {
            IsDownloading = false;
            OnPropertyChanged(nameof(CanDownload));
            DownloadUpdateCommand.RaiseCanExecuteChanged();
        }
    }

    private async Task InstallUpdateAsync()
    {
        if (_manifest is null || _downloadedPath is null) return;

        var items = new List<ConfirmationItem>
        {
            new("Versión nueva: " + _manifest.Version,
                "Se reemplazará el ejecutable actual por el archivo descargado y verificado.",
                "Riesgo bajo", "Low", true)
        };

        var result = ConfirmationWindow.Show(Application.Current.MainWindow,
            "Instalar actualización",
            items,
            $"Hash SHA-256 verificado: {_manifest.Sha256[..16]}…" + Environment.NewLine +
            "El ejecutable anterior se conserva como CloudModzOptimizer.exe.old por si necesitas volver atrás." + Environment.NewLine +
            "No se tocan copias de seguridad, perfiles ni historial.",
            highRisk: false,
            allowSkip: false,
            skipDefault: false);

        if (!result.Confirmed)
        {
            UpdateStatus = "Instalación cancelada. No se ha modificado nada.";
            return;
        }

        var staging = await _updates.StageAsync(_downloadedPath, _manifest.Sha256, CancellationToken.None).ConfigureAwait(true);
        UpdateStatus = staging.Message;
        _staged = staging.Ok;
        RestartCommand.RaiseCanExecuteChanged();
    }

    private void Restart()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }

            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatus = "No se pudo reiniciar la aplicación: " + ex.Message;
        }
    }

    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(CloudModz.App.App.DataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe",
                $"\"{CloudModz.App.App.DataDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = $"No se pudo abrir la carpeta: {ex.Message}";
        }
    }
}