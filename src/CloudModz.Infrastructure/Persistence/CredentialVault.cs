using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudModz.Infrastructure.Persistence;

public sealed record StoredCredential(string UserName, string Password);

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(CredentialPayload))]
internal partial class CredentialPayloadContext : JsonSerializerContext;

internal sealed class CredentialPayload
{
    public string Version { get; set; } = "1";
    public string UserNameProtected { get; set; } = string.Empty;
    public string PasswordProtected { get; set; } = string.Empty;
    public string UpdatedUtc { get; set; } = string.Empty;
}

/// <summary>
/// Guarda el usuario y la contraseña del acceso en un archivo local cifrado con DPAPI del usuario de
/// Windows. El archivo NO contiene la contraseña en claro y solo puede descifrarlo la misma cuenta de
/// Windows en el mismo equipo; copiarlo a otro equipo no sirve. Es opcional: si el usuario desactiva
/// "recordar", se borra el archivo.
/// </summary>
public static class CredentialVault
{
    private const string DataScheme = "dpapi-v1";

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudModz", "Optimizer", "credentials.dat");

    public static bool TryLoad(out StoredCredential? credential, string? path = null)
    {
        credential = null;
        var file = path ?? DefaultPath;
        try
        {
            if (!File.Exists(file)) return false;
            var payload = JsonSerializer.Deserialize(File.ReadAllText(file, Encoding.UTF8), CredentialPayloadContext.Default.CredentialPayload);
            if (payload is null) return false;
            var user = Unprotect(payload.UserNameProtected);
            var password = Unprotect(payload.PasswordProtected);
            if (user is null || password is null) return false;
            credential = new StoredCredential(user, password);
            return true;
        }
        catch (Exception)
        {
            // Archivo corrupto o de otro usuario: se ignora y el acceso pide datos de nuevo.
            return false;
        }
    }

    public static bool TrySave(string userName, string password, string? path = null)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password)) return false;
        try
        {
            var file = path ?? DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var payload = new CredentialPayload
            {
                UserNameProtected = Protect(userName),
                PasswordProtected = Protect(password),
                UpdatedUtc = DateTimeOffset.UtcNow.ToString("O")
            };
            var json = JsonSerializer.Serialize(payload, CredentialPayloadContext.Default.CredentialPayload);
            var temp = file + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void Clear(string? path = null)
    {
        try
        {
            var file = path ?? DefaultPath;
            if (File.Exists(file)) File.Delete(file);
        }
        catch (Exception)
        {
            // Si no se puede borrar ahora, se sobrescribe la próxima vez que se guarde.
        }
    }

    private static string Protect(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var cipher = ProtectedData.Protect(bytes, OptionalEntropy, DataProtectionScope.CurrentUser);
        return DataScheme + ":" + Convert.ToBase64String(cipher);
    }

    private static string? Unprotect(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var marker = value.StartsWith(DataScheme + ":", StringComparison.Ordinal) ? DataScheme.Length + 1 : 0;
        var cipher = Convert.FromBase64String(value[marker..]);
        var bytes = ProtectedData.Unprotect(cipher, OptionalEntropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }

    // Entropía adicional: evita que un blob DPAPI genérico de la misma cuenta se interprete como credencial.
    private static readonly byte[] OptionalEntropy = Encoding.UTF8.GetBytes("CloudModz.CredentialVault.v1");
}
