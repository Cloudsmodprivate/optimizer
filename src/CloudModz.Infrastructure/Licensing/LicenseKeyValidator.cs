namespace CloudModz.Infrastructure.Licensing;

/// <summary>Valida keys con la clave pública incrustada en la aplicación.</summary>
public sealed class LicenseKeyValidator
{
    // Clave pública ECDSA P-256 (SubjectPublicKeyInfo, base64).
    // La clave privada correspondiente nunca se distribuye con la aplicación.
    public const string ProductionPublicKeyBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEypJoCoPWHoTH3FwSHSEVlqUEn2oQqDiNe7lOIVkM3GCYzrX4FqmDebW9TqzRF8RaYGEuAb6ZAJyXjWbB3aLnIQ==";

    private readonly byte[] _publicKey;

    public LicenseKeyValidator(byte[] subjectPublicKeyInfo)
    {
        ArgumentNullException.ThrowIfNull(subjectPublicKeyInfo);
        if (subjectPublicKeyInfo.Length == 0)
            throw new ArgumentException("La clave pública no puede estar vacía.", nameof(subjectPublicKeyInfo));

        _publicKey = subjectPublicKeyInfo.ToArray();
    }

    public static LicenseKeyValidator Production { get; } =
        new(Convert.FromBase64String(ProductionPublicKeyBase64));

    /// <summary>Clave pública de producción en crudo, para validar sin construir el validador.</summary>
    public static byte[] ProductionPublicKeyBytes => Convert.FromBase64String(ProductionPublicKeyBase64);

    public bool TryValidate(string? text, out LicenseKeyPayload payload, out string error) =>
        LicenseKeyCodec.TryValidate(text, _publicKey, DateTimeOffset.UtcNow, out payload, out error);
}
