using System.Diagnostics;
using System.Security.Cryptography;

namespace CloudModz.Updater;

/// <summary>SHA-256, cabecera PE y versión de archivo, sin cargar el ejecutable.</summary>
internal static class FileVerifier
{
    public static bool TryComputeSha256(string path, out string hash, out string error)
    {
        hash = string.Empty;
        error = string.Empty;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sha = SHA256.Create();
            hash = Convert.ToHexString(sha.ComputeHash(stream));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = "No se pudo leer «" + path + "»: " + ex.Message;
            return false;
        }
    }

    public static bool IsPeX64(string path, out string error)
    {
        error = string.Empty;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 0x40)
            {
                error = "El archivo es demasiado pequeño para ser un ejecutable PE.";
                return false;
            }

            if (reader.ReadUInt16() != 0x5A4D)
            {
                error = "El archivo no tiene cabecera MZ.";
                return false;
            }

            stream.Position = 0x3C;
            var peOffset = reader.ReadInt32();
            if (peOffset < 0x40 || peOffset > stream.Length - 6)
            {
                error = "La cabecera PE apunta fuera del archivo.";
                return false;
            }

            stream.Position = peOffset;
            if (reader.ReadUInt32() != 0x00004550)
            {
                error = "El archivo no tiene firma PE.";
                return false;
            }

            var machine = reader.ReadUInt16();
            if (machine != 0x8664)
            {
                error = $"La arquitectura PE no es x64 (machine 0x{machine:X4}).";
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = "No se pudo leer la cabecera PE de «" + path + "»: " + ex.Message;
            return false;
        }
    }

    public static string ReadFileVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(info.FileVersion)) return info.FileVersion.Trim();
            if (!string.IsNullOrWhiteSpace(info.ProductVersion)) return info.ProductVersion.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Sin metadatos de versión se informa 0.0.0; el hash sigue siendo la garantía.
        }

        return "0.0.0";
    }

    /// <summary>
    /// La versión declarada debe empezar por la esperada. Si el ejecutable no tiene una versión reconocible
    /// (ni FileVersion ni ProductVersion "x.y.z") solo vale pedir 0.x: el valor 0.0.0 no distingue entre
    /// "sin versión" y "versión 0".
    /// </summary>
    public static bool MatchesVersion(string path, string expected, out string actual)
    {
        actual = ReadFileVersion(path);
        if (!StartsWith(actual, expected)) return false;
        if (actual is "0.0.0" or "0.0.0.0") return true;

        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return StartsWith(info.FileVersion?.Trim(), expected) || StartsWith(info.ProductVersion?.Trim(), expected);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Verificación completa de <c>--verify</c>: hash, PE x64 y versión declarada.</summary>
    public static bool Verify(string path, string expectedHash, string expectedVersion, out string message)
    {
        if (!File.Exists(path))
        {
            message = "No existe el archivo «" + path + "».";
            return false;
        }

        if (!TryComputeSha256(path, out var actualHash, out var hashError))
        {
            message = hashError;
            return false;
        }

        if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            message = $"El hash SHA-256 no coincide: esperado {expectedHash}, obtenido {actualHash}.";
            return false;
        }

        if (!IsPeX64(path, out var peError))
        {
            message = "El archivo no es un PE x64 válido: " + peError;
            return false;
        }

        if (!MatchesVersion(path, expectedVersion, out var actualVersion))
        {
            message = $"La versión del archivo («{actualVersion}») no empieza por «{expectedVersion}».";
            return false;
        }

        message = $"Archivo verificado: SHA-256 correcto, PE x64 y versión {actualVersion}.";
        return true;
    }

    private static bool StartsWith(string? version, string expected) =>
        !string.IsNullOrWhiteSpace(version) && version.StartsWith(expected, StringComparison.OrdinalIgnoreCase);
}
