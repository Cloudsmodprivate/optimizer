using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace CloudModz.Server.Tests;

/// <summary>Llamadas al servidor desde la perspectiva de un cliente (panel o app).</summary>
public sealed partial class ServerFactory
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public HttpClient? GitHubClient { get; set; }

    public async Task<JsonNode> GetAsync(string path, string? token = null, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await (client ?? CreateClient()).SendAsync(request).ConfigureAwait(false);
        return await ReadAsync(response).ConfigureAwait(false);
    }

    public async Task<JsonNode> PostAsync(string path, object? body, string? token = null, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body, options: Json)
        };
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await (client ?? CreateClient()).SendAsync(request).ConfigureAwait(false);
        return await ReadAsync(response).ConfigureAwait(false);
    }

    public async Task<JsonNode> PutAsync(string path, object? body, string? token = null, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, path)
        {
            Content = JsonContent.Create(body, options: Json)
        };
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await (client ?? CreateClient()).SendAsync(request).ConfigureAwait(false);
        return await ReadAsync(response).ConfigureAwait(false);
    }

    public async Task<JsonNode> DeleteAsync(string path, string? token = null, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await (client ?? CreateClient()).SendAsync(request).ConfigureAwait(false);
        return await ReadAsync(response).ConfigureAwait(false);
    }

    public static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        JsonNode node = string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text)!;
        if (node is JsonObject obj)
        {
            obj["_status"] = (int)response.StatusCode;
            if (response.Headers.RetryAfter?.Delta is { } retryAfter) obj["_retryAfterSeconds"] = (int)retryAfter.TotalSeconds;
            else if (response.Headers.RetryAfter?.Date is { } date) obj["_retryAfterDate"] = date.ToString("R");
            obj["_headers"] = JsonSerializer.SerializeToNode(response.Headers.ToDictionary(
                header => header.Key, header => string.Join(", ", header.Value)), Json);
        }

        return node;
    }

    public static int Status(JsonNode node) => node["_status"]!.GetValue<int>();

    public static string? Code(JsonNode node) => node["code"]?.GetValue<string>();

    // --- Atajos del panel ---------------------------------------------------------------------

    public async Task<string> OwnerTokenAsync()
    {
        // El owner se autentica siempre desde la IP por defecto: los tests que cambian de IP no deben gastar
        // (ni contar) la ventana de la cuenta ni la de esa dirección.
        ClientIp = DefaultIp;
        // Prueba de acceso de Development: no consume el límite de intentos de /auth/owner-login entre tests.
        var result = await PostAsync("/api/v1/auth/owner-login", new { userName = OwnerUser, password = OwnerToken }).ConfigureAwait(false);
        var status = Status(result);
        if (status != 200)
            throw new InvalidOperationException($"Login de owner fallido ({status}): {result.ToJsonString()}");
        return result["token"]!.GetValue<string>();
    }

    public async Task<JsonArray> CreateKeysAsync(string ownerToken, int count, int maxDevices = 1, int? durationDays = null,
        string plan = "LIFETIME", DateTimeOffset? expiresUtc = null, string? note = null)
    {
        var result = await PostAsync("/api/v1/licenses/batch", new { count, plan, durationDays, expiresUtc, maxDevices, note }, ownerToken).ConfigureAwait(false);
        if (Status(result) != 201)
            throw new InvalidOperationException($"Creación de lote fallida ({Status(result)}): {result.ToJsonString()}");
        return result["keys"]!.AsArray();
    }

    public async Task<JsonNode> RegisterAsync(string userName, string key, string? deviceId = null, string? password = null)
    {
        return await PostAsync("/api/v1/auth/register", new
        {
            userName,
            password = password ?? "Password2026!",
            key,
            deviceId = deviceId ?? TestData.NewDevice(),
            deviceLabel = "Equipo de pruebas",
            clientVersion = "1.0.0"
        }).ConfigureAwait(false);
    }

    public async Task<JsonNode> LoginAsync(string userName, string password = "Password2026!", string? deviceId = null)
    {
        return await PostAsync("/api/v1/auth/login", new
        {
            userName,
            password,
            deviceId,
            deviceLabel = "Equipo de pruebas",
            clientVersion = "1.0.0"
        }).ConfigureAwait(false);
    }

    public Task<JsonNode> ValidateAsync(string token, string deviceId, string? appVersion = "1.0.0", string? osVersion = "Windows 11 26100") =>
        PostAsync("/api/v1/auth/validate", new { token, deviceId, appVersion, osVersion });

    public async Task<int> CountRowsAsync(string table, string? where = null)
    {
        var factory = Services.GetRequiredService<CloudModz.Server.Data.SqliteConnectionFactory>();
        await using var connection = await factory.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table}" + (where is null ? ";" : $" WHERE {where};");
        return (int)(long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    /// <summary>Valores de texto de la primera columna de una consulta (comprobaciones de persistencia).</summary>
    public async Task<List<string>> QueryStringsAsync(string sql)
    {
        var factory = Services.GetRequiredService<CloudModz.Server.Data.SqliteConnectionFactory>();
        await using var connection = await factory.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        var values = new List<string>();
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            if (!reader.IsDBNull(0)) values.Add(reader.GetString(0));
        }

        return values;
    }

    /// <summary>Filas de una consulta, con cada columna normalizada a bytes (también las numéricas).</summary>
    public async Task<List<byte[][]>> QueryByteArraysAsync(string sql)
    {
        var factory = Services.GetRequiredService<CloudModz.Server.Data.SqliteConnectionFactory>();
        await using var connection = await factory.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        var rows = new List<byte[][]>();
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            var values = new byte[reader.FieldCount][];
            for (var index = 0; index < reader.FieldCount; index++)
            {
                values[index] = reader.IsDBNull(index)
                    ? []
                    : reader.GetValue(index) switch
                    {
                        byte[] blob => blob,
                        long number => System.Text.Encoding.UTF8.GetBytes(number.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        string text => System.Text.Encoding.UTF8.GetBytes(text),
                        var other => System.Text.Encoding.UTF8.GetBytes(other.ToString() ?? string.Empty)
                    };
            }

            rows.Add(values);
        }

        return rows;
    }

    /// <summary>Contenido completo del archivo SQLite como texto (para comprobar que no hay secretos en claro).</summary>
    public async Task<string> ReadDatabaseAsTextAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var bytes = await File.ReadAllBytesAsync(DatabasePath).ConfigureAwait(false);
        return System.Text.Encoding.Latin1.GetString(bytes);
    }

    /// <summary>Emite una key del panel (todo el alfabeto CKU es válido, incluida la L).</summary>
    public async Task<string> CreateUsableKeyAsync(string ownerToken, int maxDevices = 1, int? durationDays = null)
    {
        var plan = durationDays.HasValue ? "CUSTOM" : "LIFETIME";
        return (await CreateKeysAsync(ownerToken, 1, maxDevices, durationDays, plan).ConfigureAwait(false))[0]!["key"]!.GetValue<string>();
    }

    public async Task<JsonNode> LastHeartbeatRoomAsync()
    {
        var owner = await OwnerTokenAsync().ConfigureAwait(false);
        return await GetAsync("/api/v1/heartbeats?limit=1", owner).ConfigureAwait(false);
    }

    public Task<HttpResponseMessage> RawGetAsync(string path) => CreateClient().GetAsync(path);

    public static JsonNode Require(JsonNode node, int expectedStatus, string context)
    {
        var actual = Status(node);
        if (actual != expectedStatus)
            throw new HttpRequestException($"Se esperaba HTTP {expectedStatus} en {context} y llegó {actual}: {node.ToJsonString()}");
        return node;
    }
}
