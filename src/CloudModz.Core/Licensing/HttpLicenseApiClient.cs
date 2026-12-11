using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CloudModz.Licensing;

/// <summary>
/// Cliente HTTP real de la API de licencias:
/// <c>POST {base}/api/v1/auth/register|login|activate|validate|logout</c>.
/// Un fallo de red se devuelve como <c>server_unreachable</c>; el resto son códigos del servidor.
/// El token de sesión viaja como Bearer y nunca se escribe en disco.
/// </summary>
public sealed class HttpLicenseApiClient : ILicenseApiClient, IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri? _base;
    private readonly string _clientVersion;

    public HttpLicenseApiClient(LicenseServerOptions options, HttpClient? http = null, string? clientVersion = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _base = options.Base;
        _http = http ?? new HttpClient { Timeout = options.RequestTimeout };
        _clientVersion = clientVersion ?? "1.0.0";
    }

    public bool IsConfigured => _base is not null;

    public async Task<AuthResponse> RegisterAsync(string userName, string password, string licenseKey, string machineId, CancellationToken cancellationToken)
        => await PostAsync("/api/v1/auth/register", new { userName, password, licenseKey, key = licenseKey, machineId }, null,
            dto => LicenseDtos.ToAuthResponse(dto, userName), cancellationToken).ConfigureAwait(false) ?? AuthResponse.Fail(LicenseApiResult<object>.Unreachable, "El servidor no respondió.");

    public async Task<AuthResponse> LoginAsync(string userName, string password, string machineId, CancellationToken cancellationToken)
        => await PostAsync("/api/v1/auth/login", new { userName, password, machineId }, null,
            dto => LicenseDtos.ToAuthResponse(dto, userName), cancellationToken).ConfigureAwait(false) ?? AuthResponse.Fail(LicenseApiResult<object>.Unreachable, "El servidor no respondió.");

    public async Task<LicenseActivationResult> ActivateAsync(string? sessionToken, string licenseKey, string machineId, CancellationToken cancellationToken)
    {
        var result = await PostAsync<LicenseActivationResult>("/api/v1/auth/activate", new { licenseKey, key = licenseKey, machineId }, sessionToken,
            dto =>
            {
                var code = dto.Code ?? dto.ErrorCode ?? dto.Error;
                var failure = LicenseDtos.MapFailure(code, dto.Reason ?? dto.Detail, out var mapped);
                if (failure != ActivationFailure.None)
                {
                    return LicenseActivationResult.Fail(failure,
                        dto.Message ?? (mapped.Length > 0 ? mapped : LicenseDtos.DefaultFailureMessage(failure)));
                }

                if (dto.Valid == false)
                {
                    var invalid = LicenseDtos.MapFailure(dto.Reason, null, out _);
                    if (invalid == ActivationFailure.None) invalid = ActivationFailure.ServerError;
                    return LicenseActivationResult.Fail(invalid,
                        dto.Message ?? dto.Reason ?? LicenseDtos.DefaultFailureMessage(invalid));
                }

                return LicenseActivationResult.Ok(LicenseDtos.ToActivation(dto, string.Empty));
            },
            cancellationToken).ConfigureAwait(false);

        if (result is null) return LicenseActivationResult.Fail(ActivationFailure.ServerError, "No se pudo activar la key: el servidor no respondió.");
        if (!result.Success && string.IsNullOrEmpty(result.Message)) return result with { Message = "El servidor rechazó la activación." };
        return result;
    }

    public async Task<LicenseValidationResult> ValidateAsync(string? sessionToken, string machineId, CancellationToken cancellationToken)
    {
        var result = await PostAsync<LicenseValidationResult>("/api/v1/auth/validate", new { machineId, clientVersion = _clientVersion }, sessionToken,
            dto =>
            {
                var code = dto.Code ?? dto.ErrorCode ?? dto.Error;
                var reason = dto.Reason ?? dto.Detail;
                var failure = LicenseDtos.MapFailure(code, reason, out var mapped);
                var policy = LicenseDtos.ToPolicy(dto);

                if (failure == ActivationFailure.None && dto.Valid != false
                    && !string.Equals(code, "VERSION_BLOCKED", StringComparison.OrdinalIgnoreCase))
                {
                    return new LicenseValidationResult(true, policy, null, null, false);
                }

                // Una key que el servidor no reconoce obliga a volver a registrarse con la misma key.
                var reRegister = failure == ActivationFailure.NotFound;
                return new LicenseValidationResult(false, policy, code, reason ?? (mapped.Length > 0 ? mapped : null), reRegister);
            },
            cancellationToken).ConfigureAwait(false);

        return result ?? new LicenseValidationResult(false, null, LicenseApiResult<object>.Unreachable,
            "No se pudo validar la licencia con el servidor.", false);
    }

    public async Task<AuthResponse> LogoutAsync(string? sessionToken, string machineId, CancellationToken cancellationToken)
        => await PostAsync("/api/v1/auth/logout", new { machineId }, sessionToken,
            _ => AuthResponse.Ok(new LicenseSession(string.Empty, null, new LicenseUser(string.Empty, string.Empty))), cancellationToken, allowEmptyBody: true).ConfigureAwait(false) ?? AuthResponse.Fail(LicenseApiResult<object>.Unreachable, "El servidor no respondió.");

    /// <summary>Identificador estable del equipo para ligar la activación. Nunca sale de aquí en claro.</summary>
    public static string ComputeMachineId(string machineName, string userName)
    {
        var seed = $"{machineName?.Trim().ToUpperInvariant()}|{userName?.Trim().ToUpperInvariant()}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return Convert.ToHexString(hash, 0, 16);
    }

    public void Dispose() => _http.Dispose();

    private async Task<TResult?> PostAsync<TResult>(
        string path,
        object payload,
        string? bearer,
        Func<LicenseResponseDto, TResult> map,
        CancellationToken cancellationToken,
        bool allowEmptyBody = false)
        where TResult : class
    {
        if (_base is null) return null;

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_base, path.TrimStart('/')))
        {
            Content = JsonContent.Create(payload, options: LicenseDtos.JsonOptions)
        };

        request.Headers.UserAgent.ParseAdd("CloudModzOptimizer/" + _clientVersion);
        request.Headers.Accept.ParseAdd("application/json");
        if (!string.IsNullOrWhiteSpace(bearer))
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);

        string json;
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
            json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(json))
            {
                if (allowEmptyBody && response.IsSuccessStatusCode) return map(new LicenseResponseDto());
                return map(new LicenseResponseDto
                {
                    Code = response.IsSuccessStatusCode ? null : $"HTTP_{(int)response.StatusCode}",
                    Message = $"El servidor respondió con el código {(int)response.StatusCode}."
                });
            }

            var dto = JsonSerializer.Deserialize<LicenseResponseDto>(json, LicenseDtos.JsonOptions) ?? new LicenseResponseDto();
            if (!response.IsSuccessStatusCode && string.IsNullOrEmpty(dto.Code) && string.IsNullOrEmpty(dto.Error))
            {
                dto.Code = $"HTTP_{(int)response.StatusCode}";
                dto.Message ??= $"El servidor respondió con el código {(int)response.StatusCode}.";
            }

            return map(dto);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return map(new LicenseResponseDto
            {
                Code = LicenseApiResult<object>.Unreachable,
                Message = "No se pudo contactar con el servidor de licencias: " + ex.Message
            });
        }
        catch (JsonException ex)
        {
            return map(new LicenseResponseDto
            {
                Code = "invalid_response",
                Message = "La respuesta del servidor no tiene el formato esperado: " + ex.Message
            });
        }
    }
}
