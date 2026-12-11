using System.Text;
using CloudModz.Licensing;
using CloudModz.Update;
using CloudModz.Update.Install;

namespace CloudModz.Tests;

/// <summary>Cliente falso de la API de licencias: registra las llamadas y responde lo que diga el escenario.</summary>
internal sealed class FakeLicenseApi : ILicenseApiClient
{
    public bool IsConfigured { get; init; } = true;

    public bool AllowRegistration { get; set; } = true;

    public bool AllowLogin { get; set; } = true;

    public bool AllowValidation { get; set; } = true;

    public bool Online { get; set; } = true;

    public string ValidationCode { get; set; } = string.Empty;

    public PolicySnapshot? Policy { get; set; }

    public string ActivationFailureCode { get; set; } = string.Empty;

    public bool ActivationSucceeds { get; init; } = true;

    public List<string> Calls { get; } = [];

    public Task<AuthResponse> RegisterAsync(string userName, string password, string licenseKey, string machineId, CancellationToken cancellationToken)
    {
        Calls.Add("register:" + licenseKey);
        if (!Online) return Task.FromResult(AuthResponse.Fail(LicenseApiResult<object>.Unreachable, "servidor caído"));
        if (!AllowRegistration) return Task.FromResult(AuthResponse.Fail("KEY_DUPLICATE", "Esta key ya está vinculada a otra cuenta."));
        return Task.FromResult(Session(userName));
    }

    public Task<AuthResponse> LoginAsync(string userName, string password, string machineId, CancellationToken cancellationToken)
    {
        Calls.Add("login:" + userName);
        if (!Online) return Task.FromResult(AuthResponse.Fail(LicenseApiResult<object>.Unreachable, "servidor caído"));
        if (!AllowLogin) return Task.FromResult(AuthResponse.Fail("INVALID_CREDENTIALS", "Usuario o contraseña incorrectos."));
        return Task.FromResult(Session(userName));
    }

    public Task<LicenseActivationResult> ActivateAsync(string? sessionToken, string licenseKey, string machineId, CancellationToken cancellationToken)
    {
        Calls.Add("activate:" + licenseKey);
        if (!Online) return Task.FromResult(LicenseActivationResult.Fail(ActivationFailure.ServerError, "servidor caído"));

        if (!ActivationSucceeds || ActivationFailureCode.Length > 0)
        {
            var failure = LicenseDtos.MapFailure(ActivationFailureCode, null, out var message);
            return Task.FromResult(LicenseActivationResult.Fail(failure,
                message.Length == 0 ? LicenseDtos.DefaultFailureMessage(failure) : message));
        }

        return Task.FromResult(LicenseActivationResult.Ok(new LicenseActivation(
            "olivia", ServerLicensePlan.Lifetime, "A1B2C3D4", DateTimeOffset.UtcNow.AddSeconds(-5), null, "ACTIVE")));
    }

    public Task<LicenseValidationResult> ValidateAsync(string? sessionToken, string machineId, CancellationToken cancellationToken)
    {
        Calls.Add("validate");
        if (!Online)
        {
            return Task.FromResult(new LicenseValidationResult(false, Policy, LicenseApiResult<object>.Unreachable, "sin conexión", false));
        }

        return Task.FromResult(new LicenseValidationResult(AllowValidation, Policy, ValidationCode, "respuesta del servidor", false));
    }

    public Task<AuthResponse> LogoutAsync(string? sessionToken, string machineId, CancellationToken cancellationToken)
    {
        Calls.Add("logout");
        return Task.FromResult(AuthResponse.Ok(new LicenseSession("token", null, new LicenseUser("1", "olivia"))));
    }

    private static AuthResponse Session(string userName) =>
        AuthResponse.Ok(new LicenseSession("token-" + userName, DateTimeOffset.UtcNow.AddHours(1), new LicenseUser("id-" + userName, userName)));
}

/// <summary>Manejador HTTP que responde por ruta y permite cortar la descarga a mitad.</summary>
internal sealed class StubHttpHandler : HttpMessageHandler
{
    public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } = _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);

    public List<HttpRequestMessage> Requests { get; } = [];

    public int DownloadCalls { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (request.RequestUri?.AbsolutePath.EndsWith("/download", StringComparison.Ordinal) == true) DownloadCalls++;
        return Task.FromResult(Responder(request));
    }

    public static HttpResponseMessage Json(string json, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>Respuesta que se corta a los <paramref name="bytes"/> indicados, como una conexión perdida.</summary>
    public static HttpResponseMessage Cut(byte[] payload, int bytes)
    {
        var stream = new MemoryStream(payload, 0, Math.Min(bytes, payload.Length));
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(stream) };
        response.Content.Headers.ContentLength = payload.Length;
        return response;
    }

    /// <summary>Respuesta a un <c>Range</c> con el resto del archivo y código 206.</summary>
    public static HttpResponseMessage Tail(byte[] rest)
    {
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.PartialContent) { Content = new StreamContent(new MemoryStream(rest)) };
        response.Content.Headers.ContentLength = rest.Length;
        return response;
    }

    /// <summary>Respuesta completa con longitud conocida.</summary>
    public static HttpResponseMessage Full(byte[] payload)
    {
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(payload)) };
        response.Content.Headers.ContentLength = payload.Length;
        return response;
    }
}

/// <summary>Arrancador falso del ejecutable de actualización: solo simula el reemplazo del EXE.</summary>
internal sealed class FakeUpdaterLauncher : IUpdaterLauncher
{
    public bool Succeeds { get; set; }

    public bool RolledBack { get; set; }

    public string? UpdaterPath { get; set; }

    public ApplyRequest? LastRequest { get; private set; }

    public bool IsAvailable => UpdaterPath is not null && File.Exists(UpdaterPath);

    public string? Path => UpdaterPath;

    public Task<ApplyResult> StartAsync(ApplyRequest request, CancellationToken cancellationToken)
    {
        LastRequest = request;

        if (!Succeeds)
        {
            return Task.FromResult(new ApplyResult(false, "El ejecutable está bloqueado por otro proceso.", RolledBack, "detalle"));
        }

        // El updater real coloca el archivo nuevo en su destino.
        File.Copy(request.NewExecutablePath, request.TargetPath, overwrite: true);
        return Task.FromResult(new ApplyResult(true, "Actualización aplicada.", false, string.Empty));
    }
}
