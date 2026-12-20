using System.Globalization;
using CloudModz.App.Mvvm;
using CloudModz.Infrastructure.Licensing;

namespace CloudModz.App.ViewModels;

public enum LoginMode
{
    Login,
    Register,
    Renew
}

/// <summary>
/// Pantalla de acceso. Con servidor configurado intenta primero el servidor (CKU) y, si no responde,
/// deja entrar a las cuentas CMZ1 antiguas dentro de la ventana graciosa mostrando un aviso claro de
/// "modo sin conexión". Nunca decide por su cuenta: todo pasa por <see cref="ILicensingGateway"/>.
/// </summary>
public sealed class LoginViewModel : ObservableObject
{
    private readonly ILicensingGateway _auth;
    private LoginMode _mode;
    private string _userName = string.Empty;
    private string _password = string.Empty;
    private string _confirmPassword = string.Empty;
    private string _key = string.Empty;
    private string _error = string.Empty;
    private string _notice = string.Empty;
    private string _offlineNotice = string.Empty;
    private bool _isBusy;
    private bool _renewAvailable;
    private bool _migrationOffered;
    private bool _isOffline;
    private bool _rememberMe = true;

    public LoginViewModel(ILicensingGateway auth, LoginMode? startMode = null, string? initialUserName = null, string? initialPassword = null)
    {
        _auth = auth;
        _mode = startMode ?? LoginMode.Login;
        _userName = initialUserName ?? string.Empty;
        _password = initialPassword ?? string.Empty;
        // Si venimos con credenciales guardadas, se ofrecen marcadas para que no se pierdan si el usuario
        // corrige la contraseña.
        if (!string.IsNullOrEmpty(initialPassword)) _rememberMe = true;

        SubmitCommand = new AsyncRelayCommand(SubmitAsync, () => !IsBusy);
        ShowLoginCommand = new RelayCommand(() => SetMode(LoginMode.Login), () => !IsBusy);
        ShowRegisterCommand = new RelayCommand(() => SetMode(LoginMode.Register), () => !IsBusy);
        ShowRenewCommand = new RelayCommand(() => SetMode(LoginMode.Renew), () => !IsBusy);
        MigrateCommand = new AsyncRelayCommand(MigrateAsync, () => !IsBusy && MigrationOffered);

        if (!auth.TryHasAccounts(out var hasAccounts, out var storeError))
        {
            _mode = LoginMode.Register;
            _error = "No se pudo leer el archivo de cuentas. " + storeError;
        }
        else if (startMode is null)
        {
            _mode = hasAccounts ? LoginMode.Login : LoginMode.Register;
        }
        else if (startMode == LoginMode.Renew && !hasAccounts)
        {
            _mode = LoginMode.Register;
        }
    }

    public event EventHandler? LoginSucceeded;

    public event EventHandler? FieldsResetRequested;

    public AsyncRelayCommand SubmitCommand { get; }
    public RelayCommand ShowLoginCommand { get; }
    public RelayCommand ShowRegisterCommand { get; }
    public RelayCommand ShowRenewCommand { get; }
    public AsyncRelayCommand MigrateCommand { get; }

    public AuthSession? Session { get; private set; }

    public AccessContext? Access { get; private set; }

    public LoginMode Mode => _mode;

    public bool IsLoginMode => _mode == LoginMode.Login;
    public bool IsRegisterMode => _mode == LoginMode.Register;
    public bool IsRenewMode => _mode == LoginMode.Renew;
    public bool ShowKeyField => _mode != LoginMode.Login;
    public bool ShowConfirmField => _mode == LoginMode.Register;

    public bool ServerConfigured => _auth.IsServerConfigured;

    public string UserName
    {
        get => _userName;
        set => Set(ref _userName, value);
    }

    public string Password
    {
        get => _password;
        set => Set(ref _password, value);
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set => Set(ref _confirmPassword, value);
    }

    /// <summary>Recordar usuario y contraseña en el equipo (archivo local cifrado con DPAPI).</summary>
    public bool RememberMe
    {
        get => _rememberMe;
        set => Set(ref _rememberMe, value);
    }

    public string Key
    {
        get => _key;
        set => Set(ref _key, value);
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (!Set(ref _error, value)) return;
            OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    /// <summary>Aviso de modo sin conexión; persiste aunque el error se limpie.</summary>
    public string OfflineNotice
    {
        get => _offlineNotice;
        private set
        {
            if (!Set(ref _offlineNotice, value)) return;
            OnPropertyChanged(nameof(HasOfflineNotice));
        }
    }

    public bool HasOfflineNotice => !string.IsNullOrWhiteSpace(OfflineNotice);

    public string Notice
    {
        get => _notice;
        private set
        {
            if (!Set(ref _notice, value)) return;
            OnPropertyChanged(nameof(HasNotice));
        }
    }

    public bool HasNotice => !string.IsNullOrWhiteSpace(Notice);

    public bool MigrationOffered
    {
        get => _migrationOffered;
        private set
        {
            if (!Set(ref _migrationOffered, value)) return;
            MigrateCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsOffline
    {
        get => _isOffline;
        private set => Set(ref _isOffline, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            OnPropertyChanged(nameof(PrimaryLabel));
            SubmitCommand.RaiseCanExecuteChanged();
            ShowLoginCommand.RaiseCanExecuteChanged();
            ShowRegisterCommand.RaiseCanExecuteChanged();
            ShowRenewCommand.RaiseCanExecuteChanged();
            MigrateCommand.RaiseCanExecuteChanged();
        }
    }

    public bool RenewAvailable
    {
        get => _renewAvailable;
        private set
        {
            if (!Set(ref _renewAvailable, value)) return;
            OnPropertyChanged(nameof(ShowRenewAction));
        }
    }

    public bool ShowRenewAction => IsLoginMode && RenewAvailable;
    public bool ShowRememberAction => _mode is LoginMode.Login or LoginMode.Register;

    public string Title => _mode switch
    {
        LoginMode.Login => "Inicia sesión",
        LoginMode.Register => "Crea tu cuenta",
        LoginMode.Renew => "Renueva tu acceso",
        _ => string.Empty
    };

    public string Subtitle => _mode switch
    {
        LoginMode.Login => ServerConfigured
            ? "Entra con tu usuario y contraseña. La licencia se valida con el servidor."
            : "Entra con tu usuario y contraseña. La key solo se pide al crear la cuenta.",
        LoginMode.Register => ServerConfigured
            ? "Elige usuario y contraseña, y pega tu key CKU. La key queda vinculada a tu cuenta en el servidor."
            : "Elige un usuario, una contraseña y una key de activación. La key quedará vinculada solo a esta cuenta.",
        LoginMode.Renew => "Introduce tu contraseña y una key nueva. Si tu acceso sigue activo, se añadirán 7 días.",
        _ => string.Empty
    };

    public string PrimaryLabel => IsBusy
        ? _mode switch
        {
            LoginMode.Login => "Entrando…",
            LoginMode.Register => "Creando cuenta…",
            LoginMode.Renew => "Renovando…",
            _ => "Procesando…"
        }
        : _mode switch
        {
            LoginMode.Login => "Entrar",
            LoginMode.Register => "Crear cuenta",
            LoginMode.Renew => "Renovar acceso",
            _ => string.Empty
        };

    public string AlternateLabel => _mode switch
    {
        LoginMode.Login => "Crear una cuenta nueva",
        LoginMode.Register => "Ya tengo cuenta · Iniciar sesión",
        LoginMode.Renew => "Volver a iniciar sesión",
        _ => string.Empty
    };

    public RelayCommand AlternateCommand => _mode == LoginMode.Login ? ShowRegisterCommand : ShowLoginCommand;

    public string KeyHint => _mode == LoginMode.Renew
        ? "Usa una key distinta a la anterior. El plan de la key define el nuevo acceso."
        : ServerConfigured
            ? "Formato CKU-XXXXX-XXXXX-XXXXX-XXXXX. Lifetime no caduca; Semanal dura 7 días. Una key, una cuenta."
            : "Lifetime no caduca. Semanal dura 7 días desde la activación. Una key, una cuenta.";

    public string FormHint => _mode == LoginMode.Renew
        ? "La renovación conserva tu usuario y tus datos locales."
        : ServerConfigured
            ? "La cuenta se valida en el servidor de Cloud Modz. Sin conexión solo entran las cuentas antiguas durante la ventana graciosa."
            : "La cuenta se guarda solo en este equipo. No se envía nada a internet.";

    public string ServerHint => _auth.Options.IsConfigured
        ? "Servidor: " + _auth.Options.BaseUrl
        : "Servidor de licencias sin configurar: modo local.";

    private void SetMode(LoginMode mode)
    {
        if (_mode == mode) return;

        _mode = mode;
        Password = string.Empty;
        ConfirmPassword = string.Empty;
        Key = string.Empty;
        Error = string.Empty;
        Notice = string.Empty;
        if (mode != LoginMode.Login) RenewAvailable = false;

        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsLoginMode));
        OnPropertyChanged(nameof(IsRegisterMode));
        OnPropertyChanged(nameof(IsRenewMode));
        OnPropertyChanged(nameof(ShowKeyField));
        OnPropertyChanged(nameof(ShowConfirmField));
        OnPropertyChanged(nameof(ShowRenewAction));
        OnPropertyChanged(nameof(ShowRememberAction));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(PrimaryLabel));
        OnPropertyChanged(nameof(AlternateLabel));
        OnPropertyChanged(nameof(AlternateCommand));
        OnPropertyChanged(nameof(KeyHint));
        OnPropertyChanged(nameof(FormHint));

        FieldsResetRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task SubmitAsync()
    {
        if (IsBusy) return;

        Error = string.Empty;
        Notice = string.Empty;
        RenewAvailable = false;
        MigrationOffered = false;
        IsBusy = true;

        try
        {
            var mode = _mode;
            var userName = UserName;
            var password = Password;
            var confirm = ConfirmPassword;
            var key = Key;

            var result = await (mode switch
            {
                LoginMode.Login => _auth.LoginAsync(userName, password, CancellationToken.None),
                LoginMode.Register => _auth.RegisterAsync(userName, password, confirm, key, CancellationToken.None),
                LoginMode.Renew => _auth.RenewAsync(userName, password, key, CancellationToken.None),
                _ => Task.FromResult(AuthResult.Fail(AuthOutcome.InvalidInput, "Modo de acceso no válido."))
            }).ConfigureAwait(true);

            if (result.Success && result.Session is not null)
            {
                Session = result.Session;
                Access = result.Access;
                ApplyOfflineState(result.Access);

                if (RememberMe && !string.IsNullOrWhiteSpace(userName) && !string.IsNullOrEmpty(password))
                    Infrastructure.Persistence.CredentialVault.TrySave(userName, password);
                else
                    Infrastructure.Persistence.CredentialVault.Clear();

                var needsMigration = string.Equals(result.NextAction, "migrate", StringComparison.Ordinal);
                if (needsMigration && mode != LoginMode.Login && _auth.IsServerConfigured)
                {
                    // Se creó en local con CMZ1: antes de abrir se intenta el registro en el servidor.
                    var migrated = await _auth.MigrateAsync(userName, password, key, CancellationToken.None).ConfigureAwait(true);
                    if (migrated.Success)
                    {
                        Session = migrated.Session ?? Session;
                        Access = migrated.Access;
                        Notice = "Cuenta migrada al servidor.";
                    }
                    else
                    {
                        Notice = migrated.Message;
                        MigrationOffered = true;
                    }
                }

                LoginSucceeded?.Invoke(this, EventArgs.Empty);
                return;
            }

            Error = result.Message;
            if (result.Outcome == AuthOutcome.Expired) RenewAvailable = true;

            if (result.Outcome == AuthOutcome.ServerUnavailable)
            {
                IsOffline = true;
                OfflineNotice = "Modo sin conexión: el servidor de licencias no responde. " +
                                "Solo pueden entrar las cuentas antiguas CMZ1 dentro de la ventana graciosa.";
            }
        }
        catch (Exception ex)
        {
            Error = "No se pudo completar el acceso: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Ofrece vincular al servidor la cuenta CMZ1 que acaba de entrar sin conexión.</summary>
    private async Task MigrateAsync()
    {
        if (IsBusy) return;

        Error = string.Empty;
        IsBusy = true;
        try
        {
            var result = await _auth.MigrateAsync(UserName, Password, Key, CancellationToken.None).ConfigureAwait(true);
            if (result.Success)
            {
                Access = result.Access;
                Notice = "Cuenta vinculada al servidor. Ya puedes entrar sin la ventana graciosa.";
                MigrationOffered = false;
            }
            else
            {
                Error = result.Message;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyOfflineState(AccessContext? access)
    {
        IsOffline = access?.IsOffline == true;
        OfflineNotice = access is { IsOffline: true } ? access.Notice : string.Empty;
        if (access is { GraceActive: true, GraceEndsUtc: { } ends })
        {
            OfflineNotice += " Ventana graciosa hasta " + ends.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture) + ".";
        }
    }
}
