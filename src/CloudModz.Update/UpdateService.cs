using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudModz.Update;

/// <summary>
/// Comprobación y descarga manual de actualizaciones. Nunca se ejecuta sola: la aplicación
/// muestra la versión, el changelog y el resultado de la verificación, y espera autorización.
/// </summary>
public sealed class UpdateService
{
    public const string CurrentVersion = "1.3.2";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly HttpClient _http;

    public UpdateService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CloudModzOptimizer/" + CurrentVersion);
    }

    public static string DownloadsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudModz", "Optimizer", "updates");

    public async Task<UpdateCheckResult> CheckAsync(string manifestUrl, CancellationToken ct)
    {
        if (!Uri.TryCreate(manifestUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return new UpdateCheckResult(false, "La URL del manifiesto no es válida. Debe empezar por https://", null, null, null, false);
        }

        try
        {
            var json = await _http.GetStringAsync(uri, ct).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, Options);

            if (manifest is null || string.IsNullOrWhiteSpace(manifest.Version)
                || string.IsNullOrWhiteSpace(manifest.DownloadUrl) || string.IsNullOrWhiteSpace(manifest.Sha256))
            {
                return new UpdateCheckResult(false, "El manifiesto está incompleto: faltan versión, URL o hash.", null, null, null, false);
            }

            if (!Version.TryParse(manifest.Version, out var available))
            {
                return new UpdateCheckResult(false, $"La versión del manifiesto no es válida: {manifest.Version}", null, null, null, false);
            }

            if (!Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out var downloadUri)
                || (downloadUri.Scheme != Uri.UriSchemeHttps && downloadUri.Scheme != Uri.UriSchemeHttp))
            {
                return new UpdateCheckResult(false, "La URL de descarga del manifiesto no es válida.", manifest, null, null, false);
            }

            var current = new Version(CurrentVersion);
            var isNewer = available > current;
            var message = isNewer
                ? $"Hay una versión nueva: {manifest.Version} (instalada {CurrentVersion})."
                : $"Ya tienes la última versión publicada ({manifest.Version}).";

            return new UpdateCheckResult(true, message, manifest, current, available, isNewer);
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(false, "La comprobación tardó demasiado. Revisa la conexión e inténtalo otra vez.", null, null, null, false);
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(false, "No se pudo leer el manifiesto: " + ex.Message, null, null, null, false);
        }
        catch (JsonException ex)
        {
            return new UpdateCheckResult(false, "El manifiesto no tiene un formato válido: " + ex.Message, null, null, null, false);
        }
    }

    public async Task<UpdateDownloadResult> DownloadAsync(UpdateManifest manifest, IProgress<double>? progress, CancellationToken ct)
    {
        var folder = Path.Combine(DownloadsFolder, manifest.Version);
        var destination = Path.Combine(folder, "CloudModzOptimizer.exe");

        try
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(destination) && await HashMatchesAsync(destination, manifest.Sha256, ct).ConfigureAwait(false))
            {
                var existing = SignatureVerifier.Verify(destination);
                return new UpdateDownloadResult(true,
                    $"Ya estaba descargado y el hash coincide ({manifest.Version}).",
                    destination, existing.Status, existing.Subject);
            }

            var partial = destination + ".part";
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            await using (var source = await _http.GetStreamAsync(manifest.DownloadUrl, ct).ConfigureAwait(false))
            await using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;

                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, read);
                    total += read;

                    if (manifest.SizeBytes > 0) progress?.Report(total * 100d / manifest.SizeBytes);
                }

                await target.FlushAsync(ct).ConfigureAwait(false);
            }

            var actual = Convert.ToHexString(hash.GetHashAndReset());

            if (!string.Equals(actual, manifest.Sha256.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(partial);
                return new UpdateDownloadResult(false,
                    "El hash del archivo descargado no coincide con el publicado. Se ha descartado la descarga.",
                    null, SignatureStatus.Error, null);
            }

            if (File.Exists(destination)) File.Delete(destination);
            File.Move(partial, destination);

            var signature = SignatureVerifier.Verify(destination);
            if (manifest.SignatureRequired && signature.Status != SignatureStatus.Trusted)
            {
                File.Delete(destination);
                return new UpdateDownloadResult(false,
                    "La firma del archivo no es de confianza y el manifiesto exige firma verificada. " + signature.Detail,
                    null, signature.Status, signature.Subject);
            }

            return new UpdateDownloadResult(true,
                $"Descargado y verificado (SHA-256 correcto). {signature.Detail}",
                destination, signature.Status, signature.Subject);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return new UpdateDownloadResult(false, "No se pudo descargar la actualización: " + ex.Message, null, SignatureStatus.Error, null);
        }
    }

    /// <summary>
    /// Coloca el ejecutable nuevo junto al actual. Renombra el anterior a .old para poder volver
    /// atrás si algo falla; nunca toca la carpeta de datos del usuario.
    /// </summary>
    public async Task<UpdateStageResult> StageAsync(string downloadedPath, string expectedSha256, CancellationToken ct)
    {
        var current = Environment.ProcessPath;
        if (string.IsNullOrEmpty(current) || !File.Exists(current))
        {
            return new UpdateStageResult(false, "No se pudo localizar el ejecutable actual.", null);
        }

        var target = Path.ChangeExtension(current, ".exe");
        var backup = target + ".old";

        try
        {
            if (!await HashMatchesAsync(downloadedPath, expectedSha256, ct).ConfigureAwait(false))
            {
                return new UpdateStageResult(false, "El archivo descargado cambió y ya no coincide con el hash publicado.", null);
            }

            if (File.Exists(backup)) File.Delete(backup);
            File.Move(target, backup);
            File.Copy(downloadedPath, target, overwrite: true);

            if (!await HashMatchesAsync(target, expectedSha256, ct).ConfigureAwait(false))
            {
                File.Delete(target);
                File.Move(backup, target);
                return new UpdateStageResult(false, "La copia no coincide con el hash publicado; se restauró el ejecutable anterior.", null);
            }

            return new UpdateStageResult(true,
                "Ejecutable actualizado en disco. Cierra y vuelve a abrir Cloud Modz Optimizer para usar la versión nueva.", backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new UpdateStageResult(false, "No se pudo reemplazar el ejecutable: " + ex.Message, null);
        }
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static async Task<bool> HashMatchesAsync(string path, string expected, CancellationToken ct)
    {
        if (!File.Exists(path)) return false;
        var actual = await ComputeSha256Async(path, ct).ConfigureAwait(false);
        return string.Equals(actual, expected.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase);
    }
}
