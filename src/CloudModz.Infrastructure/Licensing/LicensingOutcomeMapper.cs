using CloudModz.Licensing;

namespace CloudModz.Infrastructure.Licensing;

public static class LicensingOutcomeMapper
{
    public static AuthOutcome ResolveOutcome(string? code, bool credentials, bool hasSession)
    {
        var effective = (code ?? string.Empty).Trim().ToUpperInvariant();

        if (hasSession && (effective.Length == 0 || effective == "VERSION_BLOCKED")) return AuthOutcome.Success;

        return effective switch
        {
            LicenseApiResult<object>.Unreachable => AuthOutcome.ServerUnavailable,
            "invalid_response" => AuthOutcome.ServerRejected,
            "KEY_DUPLICATE" or "LICENSE_KEY_IN_USE" or "KEY_IN_USE" or "DUPLICATE_KEY" or "KEY_ALREADY_LINKED" => AuthOutcome.KeyInUse,
            "KEY_ALREADY_REDEEMED" or "ALREADY_ACTIVATED" => AuthOutcome.KeyAlreadyRedeemed,
            "KEY_REVOKED" or "LICENSE_REVOKED" or "REVOKED" => AuthOutcome.KeyRevoked,
            "KEY_EXPIRED" or "LICENSE_EXPIRED" or "EXPIRED" => AuthOutcome.Expired,
            "KEY_BOUND_TO_USER" or "LICENSE_BOUND_TO_ANOTHER_USER" or "BOUND_TO_OTHER_USER" or "OTHER_USER" => AuthOutcome.KeyBoundToAnotherUser,
            "KEY_NOT_FOUND" or "LICENSE_NOT_FOUND" or "UNKNOWN_KEY" => AuthOutcome.KeyNotFound,
            "EMERGENCY_STOP" or "MAINTENANCE" or "MODULE_DISABLED" or "USER_SUSPENDED" or "USER_BLOCKED"
                or "ACCOUNT_LOCKED" or "DEVICE_BLOCKED" or "DEVICE_MISMATCH" or "SESSION_INVALID" => AuthOutcome.ServerRejected,
            "USER_EXISTS" or "USERNAME_TAKEN" or "DUPLICATE_USER" or "USER_ALREADY_EXISTS" or "INVALID_INPUT" => AuthOutcome.InvalidInput,
            // Esta respuesta no nace de un intento con contraseña (alta o activación): no se informa de credenciales.
            "INVALID_CREDENTIALS" or "INVALID_PASSWORD" or "WRONG_PASSWORD" or "UNAUTHORIZED" => credentials
                ? AuthOutcome.InvalidCredentials
                : AuthOutcome.ServerRejected,
            _ => credentials ? AuthOutcome.InvalidCredentials : AuthOutcome.ServerRejected
        };
    }

    public static AuthOutcome FromActivation(ActivationFailure failure) => failure switch
    {
        ActivationFailure.None => AuthOutcome.Success,
        ActivationFailure.Duplicate => AuthOutcome.KeyInUse,
        ActivationFailure.AlreadyRedeemed => AuthOutcome.KeyAlreadyRedeemed,
        ActivationFailure.Revoked => AuthOutcome.KeyRevoked,
        ActivationFailure.Expired => AuthOutcome.Expired,
        ActivationFailure.BoundToAnotherUser => AuthOutcome.KeyBoundToAnotherUser,
        ActivationFailure.NotFound => AuthOutcome.KeyNotFound,
        _ => AuthOutcome.ServerRejected
    };

    public static AuthOutcome FromValidation(ValidationOutcome outcome) => outcome switch
    {
        ValidationOutcome.Valid => AuthOutcome.Success,
        ValidationOutcome.Revoked => AuthOutcome.KeyRevoked,
        ValidationOutcome.Expired => AuthOutcome.Expired,
        ValidationOutcome.Unreachable => AuthOutcome.ServerUnavailable,
        _ => AuthOutcome.ServerRejected
    };
}
