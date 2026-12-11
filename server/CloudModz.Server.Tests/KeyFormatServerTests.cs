using CloudModz.Server.Licensing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>
/// Formato CKU a través del servidor real: generación en lote, normalización, checksum y uso de la key en
/// <c>/auth/register</c>. El alfabeto incluye la <c>L</c> (95 bits aleatorios + 1 símbolo de checksum) y solo
/// se rechazan los caracteres realmente ambiguos: <c>0</c>, <c>O</c>, <c>1</c> e <c>I</c>.
/// </summary>
public sealed class KeyFormatServerTests : IClassFixture<ServerFactory>
{
    private readonly ServerFactory _factory;

    public KeyFormatServerTests(ServerFactory factory) => _factory = factory;

    [Fact]
    public async Task El_lote_del_panel_genera_keys_canonicas_unicas()
    {
        var owner = await _factory.OwnerTokenAsync();
        var keys = await _factory.CreateKeysAsync(owner, 12);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in keys)
        {
            var key = node!["key"]!.GetValue<string>();
            Assert.Matches("^CKU-[A-Z2-9]{5}(-[A-Z2-9]{5}){3}$", key);
            Assert.True(seen.Add(key), "El lote repite una key.");
            Assert.Equal(KeyFormat.Mask(key), node["license"]!["keyMasked"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Una_key_emitida_con_L_se_registra_sin_problemas()
    {
        var owner = await _factory.OwnerTokenAsync();
        var withL = (await _factory.CreateKeysAsync(owner, 40)).First(node =>
            node!["key"]!.GetValue<string>().Contains('L', StringComparison.Ordinal));
        var key = withL!["key"]!.GetValue<string>();

        var result = await _factory.RegisterAsync(TestData.UniqueUser("conL"), key);
        Assert.Equal(201, ServerFactory.Status(result));
        Assert.Equal(KeyFormat.Mask(key), result["license"]!["keyMasked"]!.GetValue<string>());
        Assert.Equal("ACTIVE", result["license"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task La_base_de_datos_guarda_hash_y_mascara_pero_nunca_la_key()
    {
        var owner = await _factory.OwnerTokenAsync();
        var keys = await _factory.CreateKeysAsync(owner, 1);
        var key = keys[0]!["key"]!.GetValue<string>();
        var licenseId = keys[0]!["license"]!["id"]!.GetValue<string>();

        var repository = _factory.Services.GetRequiredService<CloudModz.Server.Data.LicenseRepository>();
        var stored = await repository.GetByIdAsync(licenseId);
        Assert.NotNull(stored);
        Assert.Equal(KeyFormat.ComputeKeyHash(key), stored!.KeyHash);
        Assert.Equal(KeyFormat.Mask(key), stored.KeyMasked);
        Assert.True(stored.KeyHash.Length == 64 && stored.KeyHash.All(char.IsAsciiHexDigitUpper));

        // El archivo SQLite completo no contiene ni la key con guiones ni su cuerpo sin ellos.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var bytes = await File.ReadAllBytesAsync(_factory.DatabasePath);
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        Assert.DoesNotContain(key, text);
        Assert.DoesNotContain(key.Replace("-", string.Empty), text);
    }

    [Fact]
    public async Task El_registro_normaliza_minusculas_y_sin_guiones()
    {
        var owner = await _factory.OwnerTokenAsync();
        var key = (await _factory.CreateKeysAsync(owner, 1))[0]!["key"]!.GetValue<string>();
        var input = key.Replace("-", string.Empty).ToLowerInvariant();

        var result = await _factory.RegisterAsync(TestData.UniqueUser("normaliza"), input);
        Assert.Equal(201, ServerFactory.Status(result));
        Assert.Equal(KeyFormat.Mask(key), result["license"]!["keyMasked"]!.GetValue<string>());
        Assert.Equal("ACTIVE", result["license"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task El_registro_rechaza_una_key_mal_escrita_por_checksum_antes_de_tocar_la_base()
    {
        var owner = await _factory.OwnerTokenAsync();
        var key = (await _factory.CreateKeysAsync(owner, 1))[0]!["key"]!.GetValue<string>();

        var body = key.Replace("-", string.Empty).ToCharArray();
        body[5] = body[5] == 'Z' ? 'Y' : (char)(body[5] + 1);
        var tampered = "CKU" + new string(body);

        var before = await _factory.CountRowsAsync("users");
        var result = await _factory.RegisterAsync(TestData.UniqueUser("erratas"), tampered);

        Assert.Equal(400, ServerFactory.Status(result));
        Assert.Equal("KEY_INVALID", ServerFactory.Code(result));
        Assert.Equal(before, await _factory.CountRowsAsync("users"));
    }

    [Fact]
    public async Task El_registro_rechaza_caracteres_ambiguos()
    {
        var owner = await _factory.OwnerTokenAsync();
        var key = (await _factory.CreateKeysAsync(owner, 1))[0]!["key"]!.GetValue<string>();

        foreach (var ambiguous in new[] { "O", "0", "I", "1" })
        {
            // Se listan con guiones para que el validador llegue a la comprobación de caracteres (no a la de longitud).
            var body = key.Replace("-", string.Empty).ToCharArray();
            body[3] = ambiguous[0];
            var payload = "CKU-" + string.Join('-',
                new string(body, 3, 5), new string(body, 8, 5), new string(body, 13, 5), new string(body, 18, 5));

            var result = await _factory.RegisterAsync(TestData.UniqueUser("ambiguo"), payload);
            Assert.Equal(400, ServerFactory.Status(result));
            Assert.Equal("KEY_INVALID", ServerFactory.Code(result));
            Assert.Contains("(0, O, 1, I)", result["detail"]!.GetValue<string>(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Una_key_con_checksum_valido_pero_inexistente_da_KEY_NOT_FOUND()
    {
        var secret = _factory.Options.ChecksumSecret;
        var fabricated = KeyFormat.GenerateBatch(1, secret)[0];

        var result = await _factory.RegisterAsync(TestData.UniqueUser("inexistente"), fabricated);
        Assert.Equal(404, ServerFactory.Status(result));
        Assert.Equal("KEY_NOT_FOUND", ServerFactory.Code(result));
    }

    [Fact]
    public async Task La_entropia_de_1000_keys_no_repite_ni_reduce_el_espacio()
    {
        var owner = await _factory.OwnerTokenAsync();
        var keys = new List<string>();
        for (var batch = 0; batch < 10; batch++)
        {
            var created = await _factory.CreateKeysAsync(owner, 100);
            keys.AddRange(created.Select(node => node!["key"]!.GetValue<string>()));
        }

        Assert.Equal(1000, keys.Distinct(StringComparer.Ordinal).Count());

        // Distribución uniforme en los 19 símbolos aleatorios (19 000 posiciones, 32 símbolos, media 593.75;
        // ±4.5 sigma ≈ 125).
        var symbols = keys
            .Select(key => key.Replace("-", string.Empty)[3..])
            .SelectMany(body => body[..19])
            .ToArray();
        Assert.Equal(19_000, symbols.Length);
        foreach (var symbol in KeyFormat.Alphabet)
        {
            var count = symbols.Count(c => c == symbol);
            Assert.InRange(count, 440, 750);
        }
    }

    [Fact]
    public void El_checksum_usa_hmac_sha256_y_los_5_bits_bajos_del_primer_byte()
    {
        var secret = _factory.Options.ChecksumSecret;
        var body = KeyFormat.GenerateBatch(1, secret)[0].Replace("-", string.Empty)[3..];

        var message = new byte[22];
        message[0] = (byte)'C';
        message[1] = (byte)'K';
        message[2] = (byte)'U';
        for (var index = 0; index < 19; index++) message[3 + index] = (byte)KeyFormat.Alphabet.IndexOf(body[index]);
        var expected = KeyFormat.Alphabet[System.Security.Cryptography.HMACSHA256.HashData(secret, message)[0] & 0x1F];

        Assert.Equal(expected, body[^1]);
        Assert.Equal(expected, KeyFormat.ComputeChecksumSymbol(body.AsSpan(0, 19), secret));
    }

    [Fact]
    public async Task El_health_responde_sin_autenticacion()
    {
        var result = await _factory.GetAsync("/api/v1/health");
        Assert.Equal(200, ServerFactory.Status(result));
        Assert.True(result["ok"]!.GetValue<bool>());
        Assert.Equal(CloudModz.Server.Hosting.ServerOptions.ServerVersion, result["version"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(result["serverTimeUtc"]!.GetValue<string>()));
        Assert.Equal("nosniff", result["_headers"]!["X-Content-Type-Options"]!.GetValue<string>());
        Assert.Equal("DENY", result["_headers"]!["X-Frame-Options"]!.GetValue<string>());
        Assert.Equal("no-referrer", result["_headers"]!["Referrer-Policy"]!.GetValue<string>());
    }
}
