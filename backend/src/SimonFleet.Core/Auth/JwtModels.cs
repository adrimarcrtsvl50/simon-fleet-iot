namespace SimonFleet.Core.Auth;

/// <summary>Parámetros de emisión y validación de tokens.</summary>
public sealed record JwtOptions
{
    /// <summary>Clave simétrica HS256. Debe tener al menos 32 bytes (256 bits).</summary>
    public required string Secret { get; init; }

    public string Issuer { get; init; } = "simon-fleet";

    public string Audience { get; init; } = "simon-fleet-clients";

    public TimeSpan Lifetime { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Tolerancia ante relojes desincronizados al validar <c>exp</c> y <c>nbf</c>.</summary>
    public TimeSpan ClockSkew { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>Claims de un token ya validado.</summary>
public sealed record JwtClaims(
    string Subject,
    string Email,
    string Role,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt);

/// <summary>Token recién emitido junto con su fecha de expiración.</summary>
public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Motivo por el que un token fue rechazado.</summary>
public enum JwtError
{
    None,
    Malformed,
    UnsupportedAlgorithm,
    InvalidSignature,
    InvalidClaims,
    InvalidIssuer,
    InvalidAudience,
    NotYetValid,
    Expired,
}

/// <summary>Resultado de validar un token: claims si es válido, o el motivo del rechazo.</summary>
public readonly record struct JwtValidationResult(JwtClaims? Claims, JwtError Error)
{
    public bool IsValid => Error == JwtError.None && Claims is not null;

    public static JwtValidationResult Success(JwtClaims claims) => new(claims, JwtError.None);

    public static JwtValidationResult Failure(JwtError error) => new(null, error);
}
