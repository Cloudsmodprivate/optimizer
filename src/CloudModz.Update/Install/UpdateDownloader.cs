using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using CloudModz.Update.Versioning;

namespace CloudModz.Update.Install;

/// <summary>
/// Descarga real de la release. Escribe en <c>.part</c> y, si la conexión se corta, reintenta con
/// <c>Range: bytes=N-</c> para no empezar de cero. Un archivo cuyo hash, firma o versión interna no
/// coinciden se borra: nunca se deja un binario no verificado en disco.
/// </summary>
public sealed class UpdateDownloader : IUpdateDownloader
{
    private const int BufferSize = 81920;
    private const int MaxAttempts = 4;
    private const int MaxStalls = 3;

    private readonly HttpClient _http;
    private readonly Func<string?, string, VerificationResult> _verify;
    private readonly Action<UpdateHistoryEntry>? _record;

    /// <summary>
    /// <paramref name="verify"/> comprueba el archivo descargado (hash, firma y versión interna) y
    /// <paramref name="record"/> deja el intento en el historial; ambos son inyectables en pruebas.
    /// </summary>
    public UpdateDownloader(
        HttpClient http,
        Func<string?, string, VerificationResult>? verify = null,
        Action<UpdateHistoryEntry>? record = null,
        string? updatesRoot = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
        _verify = verify ?? DefaultVerify;
        _record = record;
        UpdatesRoot = updatesRoot ?? ApplicationInfo.UpdatesDirectory;
    }

    public string UpdatesRoot { get; }

    public async Task CopyFromStreamAsync(
        string sourceUrl,
        long? sizeBytes,
        string destination,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        var directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        var partial = destination + ".part";
        long received = 0;
        long resumed = 0;
        var attempt = 0;
        var stalls = 0;
        long? total = null;

        while (true)
        {
            attempt++;
            using var request = new HttpRequestMessage(HttpMethod.Get, sourceUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("CloudModzOptimizer", ApplicationInfo.SemanticVersion.ToString()));
            if (received > 0) request.Headers.Range = new RangeHeaderValue(received, null);

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsTransient(ex) && attempt < MaxAttempts)
            {
                await Task.Delay(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                continue;
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && received > 0)
                {
                    // El .part tenía más bytes que el archivo real: se reinicia desde cero.
                    received = 0;
                    TryDelete(partial);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    response.EnsureSuccessStatusCode();
                }

                var append = received > 0 && response.StatusCode == HttpStatusCode.PartialContent;
                if (!append && received > 0)
                {
                    received = 0;
                    TryDelete(partial);
                }

                resumed = append ? received : 0;
                var contentLength = response.Content.Headers.ContentLength;
                total = sizeBytes ?? (contentLength is { } length ? length + received : null);

                try
                {
                    await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    await using var target = new FileStream(partial, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, true);
                    var buffer = new byte[BufferSize];
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        received += read;
                        progress?.Report(new DownloadProgress(received, total, resumed, attempt));
                    }

                    await target.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsTransient(ex) && !cancellationToken.IsCancellationRequested && attempt < MaxAttempts)
                {
                    // Corte a mitad de flujo: se conserva lo recibido y se reintenta con Range.
                    stalls++;
                    if (stalls >= MaxStalls) throw;
                    await Task.Delay(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }
            }

            if (total is { } expected && received < expected)
            {
                stalls++;
                if (stalls >= MaxStalls || attempt >= MaxAttempts) break;
                await Task.Delay(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                continue;
            }

            break;
        }

        if (File.Exists(destination)) File.Delete(destination);
        File.Move(partial, destination);
        progress?.Report(new DownloadProgress(received, total ?? sizeBytes, 0, attempt));
    }

    public async Task<DownloadResult> DownloadAsync(
        string sourceUrl,
        string version,
        long? sizeBytes,
        string expectedSha256,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var folder = Path.Combine(UpdatesRoot, SanitizeVersion(version));
        var name = Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) && Path.GetFileName(uri.LocalPath).Length > 0
            ? Path.GetFileName(uri.LocalPath)
            : "CloudModzOptimizer.exe";
        var destination = Path.Combine(folder, name);

        try
        {
            await CopyFromStreamAsync(sourceUrl, sizeBytes, destination, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // El .part se conserva para reanudar en la siguiente pulsación.
            Record("cancel", false, version, expectedSha256, "Descarga cancelada por el usuario.");
            return new DownloadResult(false, true, "Descarga cancelada. Se puede reanudar más tarde.", null, null, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            Record("error", false, version, expectedSha256, "Descarga interrumpida: " + ex.Message);
            return new DownloadResult(false, false,
                "La descarga se interrumpió: " + ex.Message + ". Vuelve a intentarlo para reanudarla.", null, null, null);
        }

        var actual = await Sha256Async(destination, cancellationToken).ConfigureAwait(false);
        var verification = _verify(actual, expectedSha256);

        if (!verification.Ok)
        {
            TryDelete(destination);
            TryDelete(destination + ".part");
            Record("verify", false, version, expectedSha256, verification.Message);
            return new DownloadResult(false, false, verification.Message, null, actual, verification);
        }

        Record("download", true, version, actual, "Descarga verificada.");
        return new DownloadResult(true, false,
            $"Descargado y verificado ({ReleaseIntegrity.FormatBytes(new FileInfo(destination).Length)}).",
            destination, actual, verification);
    }

    public static async Task<string> Sha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    public static string SanitizeVersion(string version)
    {
        var safe = new string((version ?? string.Empty)
            .Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
            .ToArray());
        return safe.Length == 0 ? "desconocida" : safe;
    }

    private static VerificationResult DefaultVerify(string? actualSha256, string expectedSha256)
    {
        if (string.IsNullOrWhiteSpace(actualSha256))
            return new VerificationResult(VerificationStatus.Missing, "No se pudo leer el archivo descargado.");

        return string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase)
            ? new VerificationResult(VerificationStatus.Verified, "SHA-256 correcto.", actualSha256)
            : new VerificationResult(VerificationStatus.HashMismatch,
                "El hash del archivo descargado no coincide con el publicado. Se ha descartado la descarga.", actualSha256);
    }

    private void Record(string eventName, bool success, string version, string sha, string message)
    {
        if (_record is null) return;

        try
        {
            _record(new UpdateHistoryEntry
            {
                Event = eventName,
                Success = success,
                ToVersion = version ?? string.Empty,
                Sha256 = sha ?? string.Empty,
                Message = message,
                Source = "github"
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // El historial es informativo: un fallo al escribir no invalida la descarga.
        }
    }

    private static bool IsTransient(Exception ex)
    {
        if (ex is OperationCanceledException canceled) return !canceled.CancellationToken.IsCancellationRequested;
        return ex is HttpRequestException or IOException;
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(250 * Math.Min(attempt, 4));

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Un archivo aún abierto se deja para la limpieza posterior.
        }
    }
}

/// <summary>
/// Verifica un ejecutable descargado en orden: hash publicado, firma Authenticode y versión interna
/// del EXE. Una release sin hash publicado no se instala nunca.
/// </summary>
public static class UpdateVerifier
{
    public static VerificationResult Verify(string? filePath, string expectedSha256, SemVer expectedVersion)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new VerificationResult(VerificationStatus.Missing, "El archivo descargado no existe.");

        var actual = UpdateDownloader.Sha256Async(filePath, CancellationToken.None).GetAwaiter().GetResult();

        if (!ReleaseIntegrity.IsSha256(expectedSha256))
            return new VerificationResult(VerificationStatus.NoHashPublished,
                "La release no publica el SHA-256 del archivo. Por seguridad no se instala.", actual);

        if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
            return new VerificationResult(VerificationStatus.HashMismatch,
                "El hash del archivo descargado no coincide con el publicado. Se ha descartado la descarga.", actual);

        var signature = SignatureVerifier.Verify(filePath);
        if (signature.Status != SignatureStatus.Trusted)
            return new VerificationResult(VerificationStatus.SignatureUntrusted,
                "La firma del ejecutable no es de confianza. " + signature.Detail, actual, false, signature.Subject);

        var info = FileVersionInfo.GetVersionInfo(filePath);
        if (!SemVer.TryParse(info.FileVersion, out var fileVersion) || fileVersion.CompareCore(expectedVersion) != 0)
            return new VerificationResult(VerificationStatus.VersionMismatch,
                $"La versión interna del ejecutable ({info.FileVersion ?? "sin versión"}) no coincide con la esperada ({expectedVersion}).",
                actual, true, signature.Subject, info.FileVersion);

        return new VerificationResult(VerificationStatus.Verified,
            $"SHA-256 correcto, firma de confianza ({signature.Subject ?? "sin firmante"}) y versión {fileVersion}.",
            actual, true, signature.Subject, info.FileVersion);
    }
}
