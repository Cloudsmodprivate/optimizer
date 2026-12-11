using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace CloudModz.App.Interop;

/// <summary>
/// Tecla rápida global registrada en una ventana solo-mensajes: no roba el foco
/// al juego y se libera al cerrar la aplicación.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int ModNoRepeat = 0x4000;

    private static int _nextId = 0x2100;

    private readonly HwndSource _source;
    private readonly int _id;
    private bool _registered;

    public GlobalHotkey(ModifierKeys modifiers, Key key)
    {
        _id = Interlocked.Increment(ref _nextId);

        var parameters = new HwndSourceParameters("CloudModzHotkey")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        _registered = RegisterHotKey(_source.Handle, _id, (uint)modifiers | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key));
    }

    public bool IsRegistered => _registered;

    public event EventHandler? Pressed;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == _id)
        {
            Pressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_registered)
        {
            UnregisterHotKey(_source.Handle, _id);
            _registered = false;
        }

        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}