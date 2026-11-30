using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimonFleet.Core.Auth;

/// <summary>
/// Implementación manual de JWT (RFC 7519) firmado con HS256 (RFC 7515).
/// No usa ninguna librería de JWT: solo primitivas de la BCL
/// (<see cref="HMACSHA256"/>, <see cref="Base64Url"/> y <see cref="JsonDocument"/>).
/// </summary>
/// <remarks>
/// Un token es <c>base64url(header).base64url(payload).base64url(firma)</c>, donde
/// <c>firma = HMAC-SHA256(secreto, "header.payload")</c>.
/// </remarks>
public sealed class JwtService
{
    private const string Algorithm = "HS256";
    private const string TokenType = "JWT";
    private const int MinSecretBytes = 32;
    private const int MaxTokenLength = 4096;

    private static readonly string EncodedHeader =
        Base64Url.EncodeToString("""{"alg":"HS256","typ":"JWT"}"""u8);

    private readonly byte[] _key;
    private readonly JwtOptions _options;
    private readonly TimeProvider _time;

    public JwtService(JwtOptions options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _key = Encoding.UTF8.GetBytes(options.Secret ?? string.Empty);
        if (_key.Length < MinSecretBytes)
        {
            throw new ArgumentException(
                $"El secreto JWT debe tener al menos {MinSecretBytes} bytes para HS256.", nameof(options));
        }

        if (options.Lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentException("La vigencia del token debe ser positiva.", nameof(options));
        }

        _options = options;
        _time = timeProvider;
    }

    /// <summary>Emite un token firmado para el usuario indicado.</summary>
    public IssuedToken CreateToken(string subject, string email, string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        if (!Roles.IsValid(role))
        {
            throw new ArgumentException($"Rol desconocido: '{role}'.", nameof(role));
        }

        // Los claims de tiempo de JWT van en segundos Unix, así que se trunca a segundos.
        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(_time.GetUtcNow().ToUnixTimeSeconds());
        var expiresAt = issuedAt + _options.Lifetime;

        var payload = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(payload))
        {
            json.WriteStartObject();
            json.WriteString("sub", subject);
            json.WriteString("email", email);
            json.WriteString("role", role);
            json.WriteString("iss", _options.Issuer);
            json.WriteString("aud", _options.Audience);
            json.WriteNumber("iat", issuedAt.ToUnixTimeSeconds());
            json.WriteNumber("nbf", issuedAt.ToUnixTimeSeconds());
            json.WriteNumber("exp", expiresAt.ToUnixTimeSeconds());
            json.WriteEndObject();
        }

        var signingInput = $"{EncodedHeader}.{Base64Url.EncodeToString(payload.WrittenSpan)}";
        var signature = Base64Url.EncodeToString(Sign(signingInput));

        return new IssuedToken($"{signingInput}.{signature}", expiresAt);
    }

    /// <summary>
    /// Valida formato, algoritmo, firma y claims. Nunca lanza excepciones ante un token
    /// inválido: siempre devuelve el motivo del rechazo.
    /// </summary>
    public JwtValidationResult Validate(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
        {
            return JwtValidationResult.Failure(JwtError.Malformed);
        }

        // 1. Estructura: exactamente tres segmentos no vacíos separados por puntos.
        var segments = token.Split('.');
        if (segments.Length != 3
            || !TryDecode(segments[0], out var headerBytes)
            || !TryDecode(segments[1], out var payloadBytes)
            || !TryDecode(segments[2], out var signature))
        {
            return JwtValidationResult.Failure(JwtError.Malformed);
        }

        // 2. Cabecera: solo se acepta HS256. Esto bloquea "alg":"none" y la confusión de algoritmos.
        var headerError = ValidateHeader(headerBytes);
        if (headerError != JwtError.None)
        {
            return JwtValidationResult.Failure(headerError);
        }

        // 3. Firma: se recalcula y se compara en tiempo constante (evita ataques de temporización).
        var expectedSignature = Sign($"{segments[0]}.{segments[1]}");
        if (!CryptographicOperations.FixedTimeEquals(expectedSignature, signature))
        {
            return JwtValidationResult.Failure(JwtError.InvalidSignature);
        }

        // 4. Claims: solo se leen después de comprobar que el contenido es auténtico.
        return ValidateClaims(payloadBytes);
    }

    private byte[] Sign(string signingInput) =>
        HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(signingInput));

    private static JwtError ValidateHeader(byte[] headerBytes)
    {
        try
        {
            using var header = JsonDocument.Parse(headerBytes);
            var root = header.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !TryGetString(root, "alg", out var algorithm))
            {
                return JwtError.Malformed;
            }

            if (!string.Equals(algorithm, Algorithm, StringComparison.Ordinal))
            {
                return JwtError.UnsupportedAlgorithm;
            }

            // "typ" es opcional en el RFC, pero si viene debe ser JWT.
            if (root.TryGetProperty("typ", out var type)
                && !(type.ValueKind == JsonValueKind.String
                     && string.Equals(type.GetString(), TokenType, StringComparison.OrdinalIgnoreCase)))
            {
                return JwtError.Malformed;
            }

            return JwtError.None;
        }
        catch (JsonException)
        {
            return JwtError.Malformed;
        }
    }

    private JwtValidationResult ValidateClaims(byte[] payloadBytes)
    {
        JsonDocument payload;
        try
        {
            payload = JsonDocument.Parse(payloadBytes);
        }
        catch (JsonException)
        {
            return JwtValidationResult.Failure(JwtError.Malformed);
        }

        using (payload)
        {
            var root = payload.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGetString(root, "sub", out var subject)
                || !TryGetString(root, "email", out var email)
                || !TryGetString(root, "role", out var role)
                || !Roles.IsValid(role)
                || !TryGetUnixTime(root, "exp", out var expiresAt))
            {
                return JwtValidationResult.Failure(JwtError.InvalidClaims);
            }

            if (!TryGetString(root, "iss", out var issuer)
                || !string.Equals(issuer, _options.Issuer, StringComparison.Ordinal))
            {
                return JwtValidationResult.Failure(JwtError.InvalidIssuer);
            }

            if (!TryGetString(root, "aud", out var audience)
                || !string.Equals(audience, _options.Audience, StringComparison.Ordinal))
            {
                return JwtValidationResult.Failure(JwtError.InvalidAudience);
            }

            var now = _time.GetUtcNow();

            if (root.TryGetProperty("nbf", out _))
            {
                if (!TryGetUnixTime(root, "nbf", out var notBefore))
                {
                    return JwtValidationResult.Failure(JwtError.InvalidClaims);
                }

                if (now + _options.ClockSkew < notBefore)
                {
                    return JwtValidationResult.Failure(JwtError.NotYetValid);
                }
            }

            if (now >= expiresAt + _options.ClockSkew)
            {
                return JwtValidationResult.Failure(JwtError.Expired);
            }

            var issuedAt = TryGetUnixTime(root, "iat", out var iat) ? iat : expiresAt - _options.Lifetime;
            return JwtValidationResult.Success(new JwtClaims(subject, email, role, issuedAt, expiresAt));
        }
    }

    /// <summary>Decodifica un segmento base64url estricto (sin relleno ni espacios).</summary>
    private static bool TryDecode(string segment, out byte[] bytes)
    {
        bytes = [];
        if (segment.Length == 0 || segment.AsSpan().ContainsAnyExcept(Base64UrlAlphabet))
        {
            return false;
        }

        try
        {
            bytes = Base64Url.DecodeFromChars(segment);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static readonly SearchValues<char> Base64UrlAlphabet =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    private static bool TryGetString(JsonElement root, string name, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString() ?? string.Empty;
        return value.Length > 0;
    }

    private static bool TryGetUnixTime(JsonElement root, string name, out DateTimeOffset value)
    {
        value = default;
        if (!root.TryGetProperty(name, out var element)
            || element.ValueKind != JsonValueKind.Number
            || !element.TryGetInt64(out var seconds)
            || seconds < 0
            || seconds > MaxUnixSeconds)
        {
            return false;
        }

        value = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return true;
    }

    // 9999-12-31T23:59:59Z: límite de DateTimeOffset.FromUnixTimeSeconds.
    private const long MaxUnixSeconds = 253_402_300_799;
}
