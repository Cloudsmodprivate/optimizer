using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CloudModz.App.Views;

public partial class SplashWindow : Window
{
    private const int FrameCount = 60;
    private const int FrameDelayMs = 50;

    private readonly BitmapImage[] _frames = new BitmapImage[FrameCount];
    private DispatcherTimer? _timer;
    private int _index;

    public SplashWindow()
    {
        InitializeComponent();
        LoadFrames();
        FrameImage.Source = _frames[0];
        Closed += (_, _) => _timer?.Stop();
    }

    private void LoadFrames()
    {
        for (var i = 0; i < FrameCount; i++)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri($"pack://application:,,,/Assets/Branding/frames/frame_{i:000}.jpg", UriKind.Absolute);
            // OnLoad evita bloquear el archivo y permite descartar la imagen sin fugas.
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            _frames[i] = bitmap;
        }
    }

    /// <summary>Arranca la animación de marca sin bloquear el arranque real.</summary>
    public Task PlayAsync()
    {
        if (_timer is not null) return Task.CompletedTask;

        var played = new TaskCompletionSource();

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(FrameDelayMs) };
        _timer.Tick += (_, _) =>
        {
            _index++;
            if (_index >= FrameCount)
            {
                _timer!.Stop();
                played.TrySetResult();
                return;
            }

            FrameImage.Source = _frames[_index];
        };

        _timer.Start();
        return played.Task;
    }

    /// <summary>Actualiza una etapa real. El porcentaje solo avanza cuando la etapa terminó.</summary>
    public void SetProgress(double percent, string? message = null, string? detail = null)
    {
        void Apply()
        {
            var value = Math.Clamp(percent, 0, 100);
            if (value > StartupProgress.Value) StartupProgress.Value = value;
            if (!string.IsNullOrWhiteSpace(message)) StatusText.Text = message;
            if (!string.IsNullOrWhiteSpace(detail)) DetailText.Text = detail;
        }

        if (!Dispatcher.CheckAccess()) Dispatcher.Invoke(Apply);
        else Apply();
    }

    public void SetStatus(string text) => SetProgress(StartupProgress.Value, text);

    public void SetError(string message)
    {
        void Apply()
        {
            StatusText.Text = "ERROR DE ARRANQUE";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107));
            DetailText.Text = message;
            StartupProgress.Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107));
        }

        if (!Dispatcher.CheckAccess()) Dispatcher.Invoke(Apply);
        else Apply();
    }
}
