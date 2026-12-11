using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CloudModz.App.ViewModels;
using CloudModz.Infrastructure.Licensing;

namespace CloudModz.App.Views;

public partial class LoginWindow : Window
{
    private readonly LoginViewModel _viewModel;

    public LoginWindow(ILicensingGateway authentication, LoginMode? startMode = null, string? initialUserName = null)
    {
        InitializeComponent();

        _viewModel = new LoginViewModel(authentication, startMode, initialUserName);
        DataContext = _viewModel;

        _viewModel.LoginSucceeded += OnLoginSucceeded;
        _viewModel.FieldsResetRequested += OnFieldsResetRequested;
        Loaded += OnLoaded;
    }

    public LoginViewModel ViewModel => _viewModel;

    public AuthSession? Session => _viewModel.Session;

    /// <summary>Contexto del acceso: servidor, local o ventana graciosa sin conexión.</summary>
    public AccessContext? Access => _viewModel.Access;

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.LoginSucceeded -= OnLoginSucceeded;
        _viewModel.FieldsResetRequested -= OnFieldsResetRequested;
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var focusPassword = _viewModel.Mode == LoginMode.Renew || !string.IsNullOrWhiteSpace(_viewModel.UserName);
        var target = focusPassword ? (IInputElement)PasswordBox : UserNameBox;
        target.Focus();
        Keyboard.Focus(target);
    }

    private void OnLoginSucceeded(object? sender, EventArgs e)
    {
        DialogResult = true;
    }

    private void OnFieldsResetRequested(object? sender, EventArgs e)
    {
        PasswordBox.Password = string.Empty;
        ConfirmPasswordBox.Password = string.Empty;
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.Password = PasswordBox.Password;
    }

    private void OnConfirmPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.ConfirmPassword = ConfirmPasswordBox.Password;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_viewModel.IsBusy)
        {
            e.Handled = true;
            Close();
            return;
        }

        base.OnPreviewKeyDown(e);
    }
}
