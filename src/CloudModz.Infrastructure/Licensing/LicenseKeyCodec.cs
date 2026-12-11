using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CloudModz.Infrastructure.Licensing;

/// <summary>
/// Formato de key: CMZ1.&lt;payload base64url&gt;.&lt;firma ECDSA P-256 base64url&gt;.
/// El payload incluye versión, plan, identificador aleatorio y fecha de emisión.
/// </summary>
public static class LicenseKeyCodec
{
    public const string Prefix = "CMZ1";
    private const byte CurrentVersion = 1;
    private const int PayloadLength = 20;
    private const int KeyIdLength = 8;

    public static string Create(
        LicensePlan plan,
        ECDsa signingKey,
        DateTimeOffset issuedAtUtc,
        byte[]? keyId = null)
    {
        ArgumentNullException.ThrowIfNull(signingKey);

        if (plan is not LicensePlan.Lifetime and not LicensePlan.Weekly)
            throw new ArgumentOutOfRangeException(nameof(plan), "Plan de licencia no válido.");

        keyId ??= RandomNumberGenerator.GetBytes(KeyIdLength);
        if (keyId.Length != KeyIdLength)
            throw new ArgumentException($"El identificador debe tener {KeyIdLength} bytes.", nameof(keyId));

        var payload = new byte[PayloadLength];
        payload[0] = CurrentVersion;
        payload[1] = (byte)plan;
        keyId.CopyTo(payload.AsSpan(2, KeyIdLength));
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(10, 8), issuedAtUtc.ToUnixTimeSeconds());
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(18, 2), (ushort)plan.DurationDays());

        var signature = signingKey.SignData(
            payload,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        return $"{Prefix}.{Base64Url.Encode(payload)}.{Base64Url.Encode(signature)}";
    }

    public static bool TryValidate(
        string? text,
        ReadOnlySpan<byte> publicKey,
        DateTimeOffset nowUtc,
        out LicenseKeyPayload payload,
        out string error)
    {
        payload = null!;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Escribe la key de activación.";
            return false;
        }

        var cleaned = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
        var parts = cleaned.Split('.');
        if (parts.Length != 3 || !parts[0].Equals(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            error = "El formato de la key no es correcto.";
            return false;
        }

        if (!Base64Url.TryDecode(parts[1], out var payloadBytes) || payloadBytes.Length != PayloadLength)
        {
            error = "La key está incompleta o dañada.";
            return false;
        }

        if (!Base64Url.TryDecode(parts[2], out var signature))
        {
            error = "La firma de la key no es válida.";
            return false;
        }

        if (payloadBytes[0] != CurrentVersion)
        {
            error = "La versión de la key no es compatible con esta aplicación.";
            return false;
        }

        if (!Enum.IsDefined(typeof(LicensePlan), (int)payloadBytes[1]))
        {
            error = "La key contiene un plan desconocido.";
            return false;
        }

        var plan = (LicensePlan)payloadBytes[1];
        var duration = BinaryPrimitives.ReadUInt16BigEndian(payloadBytes.AsSpan(18, 2));
        if (duration != plan.DurationDays())
        {
            error = "La duración de la key no coincide con su plan.";
            return false;
        }

        var signatureValid = false;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKey, out _);
            signatureValid = key.VerifyData(
                payloadBytes,
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            error = "La clave pública de la aplicación no es válida.";
            return false;
        }

        if (!signatureValid)
        {
            error = "La firma de la key no es válida.";
            return false;
        }

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(
            BinaryPrimitives.ReadInt64BigEndian(payloadBytes.AsSpan(10, 8)));

        if (issuedAt > nowUtc.AddMinutes(10))
        {
            error = "La fecha de emisión de la key no es válida.";
            return false;
        }

        payload = new LicenseKeyPayload(
            payloadBytes[0],
            plan,
            Convert.ToHexString(payloadBytes.AsSpan(2, KeyIdLength)),
            issuedAt,
            duration);

        error = string.Empty;
        return true;
    }
}