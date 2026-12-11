using System.Security.Cryptography;
using System.Text;
using CloudModz.Server.Licensing;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>
/// Formato CKU: generación, normalización, checksum, entropía y rechazo de entradas ambiguas.
/// <para>
/// Alfabeto de 32 símbolos: <c>23456789ABCDEFGHJKLMNPQRSTUVWXYZ</c> — sin <c>0</c>/<c>O</c> ni <c>1</c>/<c>I</c>,
/// conservando la <c>L</c> mayúscula para cuadrar 5 bits exactos por carácter (95 bits aleatorios + 1 de checksum).
/// </para>
/// </summary>
public sealed class KeyFormatTests
{
    private static readonly byte[] Secret = Encoding.UTF8.GetBytes("secreto-de-checksum-para-tests-0001");

    [Fact]
    public void Genera_keys_canonicas_con_prefijo_y_cuatro_bloques_de_cinco()
    {
        foreach (var key in KeyFormat.GenerateBatch(50, Secret))
        {
            var body = key.Replace("-", string.Empty);
            Assert.Equal(KeyFormat.CanonicalLength, key.Length);
            Assert.StartsWith("CKU-", key);
            Assert.Equal("CKU-" + Insert(body[3..]), key);
            Assert.All(body[3..], symbol => Assert.True(KeyFormat.Alphabet.Contains(symbol, StringComparison.Ordinal)));
            Assert.Equal(body.ToUpperInvariant(), body);
            Assert.True(KeyFormat.TryValidate(key, Secret, out var canonical, out var error), $"{key} -> {error}");
            Assert.Equal(KeyFormatError.None, error);
            Assert.Equal(key, canonical);
            Assert.Equal(new[] { 5, 5, 5, 5 }, body[3..].Chunk(5).Select(chunk => chunk.Length).ToArray());
        }
    }

    [Fact]
    public void La_key_generada_supera_la_validacion_de_checksum_independiente()
    {
        foreach (var key in KeyFormat.GenerateBatch(20, Secret))
        {
            var body = key.Replace("-", string.Empty)[KeyFormat.Prefix.Length..];
            Assert.Equal(KeyFormat.RandomSymbols, body.Length - 1);
            Assert.Equal(ExpectedChecksum(body[..KeyFormat.RandomSymbols]), body[^1]);
        }
    }

    [Fact]
    public void Entropia_real_es_95_bits_y_no_repite_claves_en_lotes_grandes()
    {
        Assert.Equal(19, KeyFormat.RandomSymbols);
        Assert.Equal(5, KeyFormat.BitsPerSymbol);
        Assert.Equal(95, KeyFormat.RandomEntropyBits);
        Assert.Equal(95, KeyFormat.EntropyBits);
        Assert.Equal(5, KeyFormat.ChecksumBits); // el checksum ocupa un símbolo completo
        Assert.Equal(20, KeyFormat.PayloadSymbols);
        Assert.Equal(27, KeyFormat.CanonicalLength);

        var keys = KeyFormat.GenerateBatch(100, Secret);
        Assert.Equal(100, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(20, keys[0].Replace("-", string.Empty).Length - KeyFormat.Prefix.Length);
    }

    /// <summary>Variantes tipográficas que produce el usuario al copiar la key: todas dan la misma canónica.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Normaliza_mayusculas_espacios_y_separadores(int variant)
    {
        var body = BodyOfValidKey();
        var canonical = "CKU-" + Insert(body);
        var blocks = body.Chunk(5).Select(chunk => new string(chunk)).ToArray();

        var input = variant switch
        {
            0 => canonical.ToLowerInvariant(),
            1 => $"  CKU {string.Join(' ', blocks)}  ",
            2 => "CKU" + body,
            3 => "CKU_" + string.Join('_', blocks),
            _ => "CKU-" + blocks[0] + "\t" + blocks[1] + blocks[2] + "\n" + blocks[3]
        };

        Assert.True(KeyFormat.TryValidate(input, Secret, out var result, out var error), $"{input} -> {error}");
        Assert.Equal(canonical, result);
        Assert.Equal("CKU" + body, KeyFormat.Normalize(input));
    }

    [Fact]
    public void La_key_de_ejemplo_del_enunciado_se_normaliza_y_acepta_la_L()
    {
        const string example = "CKU-LDWNB-JCKJM-S32U3-HJ4TC";

        Assert.Equal("CKULDWNBJCKJMS32U3HJ4TC", KeyFormat.Normalize(example));
        Assert.Equal(example, KeyFormat.ToCanonical(" cku ldwnb-jckjm s32u3 hj4tc "));

        // L es un símbolo más del alfabeto: solo el checksum decide (este ejemplo no lo lleva correcto).
        Assert.False(KeyFormat.TryValidate(example, Secret, out _, out var error));
        Assert.Equal(KeyFormatError.ChecksumMismatch, error);
    }

    [Fact]
    public void Acepta_la_L_mayuscula_dentro_del_cuerpo_si_el_checksum_es_correcto()
    {
        var body = CreateBodyWith('L');
        var key = "CKU-" + Insert(body);

        Assert.Contains('L', body);
        Assert.True(KeyFormat.TryValidate(key, Secret, out var canonical, out var error), error.ToString());
        Assert.Equal(key, canonical);
    }

    [Theory]
    [InlineData('0')]
    [InlineData('O')]
    [InlineData('1')]
    [InlineData('I')]
    public void Rechaza_caracteres_ambiguos(char ambiguous)
    {
        var body = BodyOfValidKey();
        for (var index = 0; index < body.Length - 1; index++)
        {
            var candidate = body.ToCharArray();
            candidate[index] = ambiguous;
            var text = "CKU" + new string(candidate);

            Assert.False(KeyFormat.TryValidate(text, Secret, out _, out var error));
            Assert.Equal(KeyFormatError.AmbiguousCharacter, error);
        }
    }

    [Fact]
    public void El_alfabeto_tiene_32_simbolos_y_excluye_cero_o_uno_i()
    {
        Assert.Equal(32, KeyFormat.Alphabet.Length);
        Assert.Equal(KeyFormat.Alphabet.Length, KeyFormat.Alphabet.Distinct().Count());
        Assert.Equal("23456789ABCDEFGHJKLMNPQRSTUVWXYZ", KeyFormat.Alphabet);
        foreach (var excluded in new[] { '0', 'O', '1', 'I' })
        {
            Assert.Equal(-1, KeyFormat.Alphabet.IndexOf(excluded));
        }

        // L mayúscula se conserva: sin ella quedarían 30 símbolos y no habría 5 bits exactos por carácter.
        Assert.NotEqual(-1, KeyFormat.Alphabet.IndexOf('L'));
        Assert.DoesNotContain('L', KeyFormat.AmbiguousCharacters.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("CKU-LDWNB-JCKJM-S32U3")]                // 15 símbolos
    [InlineData("CKU-LDWNB-JCKJM-S32U3-HJ4TCX")]         // 21 símbolos
    [InlineData("XXX-LDWNB-JCKJM-S32U3-HJ4TC")]          // prefijo incorrecto
    [InlineData("CKU-LDWNB-JCKJM-S32U3-HJ4T$")]          // carácter fuera del alfabeto y longitud correcta
    public void Rechaza_formatos_invalidos(string input)
    {
        Assert.False(KeyFormat.TryValidate(input, Secret, out var canonical, out var error));
        Assert.NotEqual(KeyFormatError.None, error);
        Assert.Empty(canonical);
    }

    [Fact]
    public void Un_caracter_fuera_del_alfabeto_en_la_longitud_correcta_da_InvalidCharacter()
    {
        var body = BodyOfValidKey().ToCharArray();
        body[7] = '#';
        Assert.False(KeyFormat.TryValidate("CKU" + new string(body), Secret, out _, out var error));
        Assert.Equal(KeyFormatError.InvalidCharacter, error);
    }

    [Fact]
    public void Las_keys_del_formato_anterior_CMZ1_se_identifican_aparte()
    {
        Assert.False(KeyFormat.TryValidate("CMZ1.AQECmw3vYmN1aXo5.AQECmw3vYmN1aXo5", Secret, out _, out var error));
        Assert.Equal(KeyFormatError.LegacyCmzKey, error);
    }

    [Fact]
    public void Rechaza_checksum_invalido()
    {
        var body = BodyOfValidKey();
        var correct = ExpectedChecksum(body[..KeyFormat.RandomSymbols]);
        var wrong = NextSymbol(correct, 1);
        var tampered = "CKU" + body[..KeyFormat.RandomSymbols] + wrong;

        Assert.False(KeyFormat.TryValidate(tampered, Secret, out _, out var error));
        Assert.Equal(KeyFormatError.ChecksumMismatch, error);
        Assert.True(KeyFormat.TryValidate("CKU" + body, Secret, out _, out _));
    }

    [Fact]
    public void El_checksum_detecta_cualquier_cambio_en_el_ultimo_simbolo_aleatorio()
    {
        // Una key corrupta sigue siendo sintácticamente válida: solo la detecta el checksum. Si la errata
        // deja el mismo símbolo de checksum (1 de 32 casos) la key es otra key válida, no un error, y por eso
        // el test afirma sobre el checksum recalculado, no sobre el rechazo.
        var body = BodyOfValidKey();
        var checkedSymbols = 0;
        for (var index = 0; index < KeyFormat.Alphabet.Length; index++)
        {
            var symbol = KeyFormat.Alphabet[index];
            if (symbol == body[KeyFormat.RandomSymbols - 1]) continue;
            checkedSymbols++;

            var candidate = body.ToCharArray();
            candidate[KeyFormat.RandomSymbols - 1] = symbol;
            var valid = KeyFormat.TryValidate("CKU" + new string(candidate), Secret, out _, out var error);
            var expected = KeyFormat.ComputeChecksumSymbol(candidate.AsSpan(0, KeyFormat.RandomSymbols), Secret);

            if (expected == candidate[KeyFormat.RandomSymbols])
            {
                Assert.True(valid, "Una errata que conserva el checksum debe seguir validando.");
                Assert.Equal(KeyFormatError.None, error);
            }
            else
            {
                Assert.False(valid, "Una letra distinta debe romper el checksum.");
                Assert.Equal(KeyFormatError.ChecksumMismatch, error);
            }
        }

        Assert.Equal(31, checkedSymbols);
        Assert.True(KeyFormat.TryValidate("CKU" + body, Secret, out _, out _));
    }

    [Fact]
    public void Un_error_al_azar_se_detecta_casi_siempre()
    {
        // Con 5 bits de checksum una sola errata pasa ~1 de cada 32 veces; sobre 475 erratas la tasa
        // aceptada debe quedar muy por debajo del 15 %.
        var accepted = 0;
        var total = 0;
        for (var index = 0; index < 25; index++)
        {
            var body = BodyOfValidKey().ToCharArray();
            for (var position = 0; position < KeyFormat.RandomSymbols; position++)
            {
                var candidate = (char[])body.Clone();
                candidate[position] = NextSymbol(candidate[position], 7);
                if (KeyFormat.TryValidate("CKU" + new string(candidate), Secret, out _, out var error))
                {
                    accepted++;
                }
                else
                {
                    Assert.Equal(KeyFormatError.ChecksumMismatch, error);
                }

                total++;
            }
        }

        Assert.InRange(accepted / (double)total, 0.0, 0.15);
    }

    [Fact]
    public void El_checksum_depende_del_secreto()
    {
        var otherSecret = Encoding.UTF8.GetBytes("otro-secreto-de-checksum-distinto-0203");
        var mismatches = 0;
        for (var index = 0; index < 20; index++)
        {
            var body = BodyOfValidKey();
            var canonical = "CKU" + body;
            Assert.True(KeyFormat.TryValidate(canonical, Secret, out _, out _));

            if (KeyFormat.TryValidate(canonical, otherSecret, out _, out var error))
            {
                Assert.Equal(ExpectedChecksumWith(body[..KeyFormat.RandomSymbols], otherSecret), body[^1]);
            }
            else
            {
                Assert.Equal(KeyFormatError.ChecksumMismatch, error);
                mismatches++;
            }
        }

        Assert.True(mismatches > 15, "El checksum debe cambiar con el secreto.");
    }

    [Fact]
    public void Enmascara_sin_revelar_el_cuerpo()
    {
        var key = "CKU-" + Insert(BodyOfValidKey());
        var masked = KeyFormat.Mask(key);
        var body = key.Replace("-", string.Empty)[3..];

        Assert.StartsWith("CKU-", masked);
        Assert.EndsWith(body[^5..], masked);
        Assert.Contains("*****", masked);
        Assert.DoesNotContain(body[5..10], masked);
        Assert.DoesNotContain(body[10..15], masked);
    }

    [Fact]
    public void El_hash_es_sha256_hex_del_texto_canonico_y_estable()
    {
        var key = "CKU-" + Insert(BodyOfValidKey());
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

        Assert.Equal(expected, KeyFormat.ComputeKeyHash(key));
        Assert.Equal(64, expected.Length);
        Assert.Equal(KeyFormat.ComputeKeyHash(key), KeyFormat.ComputeKeyHash(KeyFormat.ToCanonical(key.ToLowerInvariant())));
        Assert.NotEqual(KeyFormat.ComputeKeyHash(key), KeyFormat.ComputeKeyHash("CKU-" + Insert(BodyOfValidKey())));
    }

    [Fact]
    public void Un_lote_no_repite_claves_ya_conocidas()
    {
        var first = KeyFormat.GenerateBatch(5, Secret);
        var known = new HashSet<string>(first, StringComparer.Ordinal);
        var second = KeyFormat.GenerateBatch(5, Secret, known);

        Assert.Empty(second.Intersect(known));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void El_lote_se_acota_entre_1_y_100(int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KeyFormat.GenerateBatch(count, Secret));
    }

    private static string BodyOfValidKey() => CreateBodyWith(null);

    /// <summary>Cuerpo de 20 símbolos con checksum correcto, forzando <paramref name="forced"/> si se indica.</summary>
    private static string CreateBodyWith(char? forced)
    {
        for (var attempt = 0; attempt < 5000; attempt++)
        {
            var candidate = KeyFormat.GenerateBatch(1, Secret)[0].Replace("-", string.Empty)[3..];
            if (forced is not { } symbol) return candidate;

            var chars = candidate.ToCharArray();
            chars[3] = symbol;
            chars[^1] = KeyFormat.ComputeChecksumSymbol(chars.AsSpan(0, KeyFormat.RandomSymbols), Secret);
            var forcedBody = new string(chars);
            if (KeyFormat.TryValidate("CKU" + forcedBody, Secret, out _, out _)) return forcedBody;
        }

        throw new InvalidOperationException("No se pudo construir el cuerpo de prueba.");
    }

    private static string Insert(string body) =>
        string.Join('-', body.Chunk(5).Select(chunk => new string(chunk)));

    private static char ExpectedChecksum(string randomSymbols) => ExpectedChecksumWith(randomSymbols, Secret);

    private static char ExpectedChecksumWith(string randomSymbols, byte[] secret)
    {
        var message = new byte[3 + randomSymbols.Length];
        message[0] = (byte)'C';
        message[1] = (byte)'K';
        message[2] = (byte)'U';
        for (var index = 0; index < randomSymbols.Length; index++)
        {
            message[3 + index] = (byte)KeyFormat.Alphabet.IndexOf(randomSymbols[index]);
        }

        var mac = HMACSHA256.HashData(secret, message);
        return KeyFormat.Alphabet[mac[0] & 0x1F];
    }

    private static char NextSymbol(char current, int steps)
    {
        var index = KeyFormat.Alphabet.IndexOf(current);
        return KeyFormat.Alphabet[(index + steps) % KeyFormat.Alphabet.Length];
    }
}
