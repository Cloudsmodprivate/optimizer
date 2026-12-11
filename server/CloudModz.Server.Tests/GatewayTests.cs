using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CloudModz.Server.Hosting;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>
/// Gateway de GitHub: repositorio oficial siempre en whitelist, rechazo de terceros, lectura de la release
/// más alta por SemVer con etiquetas <c>v1.1.0</c> y descargas firmadas. GitHub se sustituye por un
/// <see cref="HttpMessageHandler"/> que devuelve JSON fijo; no se hace ninguna petición real.
/// </summary>
public sealed class GatewayTests
{
    private const string RepoJson =
        """{"full_name":"Cloudsmodprivate/optimizer","name":"optimizer","private":true,"default_branch":"main","owner":{"login":"Cloudsmodprivate"}}""";

    private static string ReleasesJson(params (string Tag, string Name, string Asset)[] releases)
    {
        var items = releases.Select(release => new
        {
            tag_name = release.Tag,
            name = release.Name,
            draft = false,
            prerelease = false,
            published_at = "2026-01-10T10:00:00Z",
            body = "Notas de la versión",
            html_url = $"https://github.com/Cloudsmodprivate/optimizer/releases/tag/{release.Tag}",
            assets = new[]
            {
                new
                {
                    name = release.Asset,
                    size = 1024,
                    content_type = "application/octet-stream",
                    browser_download_url = $"https://github.com/Cloudsmodprivate/optimizer/releases/download/{release.Tag}/{release.Asset}"
                }
            }
        });
        return System.Text.Json.JsonSerializer.Serialize(items);
    }

    /// <summary>Handler de pruebas: responde según la ruta pedida y registra los URI consultados.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string _releases;

        public StubHandler(string releases) => _releases = releases;

        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!.ToString();
            Requests.Add(uri);

            if (uri.Contains("/releases", StringComparison.Ordinal))
                return Task.FromResult(Json(_releases, "application/json"));

            if (uri.Contains("/repos/", StringComparison.Ordinal))
                return Task.FromResult(Json(RepoJson, "application/json"));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body, string contentType) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, contentType) };
    }

    private static ServerFactory FactoryWithGitHub(StubHandler handler)
    {
        // GitHub se sustituye por el handler falso y la whitelist de configuración queda vacía a propósito:
        // el oficial debe entrar igualmente por la unión de ServerOptions.
        var factory = new ServerFactory
        {
            GitHubClient = new HttpClient(handler),
            ConfiguredWhitelist = []
        };
        return factory;
    }

    [Fact]
    public async Task El_repositorio_oficial_esta_siempre_en_la_whitelist()
    {
        // Con la whitelist vacía (defecto de appsettings) el oficial sigue presente.
        Assert.Empty(ParseDefault());
        var effective = ServerOptions.WithOfficialRepository(ParseDefault());
        Assert.Single(effective);
        Assert.Equal("cloudsmodprivate/optimizer", effective[0]);

        // Y se une, no se reemplaza, con lo configurado.
        var merged = ServerOptions.WithOfficialRepository(ServerOptions.ParseWhitelist("otro/proyecto;https://github.com/tercero/repo"));
        Assert.Equal(3, merged.Count);
        Assert.Contains("cloudsmodprivate/optimizer", merged);
        Assert.Contains("otro/proyecto", merged);
        Assert.Contains("tercero/repo", merged);

        await Task.CompletedTask;
    }

    private static IReadOnlyList<string> ParseDefault() => ServerOptions.ParseWhitelist(string.Empty);

    [Fact]
    public async Task El_gateway_sirve_el_repositorio_oficial_sin_url()
    {
        var handler = new StubHandler(ReleasesJson(("v1.1.0", "CloudModz Optimizer 1.1.0", "CloudModz.Setup.exe")));
        await using var factory = FactoryWithGitHub(handler);

        var response = await factory.GetAsync("/api/v1/gateway/github");
        Assert.Equal(200, ServerFactory.Status(response));
        Assert.True(response["ok"]!.GetValue<bool>());
        Assert.Equal("Cloudsmodprivate/optimizer", response["repository"]!["fullName"]!.GetValue<string>());
        Assert.True(response["repository"]!["whitelisted"]!.GetValue<bool>());

        // Las peticiones salen hacia el repositorio oficial, nunca a otro.
        Assert.All(handler.Requests, uri => Assert.Contains("Cloudsmodprivate/optimizer", uri));

        // La descarga firmada apunta al endpoint del servidor, no a GitHub.
        var downloadUrl = response["downloadUrl"]!.GetValue<string>();
        Assert.StartsWith("/api/v1/downloads/", downloadUrl, StringComparison.Ordinal);
        Assert.DoesNotContain("github.com", downloadUrl, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task El_gateway_rechaza_un_repositorio_ajeno()
    {
        var handler = new StubHandler(ReleasesJson(("v1.1.0", "CloudModz Optimizer 1.1.0", "CloudModz.Setup.exe")));
        await using var factory = FactoryWithGitHub(handler);

        var response = await factory.GetAsync("/api/v1/gateway/github?url=https://github.com/atacante/falso");
        Assert.Equal(404, ServerFactory.Status(response));
        Assert.Equal("REPOSITORY_NOT_FOUND", ServerFactory.Code(response));

        // El rechazo es local: no se gasta ninguna petición contra GitHub.
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task La_etiqueta_con_prefijo_v_se_normaliza_a_la_version()
    {
        var handler = new StubHandler(ReleasesJson(
            ("v1.9.2", "1.9.2", "CloudModz.Setup.1.9.2.exe"),
            ("v1.10.0", "1.10.0", "CloudModz.Setup.exe"),
            ("v1.1.0", "1.1.0", "CloudModz.Setup.1.1.0.exe")));
        await using var factory = FactoryWithGitHub(handler);

        var response = await factory.GetAsync("/api/v1/gateway/github");
        Assert.Equal(200, ServerFactory.Status(response));

        // 1.10.0 es mayor que 1.9.2 (comparación por SemVer, no por texto) y la etiqueta v1.10.0 pierde la "v".
        Assert.Equal("1.10.0", response["latest"]!["version"]!.GetValue<string>());
        Assert.Equal("CloudModz.Setup.exe", response["latest"]!["assets"]![0]!["name"]!.GetValue<string>());
        Assert.True(response["isNewer"]!.GetValue<bool>());
        Assert.StartsWith("/api/v1/downloads/", response["downloadUrl"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_version_actual_al_dia_no_se_marca_como_actualizacion()
    {
        var handler = new StubHandler(ReleasesJson(("v1.1.0", "1.1.0", "CloudModz.Setup.exe")));
        await using var factory = FactoryWithGitHub(handler);

        var response = await factory.GetAsync("/api/v1/gateway/github?currentVersion=1.1.0");
        Assert.Equal(200, ServerFactory.Status(response));
        Assert.False(response["isNewer"]!.GetValue<bool>());

        // Con una versión anterior sí hay actualización, y v1.1.0 > 1.0.9.
        var older = await factory.GetAsync("/api/v1/gateway/github?currentVersion=1.0.9");
        Assert.Equal(200, ServerFactory.Status(older));
        Assert.True(older["isNewer"]!.GetValue<bool>());
    }

    [Fact]
    public async Task El_proxy_de_releases_entrega_el_formato_que_lee_el_cliente()
    {
        var handler = new StubHandler(ReleasesJson(("v1.1.0", "CloudModz Optimizer 1.1.0", "CloudModzOptimizer.exe")));
        await using var factory = FactoryWithGitHub(handler);

        var response = await factory.GetAsync("/api/v1/github/releases?currentVersion=1.0.0");
        Assert.True(ServerFactory.Status(response) == 200, response.ToJsonString());
        Assert.True(response["isNewer"]!.GetValue<bool>());

        var release = response["releases"]![0]!;
        Assert.Equal("v1.1.0", release["tag_name"]!.GetValue<string>());
        Assert.False(release["draft"]!.GetValue<bool>());

        var download = release["assets"]![0]!["browser_download_url"]!.GetValue<string>();
        Assert.Contains("/api/v1/downloads/", download, StringComparison.Ordinal);
        Assert.DoesNotContain("github.com", download, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void La_version_de_la_etiqueta_se_parsea_sin_la_v()
    {
        Assert.True(SemVer.TryParse("v1.1.0", out var prefixed));
        Assert.Equal("1.1.0", prefixed.ToString());
        Assert.True(SemVer.TryParse("1.10.0", out var current));
        Assert.True(current > prefixed);
        Assert.True(SemVer.CompareStrings("v1.10.0", "1.9.2") > 0);
    }
}
