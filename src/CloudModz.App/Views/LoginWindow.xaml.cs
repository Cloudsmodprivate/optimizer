using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CloudModz.App.ViewModels;
using CloudModz.Infrastructure.Licensing;

namespace CloudModz.App.Views;

public partial class LoginWindow : Window
{
    private readonly LoginViewModel _viewModel;

    public LoginWindow(ILicensingGateway authentication, LoginMode? startMode = null, string? initialUserName = null, string? initialPassword = null)
    {
        InitializeComponent();

        _viewModel = new LoginViewModel(authentication, startMode, initialUserName, initialPassword);
        DataContext = _viewModel;

        if (!string.IsNullOrEmpty(initialPassword))
        {
            PasswordBox.Password = initialPassword;
            PasswordPlainBox.Text = initialPassword;
        }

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
        IInputElement target;
        if (!string.IsNullOrWhiteSpace(_viewModel.UserName) && !string.IsNullOrEmpty(_viewModel.Password))
            target = _viewModel.IsLoginMode ? (IInputElement)SubmitButton : UserNameBox;
        else if (_viewModel.Mode == LoginMode.Renew || !string.IsNullOrWhiteSpace(_viewModel.UserName))
            target = PasswordBox;
        else
            target = UserNameBox;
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
        PasswordPlainBox.Text = string.Empty;
        ConfirmPasswordPlainBox.Text = string.Empty;
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.Password = PasswordBox.Password;
        if (!string.Equals(PasswordPlainBox.Text, PasswordBox.Password, StringComparison.Ordinal))
            PasswordPlainBox.Text = PasswordBox.Password;
    }

    private void OnConfirmPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.ConfirmPassword = ConfirmPasswordBox.Password;
        if (!string.Equals(ConfirmPasswordPlainBox.Text, ConfirmPasswordBox.Password, StringComparison.Ordinal))
            ConfirmPasswordPlainBox.Text = ConfirmPasswordBox.Password;
    }

    private void OnPasswordPlainChanged(object sender, TextChangedEventArgs e)
    {
        if (!string.Equals(PasswordBox.Password, PasswordPlainBox.Text, StringComparison.Ordinal))
            PasswordBox.Password = PasswordPlainBox.Text;
        _viewModel.Password = PasswordPlainBox.Text;
    }

    private void OnConfirmPasswordPlainChanged(object sender, TextChangedEventArgs e)
    {
        if (!string.Equals(ConfirmPasswordBox.Password, ConfirmPasswordPlainBox.Text, StringComparison.Ordinal))
            ConfirmPasswordBox.Password = ConfirmPasswordPlainBox.Text;
        _viewModel.ConfirmPassword = ConfirmPasswordPlainBox.Text;
    }

    private void OnPasswordRevealChecked(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, ConfirmPasswordRevealButton))
        {
            ConfirmPasswordPlainBox.Text = ConfirmPasswordBox.Password;
            ConfirmPasswordPlainBox.Visibility = Visibility.Visible;
            ConfirmPasswordBox.Visibility = Visibility.Collapsed;
            ConfirmPasswordRevealIcon.Data = (System.Windows.Media.Geometry)FindResource("IconEyeOff");
            ConfirmPasswordPlainBox.Focus();
            ConfirmPasswordPlainBox.CaretIndex = ConfirmPasswordPlainBox.Text.Length;
        }
        else
        {
            PasswordPlainBox.Text = PasswordBox.Password;
            PasswordPlainBox.Visibility = Visibility.Visible;
            PasswordBox.Visibility = Visibility.Collapsed;
            PasswordRevealIcon.Data = (System.Windows.Media.Geometry)FindResource("IconEyeOff");
            PasswordPlainBox.Focus();
            PasswordPlainBox.CaretIndex = PasswordPlainBox.Text.Length;
        }
    }

    private void OnPasswordRevealUnchecked(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, ConfirmPasswordRevealButton))
        {
            ConfirmPasswordBox.Password = ConfirmPasswordPlainBox.Text;
            ConfirmPasswordPlainBox.Visibility = Visibility.Collapsed;
            ConfirmPasswordBox.Visibility = Visibility.Visible;
            ConfirmPasswordRevealIcon.Data = (System.Windows.Media.Geometry)FindResource("IconEye");
            ConfirmPasswordBox.Focus();
        }
        else
        {
            PasswordBox.Password = PasswordPlainBox.Text;
            PasswordPlainBox.Visibility = Visibility.Collapsed;
            PasswordBox.Visibility = Visibility.Visible;
            PasswordRevealIcon.Data = (System.Windows.Media.Geometry)FindResource("IconEye");
            PasswordBox.Focus();
        }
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
