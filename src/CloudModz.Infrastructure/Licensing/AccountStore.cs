using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudModz.Infrastructure.Licensing;

/// <summary>Almacén JSON local y atómico. Un archivo dañado no se sobrescribe nunca en silencio.</summary>
public sealed class AccountStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;

    public AccountStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("La ruta del almacén de cuentas no puede estar vacía.", nameof(path));

        _path = Path.GetFullPath(path);
    }

    public string FilePath => _path;

    public IReadOnlyList<AccountRecord> Load()
    {
        if (!File.Exists(_path)) return [];

        try
        {
            var json = File.ReadAllText(_path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return [];

            var accounts = JsonSerializer.Deserialize<List<AccountRecord>>(json, Options);
            return accounts ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            throw new InvalidDataException(
                $"No se pudo leer el archivo de cuentas ({_path}). No se ha modificado.", ex);
        }
    }

    public string BackupPath => _path + ".bak";

    /// <summary>Copia el archivo actual a accounts.json.bak. Devuelve true si se hizo copia.</summary>
    public bool Backup()
    {
        try
        {
            if (!File.Exists(_path)) return false;
            File.Copy(_path, BackupPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin permiso para la copia se aborta la escritura: mejor no guardar que perder datos.
            throw new IOException("No se pudo crear la copia de seguridad de accounts.json.", ex);
        }
    }

    public void Save(IReadOnlyList<AccountRecord> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);

        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        // Copia previa a cualquier sobrescritura: una migración nunca puede perder las cuentas.
        Backup();

        var temporary = _path + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(accounts, Options);
            File.WriteAllText(temporary, json, new UTF8Encoding(false));
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); } catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}