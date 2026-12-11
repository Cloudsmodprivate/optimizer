using System.Globalization;
using System.IO;
using System.Windows;
using CloudModz.App.Mvvm;
using CloudModz.App.Views;
using CloudModz.Infrastructure.Persistence;
using CloudModz.Update;
using CloudModz.Update.Changelog;
using CloudModz.Update.GitHub;
using CloudModz.Update.Install;
using CloudModz.Update.Policy;
using CloudModz.Update.Services;
using CloudModz.Update.Versioning;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.ViewModels;

/// <summary>Estado de la conexión con GitHub que pinta el indicador de color.</summary>
public enum ConnectionState
{
    Unknown,
    Verifying,
    Connected,
    UpToDate,
    Error
}

/// <summary>Una línea de las notas ya limpia, lista para pintar con sangría y viñeta.</summary>
public sealed record ChangelogLine(string Bullet, string Text, bool IsHeading, double Indent);

/// <summary>
/// Sección "Cloud Modz Updater": comprobación real contra GitHub (o el proxy del servidor), notas de
/// la release, descarga con progreso real, instalación a través de CloudModzUpdater.exe y vuelta atrás.
/// </summary>
public sealed class UpdaterViewModel : ObservableObject
{
    public const string DefaultRepositoryUrl = "https://github.com/Cloudsmodprivate/optimizer";

    private readonly UpdaterService _service;
    private readonly IUpdateInstaller _installer;
    private readonly IGitHubReleaseClient _client;
    private readonly IUpdaterLauncher _launcher;
    private readonly IUpdatePolicyProvider _policy;
    private readonly UserSettingsStore? _settings;
    private readonly ILogger<UpdaterViewModel> _logger;
    private readonly Func<SemVer> _currentVersion;
    private readonly CancellationTokenSource _lifetime = new();

    private string _repositoryUrl;
    private ConnectionState _connection = ConnectionState.Unknown;
    private string _connectionLabel = "Sin verificar";
    private string _connectionDetail = "Pulsa VERIFY para comprobar el repositorio en GitHub.";
    private string _latestVersion = "—";
    private string _publishedLabel = "Sin datos";
    private string _stateTitle = "Comprobando la versión instalada…";
    private string _stateMessage = string.Empty;
    private string _stateKey = "TextMuted";
    private string _releaseTitle = "Notas de la versión";
    private string _statusMessage = "Pulsa CHECK FOR UPDATES para comparar con la última versión publicada.";
    private string _statusKey = "TextSecondary";
    private string _downloadLabel = "Sin descarga en curso";
    private double _downloadPercent;
    private long _downloadReceivedBytes;
    private long? _downloadTotalBytes;
    private bool _isDownloading;
    private bool _isBusy;
    private bool _policyBanner;
    private string _policyMessage = string.Empty;
    private string? _lastBackupVersion;
    private GitHubRelease? _release;
    private PreparedUpdate? _prepared;
    private IReadOnlyList<ChangelogLine> _changelog = [];
    private bool _hasUpdate;
    private bool _isUpToDate;

    public UpdaterViewModel(
        UpdaterService service,
        IUpdateInstaller installer,
        IGitHubReleaseClient client,
        IUpdaterLauncher launcher,
        IUpdatePolicyProvider policy,
        ILogger<UpdaterViewModel> logger,
        UserSettingsStore? settings = null,
        Func<SemVer>? currentVersion = null)
    {
        _service = service;
        _installer = installer;
        _client = client;
        _launcher = launcher;
        _policy = policy;
        _logger = logger;
        _settings = settings;
        _currentVersion = currentVersion ?? (() => ApplicationInfo.SemanticVersion);

        var saved = settings?.Load().UpdateRepositoryUrl;
        _repositoryUrl = string.IsNullOrWhiteSpace(saved) ? DefaultRepositoryUrl : saved;

        VerifyCommand = new AsyncRelayCommand(VerifyAsync, () => !IsBusy);
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => !IsBusy && !IsDownloading);
        DownloadInstallCommand = new AsyncRelayCommand(DownloadAndInstallAsync, () => CanDownloadInstall);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync, () => !IsBusy && !IsDownloading && _lastBackupVersion is not null);
        ResetRepositoryCommand = new RelayCommand(() => RepositoryUrl = DefaultRepositoryUrl);
        OpenRepositoryCommand = new RelayCommand(OpenRepository);
        OpenHistoryCommand = new RelayCommand(OpenHistoryFolder);

        _policy.PolicyChanged += OnPolicyChanged;
        _lastBackupVersion = SafeFindBackup();
        RefreshInstallSummary();

        if (policy.Current.IsBlocking)
        {
            PolicyBanner = true;
            PolicyMessage = _policy.Current.Message
                ?? "El servidor obliga a actualizar antes de seguir. Descarga e instala la versión requerida.";
        }
    }

    public AsyncRelayCommand VerifyCommand { get; }
    public AsyncRelayCommand CheckCommand { get; }
    public AsyncRelayCommand DownloadInstallCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }
    public RelayCommand ResetRepositoryCommand { get; }
    public RelayCommand OpenRepositoryCommand { get; }
    public RelayCommand OpenHistoryCommand { get; }

    public string InstalledVersion => _currentVersion().ToString();

    public string InstalledDetail => "Versión de archivo del ejecutable en ejecución.";

    public string RepositoryUrl
    {
        get => _repositoryUrl;
        set
        {
            if (!Set(ref _repositoryUrl, value)) return;
            CheckCommand.RaiseCanExecuteChanged();
        }
    }

    public string ConnectionKey => _connection switch
    {
        ConnectionState.Connected or ConnectionState.UpToDate => "Success",
        ConnectionState.Verifying => "Warning",
        ConnectionState.Error => "Danger",
        _ => "TextMuted"
    };

    public bool IsVerifying => _connection == ConnectionState.Verifying;

    public string ConnectionLabel
    {
        get => _connectionLabel;
        private set => Set(ref _connectionLabel, value);
    }

    public string ConnectionDetail
    {
        get => _connectionDetail;
        private set => Set(ref _connectionDetail, value);
    }

    public string LatestVersion
    {
        get => _latestVersion;
        private set => Set(ref _latestVersion, value);
    }

    public string PublishedLabel
    {
        get => _publishedLabel;
        private set => Set(ref _publishedLabel, value);
    }

    public string StateTitle
    {
        get => _stateTitle;
        private set => Set(ref _stateTitle, value);
    }

    public string StateMessage
    {
        get => _stateMessage;
        private set => Set(ref _stateMessage, value);
    }

    public string StateKey
    {
        get => _stateKey;
        private set => Set(ref _stateKey, value);
    }

    public string ReleaseTitle
    {
        get => _releaseTitle;
        private set => Set(ref _releaseTitle, value);
    }

    public IReadOnlyList<ChangelogLine> Changelog
    {
        get => _changelog;
        private set => Set(ref _changelog, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => Set(ref _statusMessage, value);
    }

    public string StatusKey
    {
        get => _statusKey;
        private set => Set(ref _statusKey, value);
    }

    public string DownloadLabel
    {
        get => _downloadLabel;
        private set => Set(ref _downloadLabel, value);
    }

    public string DownloadPercentLabel => _downloadTotalBytes is null
        ? FormatPercent(_downloadPercent) + " · " + ReleaseIntegrity.FormatBytes(_downloadReceivedBytes)
        : FormatPercent(_downloadPercent) + " · " + ReleaseIntegrity.FormatBytes(_downloadReceivedBytes) +
          " de " + ReleaseIntegrity.FormatBytes(_downloadTotalBytes.Value);

    public double DownloadPercent
    {
        get => _downloadPercent;
        private set
        {
            if (!Set(ref _downloadPercent, value)) return;
            OnPropertyChanged(nameof(DownloadPercentLabel));
            OnPropertyChanged(nameof(ShowProgress));
        }
    }

    public string DownloadBytesLabel
    {
        get => _downloadLabel;
        private set => Set(ref _downloadLabel, value);
    }

    public bool IsDownloading
    {
        get => _isDownloading;
        private set
        {
            if (!Set(ref _isDownloading, value)) return;
            OnPropertyChanged(nameof(ShowProgress));
            RaiseCommands();
        }
    }

    /// <summary>La barra solo aparece cuando hay una descarga real o ya se completó una.</summary>
    public bool ShowProgress => IsDownloading || DownloadPercent > 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            RaiseCommands();
        }
    }

    public bool PolicyBanner
    {
        get => _policyBanner;
        private set
        {
            if (!Set(ref _policyBanner, value)) return;
            OnPropertyChanged(nameof(PolicyVisibility));
            OnPropertyChanged(nameof(CanSignOut));
        }
    }

    public Visibility PolicyVisibility => PolicyBanner ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Con la actualización obligatoria activa no se ofrece "seguir sin actualizar".</summary>
    public string PolicyMessage
    {
        get => _policyMessage;
        private set => Set(ref _policyMessage, value);
    }

    public bool CanSignOut => !PolicyBanner;

    public bool CanDownloadInstall => _prepared is not null && !IsBusy && !IsDownloading;

    public bool HasUpdate => _hasUpdate;

    public bool IsUpToDate => _isUpToDate;

    public string RestoreLabel => _lastBackupVersion is null
        ? "Restaurar versión anterior"
        : "Restaurar versión " + _lastBackupVersion;

    public string BackupDetail => _lastBackupVersion is null
        ? "Todavía no hay copia de seguridad: se crea automáticamente antes de cada instalación."
        : "Copia disponible: " + _lastBackupVersion + ". El ejecutable actual se guarda antes de restaurar, así que la vuelta atrás también es reversible.";

    public string HistoryDetail => "Cada descarga, verificación e instalación queda en " + Path.Combine(ApplicationInfo.UpdatesDirectory, "historial.json") + ".";

    public async Task InitializeAsync()
    {
        await VerifyAsync().ConfigureAwait(true);
        await CheckAsync().ConfigureAwait(true);
    }

    private void RaiseCommands()
    {
        VerifyCommand.RaiseCanExecuteChanged();
        CheckCommand.RaiseCanExecuteChanged();
        DownloadInstallCommand.RaiseCanExecuteChanged();
        RestoreCommand.RaiseCanExecuteChanged();
    }

    private void OnPolicyChanged(object? sender, UpdatePolicy policy)
    {
        if (!policy.IsBlocking) return;

        PolicyBanner = true;
        PolicyMessage = policy.Message ?? "El servidor ha bloqueado esta versión. Actualiza para seguir usando la aplicación.";
    }

    /// <summary>
    /// El canal beta se guarda por cuenta: un usuario que lo eligió no arrastra a los demás del equipo.
    /// </summary>
    private bool IsBetaChannel
    {
        get
        {
            if (_settings is not { } settings) return false;
            var loaded = settings.Load();
            return loaded.BetaChannel && string.Equals(loaded.BetaChannelUser, App.Session?.UserName, StringComparison.OrdinalIgnoreCase);
        }
    }

    private string? SafeFindBackup()
    {
        try
        {
            return _installer.FindLatestBackupVersion();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void OpenRepository()
    {
        if (!GitHubRepositoryUrl.TryParse(RepositoryUrl, out var repository)) return;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(repository.Normalized) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus("No se pudo abrir el navegador: " + ex.Message, "Danger");
        }
    }

    private void OpenHistoryFolder()
    {
        try
        {
            Directory.CreateDirectory(ApplicationInfo.UpdatesDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe",
                "\"" + ApplicationInfo.UpdatesDirectory + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus("No se pudo abrir la carpeta de actualizaciones: " + ex.Message, "Danger");
        }
    }

    private async Task VerifyAsync()
    {
        if (!GitHubRepositoryUrl.TryParse(RepositoryUrl, out var repository))
        {
            _connection = ConnectionState.Error;
            OnPropertyChanged(nameof(ConnectionKey));
            ConnectionLabel = "URL no válida";
            ConnectionDetail = "Escribe un repositorio con la forma https://github.com/usuario/repositorio.";
            return;
        }

        RepositoryUrl = repository.Normalized;
        IsBusy = true;
        _connection = ConnectionState.Verifying;
        OnPropertyChanged(nameof(ConnectionKey));
        OnPropertyChanged(nameof(IsVerifying));
        ConnectionLabel = "Verificando…";
        ConnectionDetail = "Consultando " + repository.Normalized;

        try
        {
            var probe = await _client.GetRepositoryAsync(repository, _lifetime.Token).ConfigureAwait(true);
            _connection = probe.Status == RepositoryStatus.Ok ? ConnectionState.Connected : ConnectionState.Error;
            ConnectionLabel = probe.Status switch
            {
                RepositoryStatus.Ok => probe.IsPrivate ? "Conectado · repositorio privado" : "Conectado",
                RepositoryStatus.NotFound => "No encontrado",
                RepositoryStatus.Forbidden => "Privado sin autorización",
                RepositoryStatus.RateLimited => "Límite de GitHub",
                _ => "Sin conexión"
            };
            ConnectionDetail = probe.Status == RepositoryStatus.Ok
                ? (probe.FullName ?? repository.Normalized) + " · " + (probe.Description ?? "sin descripción") + " · " + probe.Message
                : probe.Message;
        }
        catch (OperationCanceledException)
        {
            _connection = ConnectionState.Error;
            ConnectionLabel = "Cancelado";
        }
        finally
        {
            OnPropertyChanged(nameof(ConnectionKey));
            OnPropertyChanged(nameof(IsVerifying));
            IsBusy = false;
        }
    }

    private async Task CheckAsync()
    {
        if (!GitHubRepositoryUrl.TryParse(RepositoryUrl, out var repository))
        {
            SetState("URL no válida", "Escribe un repositorio con la forma https://github.com/usuario/repositorio.", "Danger");
            SetStatus("La URL del repositorio no es válida.", "Danger");
            return;
        }

        IsBusy = true;
        SetStatus("Consultando el repositorio…", "TextSecondary");

        try
        {
            var channel = IsBetaChannel ? UpdateChannel.Beta : UpdateChannel.Stable;
            var status = new Progress<string>(text => SetStatus(text, "TextSecondary"));
            var result = await _service.CheckAsync(repository.Normalized, channel, status, _lifetime.Token).ConfigureAwait(true);

            _release = result.Release;
            _prepared = null;
            _hasUpdate = result.HasUpdate;
            _isUpToDate = result.Outcome == CheckOutcome.UpToDate && !PolicyBanner;
            OnPropertyChanged(nameof(HasUpdate));
            OnPropertyChanged(nameof(IsUpToDate));
            DownloadInstallCommand.RaiseCanExecuteChanged();

            if (result.Blocked || result.UpdateRequired)
            {
                PolicyBanner = true;
                PolicyMessage = _policy.Current.Message ?? "El servidor obliga a actualizar a la última versión disponible.";
            }

            LatestVersion = result.Release is null ? "—" : result.Release.DisplayVersion;
            PublishedLabel = result.Release?.PublishedUtc is { } published
                ? published.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture)
                : "Sin fecha de publicación";

            ReleaseTitle = result.Release is null ? "Notas de la versión" : "Novedades de la versión " + result.Release.DisplayVersion;
            Changelog = ParseNotes(result.Release);

            switch (result.Outcome)
            {
                case CheckOutcome.UpdateAvailable:
                    SetState(PolicyBanner ? "Actualización obligatoria" : "Actualización disponible",
                        result.Message + " Pulsa DOWNLOAD AND INSTALL para descargarla.", PolicyBanner ? "Warning" : "AccentBright");
                    SetConnection(result.Source == ReleaseSource.Server ? "Conectado · servidor" : "Conectado", ConnectionState.Connected);
                    await PrepareDownloadAsync().ConfigureAwait(true);
                    SetStatus(result.Message, PolicyBanner ? "Warning" : "Success");
                    break;

                case CheckOutcome.UpToDate:
                    SetState("Ya tienes la última versión", result.Message, PolicyBanner ? "Warning" : "Success");
                    SetConnection("Sin actualizaciones", ConnectionState.UpToDate);
                    SetStatus(result.Message, "Success");
                    DownloadLabel = "No hay nada que descargar";
                    DownloadPercent = 0;
                    break;

                case CheckOutcome.BlockedByPolicy:
                    SetState("Actualización obligatoria", result.Message, "Warning");
                    SetStatus(result.Message, "Warning");
                    DownloadLabel = "La versión publicada no cumple la política del servidor";
                    break;

                case CheckOutcome.RepositoryNotFound:
                    SetState("Repositorio no disponible", result.Message, "Danger");
                    SetConnection("No encontrado", ConnectionState.Error);
                    SetStatus(result.Message, "Danger");
                    break;

                case CheckOutcome.RepositoryPrivate:
                    SetState("Repositorio privado sin autorización", result.Message, "Danger");
                    SetConnection("Acceso denegado", ConnectionState.Error);
                    SetStatus(result.Message, "Danger");
                    break;

                default:
                    SetState("No se pudo comprobar", result.Message, "Danger");
                    SetConnection(result.Outcome == CheckOutcome.RateLimited ? "Límite de GitHub" : "Sin conexión", ConnectionState.Error);
                    SetStatus(result.Message, "Danger");
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            SetStatus("Comprobación cancelada.", "TextSecondary");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al comprobar actualizaciones.");
            SetState("Error al comprobar", ex.Message, "Danger");
            SetStatus("No se pudo comprobar la actualización: " + ex.Message, "Danger");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SetConnection(string label, ConnectionState state)
    {
        ConnectionLabel = label;
        _connection = state;
        OnPropertyChanged(nameof(ConnectionKey));
        OnPropertyChanged(nameof(IsVerifying));
    }

    private async Task PrepareDownloadAsync()
    {
        _prepared = null;
        DownloadInstallCommand.RaiseCanExecuteChanged();

        if (_release is null || !_hasUpdate) return;

        var asset = _release.FindExecutable();
        if (asset is null)
        {
            SetStatus("La release no incluye ningún ejecutable ni paquete instalable.", "Danger");
            DownloadLabel = "La release no publica el ejecutable";
            return;
        }

        var hash = await _service.ResolveExpectedHashAsync(_release, asset, _lifetime.Token).ConfigureAwait(true);
        if (hash is null)
        {
            SetStatus("La release no publica el SHA-256 del archivo: por seguridad no se instala.", "Warning");
            DownloadLabel = "Sin hash publicado · no se puede verificar";
            return;
        }

        DownloadLabel = asset.Name + " · " + (asset.SizeBytes is { } size ? ReleaseIntegrity.FormatBytes(size) : "tamaño desconocido");
        DownloadPercent = 0;
        _downloadReceivedBytes = 0;
        _downloadTotalBytes = asset.SizeBytes;
        OnPropertyChanged(nameof(DownloadPercentLabel));
    }

    private async Task DownloadAndInstallAsync()
    {
        if (_release is null) return;

        var asset = _release.FindExecutable();
        if (asset is null)
        {
            SetStatus("La release no incluye ningún ejecutable.", "Danger");
            return;
        }

        var hash = await _service.ResolveExpectedHashAsync(_release, asset, _lifetime.Token).ConfigureAwait(true);
        if (hash is null)
        {
            SetStatus("La release no publica el SHA-256 del archivo: por seguridad no se instala.", "Warning");
            return;
        }

        if (!_launcher.IsAvailable)
        {
            SetStatus("No se encontró CloudModzUpdater.exe junto al programa. Descarga el paquete completo de la versión nueva.", "Danger");
            return;
        }

        var confirmed = ConfirmationWindow.Show(Application.Current?.MainWindow,
            "Se va a instalar la versión " + _release.DisplayVersion,
            [
                new ConfirmationItem("Versión nueva: " + _release.DisplayVersion,
                    "Se descarga, se verifica y se reemplaza el ejecutable actual.", "Riesgo bajo", "Success", true),
                new ConfirmationItem("Copia de seguridad",
                    "El ejecutable actual se guarda antes de reiniciar la aplicación.", "Riesgo bajo", "Success", false)
            ],
            "SHA-256 publicado: " + hash[..16] + "…" + Environment.NewLine +
            "Se comprueban el hash, la firma Authenticode y la versión interna del ejecutable." + Environment.NewLine +
            "La aplicación se cerrará y se volverá a abrir con la versión nueva. Copia de datos: " + Path.Combine(ApplicationInfo.UpdatesDirectory, "backup"),
            highRisk: false, allowSkip: false, skipDefault: false);

        if (!confirmed.Confirmed)
        {
            SetStatus("Instalación cancelada. No se ha modificado nada.", "TextSecondary");
            return;
        }

        IsDownloading = true;
        DownloadPercent = 0;
        _downloadReceivedBytes = 0;
        _downloadTotalBytes = asset.SizeBytes;
        OnPropertyChanged(nameof(DownloadPercentLabel));
        SetStatus("Descargando " + _release.DisplayVersion + "…", "TextSecondary");

        try
        {
            var progress = new Progress<DownloadProgress>(p =>
            {
                _downloadReceivedBytes = p.BytesReceived;
                _downloadTotalBytes = p.TotalBytes;
                DownloadPercent = p.HasTotal ? p.Percent : 0;
                OnPropertyChanged(nameof(DownloadPercentLabel));
            });

            var prepared = await _installer.PrepareAsync(asset.DownloadUrl, _release.DisplayVersion, asset.SizeBytes, hash, progress, _lifetime.Token)
                .ConfigureAwait(true);

            if (!prepared.Verification.Ok)
            {
                _prepared = null;
                DownloadPercent = 0;
                SetStatus(prepared.Verification.Message, "Danger");
                DownloadLabel = "Verificación fallida: archivo descartado";
                return;
            }

            _prepared = prepared;
            DownloadPercent = 100;
            SetStatus("Descarga verificada. Iniciando el instalador…", "Success");

            var install = await _installer.InstallAsync(prepared, _lifetime.Token).ConfigureAwait(true);
            switch (install.Status)
            {
                case InstallStatus.Applied:
                    SetStatus("Versión " + _release.DisplayVersion + " aplicada y verificada. La aplicación se reiniciará ahora.", "Success");
                    await Task.Delay(600).ConfigureAwait(true);
                    HideAndExit();
                    break;

                case InstallStatus.RolledBack:
                    SetStatus("El arranque de la versión nueva falló y se restauró la copia anterior. " + install.Message, "Warning");
                    break;

                case InstallStatus.Unavailable:
                    SetStatus(install.Message, "Danger");
                    break;

                default:
                    SetStatus(install.Message, "Danger");
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            SetStatus("Descarga cancelada. Vuelve a pulsar DOWNLOAD AND INSTALL para reanudarla.", "TextSecondary");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al descargar o instalar la actualización.");
            SetStatus("No se pudo instalar la actualización: " + ex.Message, "Danger");
        }
        finally
        {
            IsDownloading = false;
            OnPropertyChanged(nameof(ShowProgress));
            _lastBackupVersion = SafeFindBackup();
            RefreshInstallSummary();
        }
    }

    private async Task RestoreAsync()
    {
        if (_lastBackupVersion is null) return;

        var confirmed = ConfirmationWindow.Show(Application.Current?.MainWindow,
            "Se va a restaurar la versión " + _lastBackupVersion,
            [new ConfirmationItem("Volver a " + _lastBackupVersion,
                "Se reemplaza el ejecutable actual por la copia verificada.", "Riesgo bajo", "Warning", true)],
            "La copia se comprueba con su hash antes de tocar nada. " + BackupDetail,
            highRisk: false, allowSkip: false, skipDefault: false);

        if (!confirmed.Confirmed)
        {
            SetStatus("Restauración cancelada.", "TextSecondary");
            return;
        }

        IsDownloading = true;
        SetStatus("Restaurando la versión " + _lastBackupVersion + "…", "TextSecondary");

        try
        {
            var result = await _installer.ApplyBackupAsync(_lastBackupVersion, _lifetime.Token).ConfigureAwait(true);
            if (result.Ok)
            {
                SetStatus("Versión " + _lastBackupVersion + " restaurada. La aplicación se reiniciará.", "Success");
                await Task.Delay(600).ConfigureAwait(true);
                HideAndExit();
            }
            else
            {
                SetStatus(result.Message, result.Status == InstallStatus.RolledBack ? "Warning" : "Danger");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo al restaurar la versión anterior.");
            SetStatus("No se pudo restaurar la versión anterior: " + ex.Message, "Danger");
        }
        finally
        {
            IsDownloading = false;
            _lastBackupVersion = SafeFindBackup();
            RefreshInstallSummary();
        }
    }

    /// <summary>
    /// Cierra la aplicación para que el updater pueda mover el EXE. El updater ya conoce el PID y
    /// espera a que este proceso termine antes de tocar el archivo.
    /// </summary>
    private static void HideAndExit()
    {
        var application = Application.Current;
        if (application is null) return;

        application.Dispatcher.Invoke(() =>
        {
            application.MainWindow?.Hide();
            application.Shutdown();
        });
    }

    private void RefreshInstallSummary()
    {
        OnPropertyChanged(nameof(RestoreLabel));
        OnPropertyChanged(nameof(BackupDetail));
        RestoreCommand.RaiseCanExecuteChanged();
    }

    private static IReadOnlyList<ChangelogLine> ParseNotes(GitHubRelease? release)
    {
        if (release is null) return [];

        return ChangelogParser.Parse(release.Notes)
            .Select(entry => new ChangelogLine(
                entry.Kind == ChangelogKind.Bullet ? "•" : string.Empty,
                entry.Text,
                entry.Kind == ChangelogKind.Heading,
                entry.Indent * 14))
            .ToList();
    }

    private void SetState(string title, string message, string key)
    {
        StateTitle = title;
        StateMessage = message;
        StateKey = key;
    }

    private void SetStatus(string message, string key)
    {
        StatusMessage = message;
        StatusKey = key;
    }

    public static string FormatPercent(double value) => value.ToString("0", CultureInfo.CurrentCulture) + " %";
}
