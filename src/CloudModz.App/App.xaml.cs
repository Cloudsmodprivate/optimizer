using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CloudModz.App.Diagnostics;
using CloudModz.App.Logging;
using CloudModz.App.Services;
using CloudModz.App.ViewModels;
using CloudModz.App.Views;
using CloudModz.Backup;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Hardware;
using CloudModz.Infrastructure.Journal;
using CloudModz.Infrastructure.Licensing;
using CloudModz.Licensing;
using CloudModz.Update;
using CloudModz.Update.GitHub;
using CloudModz.Update.Install;
using CloudModz.Update.Policy;
using CloudModz.Update.Services;
using CloudModz.Optimization.Catalog;
using CloudModz.Optimization.Compatibility;
using CloudModz.Optimization.Engine;
using CloudModz.Gaming.GameMode;
using CloudModz.Optimization.Maintenance;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CloudModz.App;

public partial class App : Application
{
    private ServiceProvider? _services;
    private ILogger<App>? _logger;
    private Mutex? _singleInstance;
    private static LicensingClient? _licensing;
    private static ILicensingGateway? _gateway;
    private static IUpdatePolicyProvider? _updatePolicy;

    /// <summary>PolÃ­tica de versiones Ãºnica del proceso: la comparten el acceso y las actualizaciones.</summary>
    public static UpdatePolicyProvider UpdatePolicyProviderInstance { get; } = new();

    /// <summary>Almacén de la política de licencias que entrega el servidor.</summary>
    private static readonly PolicyStore _policyStore = new();
    private static LicenseValidationService? _licenseValidation;
    private bool _restartForLogin;

    /// <summary>Modo ligero activo: evita splash y monitorización periódica.</summary>
    public static bool Lightweight { get; internal set; }

    /// <summary>Cuenta autenticada en este proceso. Es null en los modos de diagnóstico.</summary>
    public static AuthSession? Session { get; private set; }

    /// <summary>Cómo se concedió el acceso: servidor, local o ventana graciosa sin conexión.</summary>
    public static AccessContext? Access { get; private set; }

    /// <summary>Licencias con servidor delante y CMZ1 detrás. Null en los modos de diagnóstico.</summary>
    public static LicensingClient? Licensing => _licensing;

    /// <summary>Política de versiones recibida del servidor: la comparte la sección de actualizaciones.</summary>
    public static IUpdatePolicyProvider UpdatePolicy => _updatePolicy ??= new UpdatePolicyProvider();

    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudModz", "Optimizer");

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            StartupLog.Write("OnStartup.");
            StartupCore(e);
        }
        catch (Exception ex)
        {
            StartupLog.Write("Fallo en OnStartup.", ex);
            try
            {
                MessageBox.Show(
                    "Cloud Modz Optimizer no pudo abrir la pantalla de acceso.\n\n" + ex.Message +
                    "\n\nSe guardó un informe en:\n" + StartupLog.FilePath,
                    "Cloud Modz Optimizer", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // El registro ya quedó escrito.
            }

            Shutdown(1);
        }
    }

    private void StartupCore(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        var renderDirectory = Diagnostics.RenderArguments.GetOutputDirectory(e.Args);
        var catalogPath = Diagnostics.CatalogExport.GetOutputPath(e.Args);
        var benchPath = Diagnostics.BenchmarkExport.GetOutputPath(e.Args);
        var automation = renderDirectory is not null || catalogPath is not null || benchPath is not null;

        if (!automation)
        {
            _singleInstance = new Mutex(initiallyOwned: true, @"Local\CloudModzOptimizer.SingleInstance", out var created);
            if (!created)
            {
                MessageBox.Show(
                    "Cloud Modz Optimizer ya está abierto. Usa la ventana existente para no duplicar procesos ni monitorización.",
                    "Cloud Modz Optimizer", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(0);
                return;
            }
        }

        if (automation)
        {
            if (!TryBuildServices())
            {
                Shutdown(1);
                return;
            }

            if (renderDirectory is not null) { _ = RunRenderModeAsync(renderDirectory); return; }
            if (catalogPath is not null)
            {
                var total = Diagnostics.CatalogExport.Write(catalogPath);
                _logger?.LogInformation("Catálogo exportado en {Path}: {Total} ajustes", catalogPath, total);
                Shutdown(0);
                return;
            }
            if (benchPath is not null) { _ = RunBenchmarkModeAsync(benchPath); return; }
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var accountsPath = Path.Combine(DataDirectory, "accounts.json");
        StartupLog.Write($"Creando servicio de cuentas: {accountsPath}");
        var authentication = new AuthenticationService(accountsPath);
        _licensing = CreateLicensing(accountsPath, authentication);
        _gateway = new ServerAwareLicensingGateway(_licensing, authentication);
        ServerContentState.SetReporter((id, outcome) => _gateway!.ReportOptimizationUsageAsync(id, outcome, CancellationToken.None));

        Infrastructure.Persistence.CredentialVault.TryLoad(out var storedCredential);
        var login = new LoginWindow(_gateway!, initialUserName: storedCredential?.UserName, initialPassword: storedCredential?.Password);

        StartupLog.Write("Mostrando pantalla de acceso.");
        var loginResult = login.ShowDialog();
        StartupLog.Write($"Pantalla de acceso cerrada. Resultado: {loginResult?.ToString() ?? "null"}.");

        if (loginResult != true || login.Session is null)
        {
            Shutdown(0);
            return;
        }

        Session = login.Session;
        Access = login.Access;
        RememberSession(login.Session);

        // La política de versiones manda antes de montar la ventana principal: si el servidor bloquea
        // esta versión, la aplicación no continúa sin actualizar.
        EnforceUpdatePolicyAtStartup(login.Session);

        var startupSettings = new Infrastructure.Persistence.UserSettingsStore().Load();
        Lightweight = startupSettings.LightweightMode;

        var splash = new SplashWindow();
        if (!Lightweight && startupSettings.SplashEnabled)
        {
            splash.Show();
            _ = splash.PlayAsync();
        }

        StartLicenseValidation();
        _ = StartAsync(splash);
    }

    /// <summary>Construye el contenedor una sola vez y deja constancia del tiempo real de cada etapa.</summary>
    private bool TryBuildServices()
    {
        if (_services is not null) return true;

        try
        {
            _services = Diagnostics.StartupSession.Current.Measure(
                "services", "Servicios, catálogo y registro", BuildServices);
            _logger = _services.GetRequiredService<ILogger<App>>();
            _logger.LogInformation("Cloud Modz Optimizer iniciado. Elevado: {Elevated}", Infrastructure.Security.Elevation.IsElevated);
            StartupLog.Write("Servicios construidos.");
            return true;
        }
        catch (Exception ex)
        {
            StartupLog.Write("Fallo al construir los servicios.", ex);
            var report = Diagnostics.StartupSession.Current.Write();
            _logger?.LogCritical(ex, "Fallo al construir los servicios.");
            MessageBox.Show(
                "No se pudo preparar el motor de optimización.\n\n" + ex.Message +
                "\n\nInforme de arranque:\n" + (report ?? Diagnostics.StartupSession.Current.SnapshotPath),
                "Cloud Modz Optimizer", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private async Task RunBenchmarkModeAsync(string path)
    {
        try
        {
            var services = _services!;
            var suite = services.GetRequiredService<Benchmark.BenchmarkSuite>();
            var detector = services.GetRequiredService<CloudModz.Hardware.IHardwareDetector>();
            var hardware = await detector.DetectAsync(CancellationToken.None).ConfigureAwait(false);
            var machine = $"{hardware.Cpu.Name.Display} · {hardware.PrimaryGpuName} · {hardware.TotalMemoryBytes.Value / 1024 / 1024 / 1024} GB";

            var (run, measured) = await Diagnostics.BenchmarkExport.WriteAsync(suite, path, machine, CancellationToken.None)
                .ConfigureAwait(false);

            var store = services.GetRequiredService<Benchmark.BenchmarkStore>();
            await store.SaveAsync(run, CancellationToken.None).ConfigureAwait(false);

            _logger?.LogInformation("Benchmark escrito en {Path}: {Count} métricas medidas", path, measured);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Fallo al ejecutar el benchmark de consola.");
        }
        finally
        {
            Dispatcher.Invoke(() => Shutdown(0));
        }
    }

    private async Task StartAsync(SplashWindow splash)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var session = Diagnostics.StartupSession.Current;
        StartupLog.Write("Iniciando servicios y panel.");

        try
        {
            splash.SetProgress(8, "PREPARANDO EL MOTOR", "Construyendo catálogo y servicios…");
            if (!TryBuildServices())
            {
                splash.SetError("No se pudo preparar el motor. Se abrió el informe de error.");
                await Task.Delay(900);
                splash.Close();
                Shutdown(1);
                return;
            }

            var services = _services!;
            var catalog = services.GetRequiredService<IReadOnlyList<TweakDefinition>>();
            splash.SetProgress(30, "CATÁLOGO CARGADO",
                $"{catalog.Count} ajustes únicos · {catalog.Select(t => t.Category).Distinct().Count()} categorías activas");

            var viewModel = services.GetRequiredService<MainViewModel>();
            var progress = new Progress<Diagnostics.StartupProgress>(p => splash.SetProgress(p.Percent, p.Message));
            await session.MeasureAsync("hardware-ui", "Detección de hardware y panel",
                async () => { await viewModel.InitializeAsync(progress); return true; });

            splash.SetProgress(92, "MOSTRANDO PANEL DE CONTROL", "Preparando ventana principal…");
            var window = services.GetRequiredService<MainWindow>();
            window.DataContext = viewModel;
            ApplyDarkTitleBar(window);
            MainWindow = window;
            window.Show();
            StartupLog.Write("Ventana principal visible.");
            ShutdownMode = ShutdownMode.OnMainWindowClose;

            splash.SetProgress(100, "LISTO", "Cloud Modz Optimizer está preparado.");
            session.Add("ui", "Ventana principal visible", "OK", started.Elapsed.TotalMilliseconds);

            // El splash no desaparece antes de que el ojo registre la marca, pero nunca espera 3 s fijos.
            var remaining = 1200 - started.Elapsed.TotalMilliseconds;
            if (remaining > 0) await Task.Delay(TimeSpan.FromMilliseconds(remaining));

            splash.Close();
            session.Write();
        }
        catch (Exception ex)
        {
            StartupLog.Write("Fallo al iniciar la interfaz.", ex);
            session.Fail("startup", "Arranque de la interfaz", ex, started.Elapsed.TotalMilliseconds);
            var report = session.Write();
            _logger?.LogCritical(ex, "Fallo al iniciar la aplicación.");
            splash.SetError(ex.Message);
            await Task.Delay(900);
            splash.Close();
            MessageBox.Show(
                "No se pudo iniciar Cloud Modz Optimizer.\n\n" + ex.Message +
                "\n\nInforme de arranque:\n" + (report ?? session.SnapshotPath) +
                "\n\nRegistro:\n" + Path.Combine(DataDirectory, "logs"),
                "Cloud Modz Optimizer", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task RunRenderModeAsync(string outputDirectory)
    {
        try
        {
            await Diagnostics.UiSnapshot.RunAsync(_services!, outputDirectory);
        }
        catch (Exception ex)
        {
            _logger?.LogCritical(ex, "Fallo al generar las capturas de interfaz.");
        }
        finally
        {
            Shutdown(0);
        }
    }

    private static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();

        var logDirectory = Path.Combine(DataDirectory, "logs");
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(new FileLoggerProvider(logDirectory));
        });

        var catalog = TweakCatalog.Build();
        services.AddSingleton(catalog);
        services.AddSingleton<IJournal>(_ => new FileJournal());
        services.AddSingleton<IHardwareDetector, HardwareDetector>();
        services.AddSingleton<CompatibilityEvaluator>();
        services.AddSingleton<TweakEngine>();
        services.AddSingleton<ITweakEngine>(sp => new Services.ReportingTweakEngine(sp.GetRequiredService<TweakEngine>()));
        services.AddSingleton<ISystemRestorer, SystemRestorer>();
        services.AddSingleton<RestorePointService>();
        services.AddSingleton(_ => new Infrastructure.Persistence.UserSettingsStore());
        services.AddSingleton<ConfirmationService>();
        services.AddSingleton<Benchmark.BenchmarkStore>();
        services.AddSingleton<Benchmark.BenchmarkSuite>();
        services.AddSingleton<Update.UpdateService>();
        services.AddSingleton<UpdaterViewModel>();
        services.AddSingleton(_ => UpdatePolicyProviderInstance);
        services.AddSingleton<IUpdatePolicyProvider>(sp => sp.GetRequiredService<UpdatePolicyProvider>());
        services.AddSingleton(_ => new UpdateHistoryStore());
        services.AddSingleton<IUpdaterLauncher>(_ => new UpdaterLauncher());
        services.AddSingleton<IUpdateDownloader>(sp => new UpdateDownloader(new HttpClient { Timeout = TimeSpan.FromMinutes(10) },
            record: entry => sp.GetRequiredService<UpdateHistoryStore>().Append(entry)));
        services.AddSingleton<IUpdateInstaller>(sp => new UpdateInstaller(
            sp.GetRequiredService<IUpdateDownloader>(),
            sp.GetRequiredService<IUpdaterLauncher>(),
            sp.GetRequiredService<UpdateHistoryStore>()));
        services.AddSingleton<IGitHubReleaseClient>(sp =>
        {
            var settings = sp.GetRequiredService<Infrastructure.Persistence.UserSettingsStore>().Load();
            var api = ResolveServerUrl(settings.ServerUrl, LicenseServerOptions.DefaultBaseUrl);
            return new GitHubReleaseClient(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, api);
        });
        services.AddSingleton(sp => new UpdaterService(
            sp.GetRequiredService<IGitHubReleaseClient>(),
            sp.GetRequiredService<IUpdatePolicyProvider>(),
            () => Update.ApplicationInfo.Version,
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) }));
        services.AddSingleton<CleanupService>();
        services.AddSingleton<CloudModz.Hardware.Cooling.CoolingService>();
        services.AddSingleton<MemoryOptimizer>();
        services.AddSingleton<IGameModeService, GameModeService>();
        services.AddSingleton<OverlayViewModel>();
        services.AddSingleton<OverlayController>();

        services.AddSingleton<MainViewModel>();
        services.AddSingleton<Services.LiveMetricsService>();
        services.AddSingleton<Services.CpuMonitorService>();
        services.AddTransient<CpuMonitorViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<TweaksViewModel>();
        services.AddTransient<BenchmarksViewModel>();
        services.AddTransient<ProfilesViewModel>();
        services.AddTransient<HistoryViewModel>();
        services.AddTransient<HardwareViewModel>();
        services.AddTransient<CleanupViewModel>();
        services.AddTransient<GamingViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<CoolingViewModel>();
        services.AddTransient<DiagnosticsViewModel>();
        services.AddTransient<QuickOptimizationViewModel>();
        services.AddTransient<SmartRecommendationsViewModel>();
        services.AddTransient<RestorationCenterViewModel>();
        services.AddTransient<PcRecoveryViewModel>();

        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }

    /// <summary>Título de ventana oscuro nativo en Windows 10 1809+ y Windows 11.</summary>
    public static void ApplyDarkTitleBar(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).EnsureHandle();
            var enabled = 1;
            // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 19041+ / Win11), 19 = build anterior.
            if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
            }
        }
        catch
        {
            // Cosmético: si falla, la ventana mantiene el título claro.
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        StartupLog.Write("Excepción no controlada en la interfaz.", e.Exception);
        _logger?.LogError(e.Exception, "Excepción no controlada en la interfaz.");
        MessageBox.Show(
            "Se produjo un error inesperado.\n\n" + e.Exception.Message + "\n\nLa operación en curso se detuvo. Revisa el registro en:\n" + Path.Combine(DataDirectory, "logs"),
            "Cloud Modz Optimizer", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        StartupLog.Write("Excepción no controlada del dominio.", e.ExceptionObject as Exception);
        _logger?.LogCritical(e.ExceptionObject as Exception, "Excepción no controlada del dominio.");
    }

    /// <summary>
    /// Cierra la sesión y reinicia el proceso para volver a la pantalla de acceso. Antes avisa al
    /// servidor (best effort) y comprueba la política: con actualización obligatoria no se sale.
    /// </summary>
    public static void SignOut()
    {
        if (UpdatePolicy.Current.IsBlocking)
        {
            UserNotifier.Warning("Actualización obligatoria",
                "El servidor ha bloqueado esta versión. Cierra sesión solo después de instalar la actualización.");
            Relaunch();
            return;
        }

        if (_licensing is not null)
        {
            try
            {
                _licensing.LogoutAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
            {
                // Sin servidor el cierre de sesión local sigue siendo inmediato.
            }
        }

        Relaunch();
    }

    /// <summary>Abre el diálogo de renovación para la cuenta actual.</summary>
    public static bool TryRenewAccess()
    {
        if (Session is null) return false;

        var authentication = new AuthenticationService(Path.Combine(DataDirectory, "accounts.json"));
        var gateway = _gateway ?? new ServerAwareLicensingGateway(
            CreateLicensing(Path.Combine(DataDirectory, "accounts.json"), authentication), authentication);
        var dialog = new LoginWindow(gateway, LoginMode.Renew, Session.UserName)
        {
            Owner = Current?.MainWindow
        };

        return dialog.ShowDialog() == true && dialog.Session is not null;
    }

    /// <summary>Reinicia la aplicación liberando antes la instancia única.</summary>
    public static void Relaunch()
    {
        if (Current is not App app) return;
        app._restartForLogin = true;
        app.Shutdown(0);
    }

    /// <summary>
    /// Bloqueo de arranque por política de versiones: si el servidor exige actualizar, la aplicación
    /// no continúa y solo deja actualizar ahora o salir.
    /// </summary>
    private static void EnforceUpdatePolicyAtStartup(AuthSession session)
    {
        if (!UpdatePolicy.Current.IsBlocking) return;

        var available = UpdatePolicy.Current.LatestVersion ?? UpdatePolicy.Current.MinimumVersion;
        var choice = Views.UpdateRequiredWindow.Show(UpdatePolicy.Current.Message ?? string.Empty, ApplicationInfo.Version, available);

        if (choice == Views.UpdateRequiredChoice.UpdateNow)
        {
            OpenUpdater();
        }

        BlockedAtStartup = true;
        Current?.Shutdown(0);
    }

    /// <summary>La política bloqueó esta versión en el arranque.</summary>
    private static bool BlockedAtStartup { get; set; }

    private static void StartLicenseValidation()
    {
        if (_gateway is null) return;

        var policy = UpdatePolicyProviderInstance;

        _licenseValidation = new LicenseValidationService(_gateway, policy);
        _licenseValidation.AccessLapsed += (_, result) =>
        {
            var title = result.Outcome switch
            {
                ValidationOutcome.EmergencyStop => "Servicio detenido por emergencia",
                ValidationOutcome.Maintenance => "Servicio en mantenimiento",
                ValidationOutcome.AccountBlocked => "Acceso bloqueado",
                _ => "Acceso no válido"
            };
            var dispatcher = Current?.Dispatcher;
            if (dispatcher is null)
            {
                UserNotifier.Enqueue(title, result.Message, "Danger");
                return;
            }

            dispatcher.InvokeAsync(() =>
            {
                UserNotifier.Show(title, result.Message, "Danger");
                Relaunch();
            });
        };
        _licenseValidation.UpdateRequired += (_, policyValue) =>
        {
            var window = Current?.MainWindow;
            window?.Dispatcher.InvokeAsync(() =>
            {
                var decision = Views.UpdateRequiredWindow.Show(policyValue.Message ?? string.Empty, ApplicationInfo.Version,
                    policyValue.LatestVersion ?? policyValue.MinimumVersion);

                if (decision == Views.UpdateRequiredChoice.UpdateNow) OpenUpdater();
                else Current?.Shutdown(0);
            });
        };

        _licenseValidation.Start();
        _ = _licenseValidation.RunOnceAsync(_licenseValidation.LifetimeToken);
    }

    /// <summary>Abre la sección "Cloud Modz Updater" en la ventana principal.</summary>
    public static void OpenUpdater()
    {
        if (Current?.MainWindow?.DataContext is MainViewModel main)
        {
            main.SelectedIndex = MainViewModel.UpdaterRoute;
            return;
        }

        UserNotifier.Enqueue("Cloud Modz Updater", "La ventana principal todavía no está lista. Vuelve a pulsar 'Actualizar ahora'.", "Warning");
    }

    private static void RememberSession(AuthSession session)
    {
        TryBuildSettings(out var settings);
        if (settings is null) return;

        var loaded = settings.Load();
        if (!string.Equals(loaded.LastUserName, session.UserName, StringComparison.Ordinal))
        {
            loaded.LastUserName = session.UserName;
            settings.Save(loaded);
        }
    }

    private static void TryBuildSettings(out Infrastructure.Persistence.UserSettingsStore? settings)
    {
        try
        {
            settings = new Infrastructure.Persistence.UserSettingsStore();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            settings = null;
        }
    }

    /// <summary>Servidor configurado en preferencias o, en su defecto, el de desarrollo.</summary>
    private static LicenseServerOptions BuildLicenseOptions()
    {
        var store = new Infrastructure.Persistence.UserSettingsStore();
        var settings = store.Load();
        var url = ResolveServerUrl(settings.ServerUrl, LicenseServerOptions.DefaultBaseUrl);
        var grace = TimeSpan.FromHours(Math.Clamp(settings.GraceHours, 1, 24 * 30));
        return new LicenseServerOptions(url, grace, TimeSpan.FromSeconds(8));
    }

    /// <summary>
    /// URL efectiva del servidor. Vacía usa <see cref="LicenseServerOptions.DefaultBaseUrl"/>. Un binario
    /// publicado ignora además <c>http://localhost</c>: esa dirección solo funciona en el equipo del
    /// desarrollador y dejaría a los usuarios sin poder entrar.
    /// </summary>
    internal static string ResolveServerUrl(string? savedUrl, string defaultUrl)
    {
        var candidate = string.IsNullOrWhiteSpace(savedUrl) ? defaultUrl : savedUrl.Trim();
        if (!LicenseServerOptions.IsValidBaseUrl(candidate)) return defaultUrl;

        var isLoopback = Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            && (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));
        return isLoopback && LicenseServerOptions.IsPublished ? defaultUrl : candidate;
    }

    private static LicensingClient CreateLicensing(string accountsPath, AuthenticationService authentication)
    {
        var options = BuildLicenseOptions();
        var api = options.IsConfigured ? new HttpLicenseApiClient(options) : null;
        var machine = HttpLicenseApiClient.ComputeMachineId(Environment.MachineName, Environment.UserName);
        return new LicensingClient(authentication, api, options, _policyStore, new SessionTokenStore(), machine);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Dispose restaura el control automático de ventiladores y libera NVML.
        _services?.Dispose();
        _licenseValidation?.Dispose();

        try
        {
            _singleInstance?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // El mutex ya pertenecía a otro hilo; el sistema lo libera al terminar el proceso.
        }
        finally
        {
            _singleInstance?.Dispose();
        }

        if (_restartForLogin) RestartForLogin();

        base.OnExit(e);
    }

    private static void RestartForLogin()
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) return;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "La sesión se cerró, pero no se pudo volver a abrir la aplicación automáticamente.\n\n" + ex.Message,
                "Cloud Modz Optimizer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
