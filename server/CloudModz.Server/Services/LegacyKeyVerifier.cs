using System.Buffers.Binary;
using System.Security.Cryptography;
using CloudModz.Server.Data;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Services;

/// <summary>Contenido firmado de una key legada <c>CMZ1</c> (mismo formato que el cliente offline).</summary>
public sealed record LegacyKeyPayload(int Version, int Plan, string KeyId, DateTimeOffset IssuedAtUtc, int DurationDays);

public enum LegacyKeyError
{
    None,
    Malformed,
    BadSignature,
    UnsupportedVersion,
    UnknownPlan,
    InvalidDuration,
    IssuedInFuture
}

/// <summary>
/// Verificación server-side de las keys ECDSA <c>CMZ1.&lt;payload&gt;.&lt;firma&gt;</c> emitidas por
/// <c>tools/CloudModz.KeyGen</c>, para poder importarlas al formato online <c>CKU</c>.
/// La implementación replica el codec del cliente sin depender de su ensamblado (que apunta a
/// <c>net10.0-windows</c>) para que el servidor se pueda desplegar en cualquier plataforma.
/// </summary>
public static class LegacyKeyVerifier
{
    // Copia literal de CloudModz.Infrastructure/Licensing/LicenseKeyValidator.cs (ProductionPublicKeyBase64):
    // clave pública ECDSA P-256 en SubjectPublicKeyInfo. La clave privada solo existe en el KeyGen.
    public const string ProductionPublicKeyBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEypJoCoPWHoTH3FwSHSEVlqUEn2oQqDiNe7lOIVkM3GCYzrX4FqmDebW9TqzRF8RaYGEuAb6ZAJyXjWbB3aLnIQ==";

    public const string Prefix = "CMZ1";
    public const int PlanLifetime = 1;
    public const int PlanWeekly = 2;

    private const byte CurrentVersion = 1;
    private const int PayloadLength = 20;
    private const int KeyIdLength = 8;

    public static bool TryVerify(string? text, DateTimeOffset now, out LegacyKeyPayload payload, out LegacyKeyError error)
    {
        payload = null!;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = LegacyKeyError.Malformed;
            return false;
        }

        var cleaned = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
        var parts = cleaned.Split('.');
        if (parts.Length != 3 || !parts[0].Equals(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            error = LegacyKeyError.Malformed;
            return false;
        }

        if (!Base64Url.TryDecode(parts[1], out var payloadBytes) || payloadBytes.Length != PayloadLength)
        {
            error = LegacyKeyError.Malformed;
            return false;
        }

        if (!Base64Url.TryDecode(parts[2], out var signature))
        {
            error = LegacyKeyError.BadSignature;
            return false;
        }

        if (payloadBytes[0] != CurrentVersion)
        {
            error = LegacyKeyError.UnsupportedVersion;
            return false;
        }

        var plan = payloadBytes[1];
        if (plan is not PlanLifetime and not PlanWeekly)
        {
            error = LegacyKeyError.UnknownPlan;
            return false;
        }

        var duration = BinaryPrimitives.ReadUInt16BigEndian(payloadBytes.AsSpan(18, 2));
        if (duration != (plan == PlanWeekly ? 7 : 0))
        {
            error = LegacyKeyError.InvalidDuration;
            return false;
        }

        bool signatureValid;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(ProductionPublicKeyBase64), out _);
            signatureValid = key.VerifyData(
                payloadBytes,
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            error = LegacyKeyError.BadSignature;
            return false;
        }

        if (!signatureValid)
        {
            error = LegacyKeyError.BadSignature;
            return false;
        }

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt64BigEndian(payloadBytes.AsSpan(10, 8)));
        if (issuedAt > now.AddMinutes(10))
        {
            error = LegacyKeyError.IssuedInFuture;
            return false;
        }

        payload = new LegacyKeyPayload(
            payloadBytes[0],
            plan,
            Convert.ToHexString(payloadBytes.AsSpan(2, KeyIdLength)),
            issuedAt,
            duration);
        error = LegacyKeyError.None;
        return true;
    }

    internal static class Base64Url
    {
        private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

        public static bool TryDecode(string value, out byte[] bytes)
        {
            bytes = [];
            if (string.IsNullOrWhiteSpace(value) || value.Length % 4 == 1) return false;
            foreach (var c in value)
            {
                if (!Alphabet.Contains(c)) return false;
            }

            var leftover = (value.Length * 6) % 8;
            if (leftover != 0 && (Alphabet.IndexOf(value[^1]) & ((1 << leftover) - 1)) != 0) return false;

            var normalized = value.Replace('-', '+').Replace('_', '/');
            normalized += new string('=', (4 - normalized.Length % 4) % 4);
            try
            {
                bytes = Convert.FromBase64String(normalized);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}

public sealed record LegacyImportItem(string? Code, string? Plan, string? KeyId, DateTimeOffset? ExpiresUtc, string? Note);

public sealed record LicenseView(
    string Id,
    string KeyMasked,
    string Plan,
    int? DurationDays,
    string? ExpiresUtc,
    int MaxDevices,
    string Status,
    string IssuedUtc,
    string? IssuedBy,
    string? Note,
    string? LegacyKeyId,
    int BindingRev,
    int ActiveDevices,
    string? UserId,
    string? UserName,
    string? DeviceId,
    bool Expired);

public sealed record IssuedKey(string Key, LicenseView License);
