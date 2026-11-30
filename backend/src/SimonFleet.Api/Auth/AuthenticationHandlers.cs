using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using SimonFleet.Api.Configuration;
using SimonFleet.Core.Auth;

namespace SimonFleet.Api.Auth;

public static class AuthSchemes
{
    public const string Jwt = "ManualJwt";
    public const string DeviceKey = "DeviceKey";
}

public static class Policies
{
    public const string AdminOnly = "AdminOnly";
    public const string Device = "Device";
}

/// <summary>Lee Authorization: Bearer, valida el JWT con <see cref="JwtService"/> y crea el usuario. No usa el paquete JwtBearer.</summary>
public sealed class ManualJwtAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    JwtService jwt)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string BearerPrefix = "Bearer ";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        var result = jwt.Validate(header[BearerPrefix.Length..].Trim());
        if (!result.IsValid)
            return Task.FromResult(AuthenticateResult.Fail($"Token rechazado: {result.Error}."));

        var ticket = new AuthenticationTicket(CreatePrincipal(result.Claims!), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }

    private static ClaimsPrincipal CreatePrincipal(JwtClaims claims) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, claims.Subject),
            new Claim(ClaimTypes.Email, claims.Email),
            new Claim(ClaimTypes.Role, claims.Role),
        ],
        AuthSchemes.Jwt,
        ClaimTypes.Email,
        ClaimTypes.Role));
}

/// <summary>Autentica dispositivos IoT por la cabecera X-Device-Key.</summary>
public sealed class DeviceKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<IngestSettings> ingest)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string HeaderName = "X-Device-Key";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var provided = Request.Headers[HeaderName].ToString();
        if (provided.Length == 0)
            return Task.FromResult(AuthenticateResult.NoResult());

        // Tiempo constante: no se puede deducir la clave midiendo cuánto tarda la comparación.
        var matches = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided),
            Encoding.UTF8.GetBytes(ingest.Value.DeviceKey));
        if (!matches)
            return Task.FromResult(AuthenticateResult.Fail("Clave de dispositivo inválida."));

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "device")], AuthSchemes.DeviceKey);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}

public static class ClaimsPrincipalExtensions
{
    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole(Roles.Admin);

    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : throw new InvalidOperationException("El token no contiene un identificador de usuario válido.");
}
