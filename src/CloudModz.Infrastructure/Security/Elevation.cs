using System.Diagnostics;
using System.Security.Principal;

namespace CloudModz.Infrastructure.Security;

/// <summary>
/// La aplicación arranca sin privilegios. Solo cuando el usuario ejecuta una
/// acción que escribe en el sistema se solicita elevación, relanzando el ejecutable.
/// </summary>
public static class Elevation
{
    public static bool IsElevated
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Vuelve a lanzar el ejecutable con el verbo runas. Devuelve false si el
    /// usuario cancela el UAC o si no hay un ejecutable propio (modo host de pruebas).
    /// </summary>
    public static bool TryRestartElevated(string? arguments = null)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas",
                Arguments = arguments ?? string.Empty
            };

            System.Diagnostics.Process.Start(psi);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
