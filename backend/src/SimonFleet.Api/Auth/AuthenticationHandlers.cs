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
    /// <summary>Usuarios (web y móvil): token JWT validado manualmente.</summary>
    public const string Jwt = "ManualJwt";

    /// <summary>Dispositivos IoT: clave compartida en la cabecera <c>X-Device-Key</c>.</summary>
    public const string DeviceKey = "DeviceKey";
}

public static class Policies
{
    public const string AdminOnly = "AdminOnly";
    public const string Device = "Device";
}

/// <summary>
/// Conecta la validación manual de JWT (<see cref="JwtService"/>) con el pipeline de autenticación de
/// ASP.NET Core. No se usa el paquete JwtBearer: este handler solo extrae el token de la cabecera
/// <c>Authorization: Bearer</c> y traduce los claims validados a un <see cref="ClaimsPrincipal"/>,
/// para poder aplicar después las políticas de autorización estándar.
/// </summary>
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
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var result = jwt.Validate(header[BearerPrefix.Length..].Trim());
        if (!result.IsValid)
        {
            return Task.FromResult(AuthenticateResult.Fail($"Token rechazado: {result.Error}."));
        }

        var principal = CreatePrincipal(result.Claims!);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }

    private static ClaimsPrincipal CreatePrincipal(JwtClaims claims)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, claims.Subject),
                new Claim(ClaimTypes.Email, claims.Email),
                new Claim(ClaimTypes.Role, claims.Role),
            ],
            AuthSchemes.Jwt,
            ClaimTypes.Email,
            ClaimTypes.Role);

        return new ClaimsPrincipal(identity);
    }
}

/// <summary>Autentica a los dispositivos IoT que envían telemetría.</summary>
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
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        // Comparación en tiempo constante para no filtrar la clave por diferencias de tiempo.
        var matches = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided),
            Encoding.UTF8.GetBytes(ingest.Value.DeviceKey));
        if (!matches)
        {
            return Task.FromResult(AuthenticateResult.Fail("Clave de dispositivo inválida."));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "device")], AuthSchemes.DeviceKey);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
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
