using System.Runtime.InteropServices;

namespace CloudModz.Updater;

/// <summary>
/// Un WinExe no tiene consola propia. Si se lanza desde una consola se engancha a la del padre para
/// que <c>--help</c> y los mensajes de error se lean; si lo lanza la aplicación, no hace nada.
/// </summary>
internal static class ConsoleBridge
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    public static void Attach()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            if (GetConsoleWindow() != IntPtr.Zero) return;
            if (!AttachConsole(AttachParentProcess)) return;

            var output = Console.OpenStandardOutput();
            if (output != Stream.Null)
            {
                Console.SetOut(new StreamWriter(output) { AutoFlush = true });
            }

            var error = Console.OpenStandardError();
            if (error != Stream.Null)
            {
                Console.SetError(new StreamWriter(error) { AutoFlush = true });
            }
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            // Sin consola disponible se sigue trabajando; los códigos de salida no dependen de ella.
        }
    }
}
