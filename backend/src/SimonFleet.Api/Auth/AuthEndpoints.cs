using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Data;
using SimonFleet.Core.Auth;

namespace SimonFleet.Api.Auth;

/// <summary>Credenciales para obtener un token.</summary>
/// <param name="Email">Correo del usuario. No distingue mayúsculas.</param>
/// <param name="Password">Contraseña en texto. No se guarda: se compara con el hash PBKDF2.</param>
public sealed record LoginRequest(string Email, string Password);

/// <summary>Usuario autenticado.</summary>
/// <param name="Id">Identificador estable del usuario.</param>
/// <param name="Email">Correo con el que inició sesión.</param>
/// <param name="Role">Rol: <c>admin</c> o <c>user</c> (el operador).</param>
public sealed record UserDto(Guid Id, string Email, string Role);

/// <summary>Token emitido tras un inicio de sesión válido.</summary>
/// <param name="AccessToken">JWT firmado con HS256. Se envía como <c>Authorization: Bearer</c>.</param>
/// <param name="ExpiresAt">Momento UTC en el que el token deja de ser válido.</param>
/// <param name="User">Usuario al que pertenece el token.</param>
public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, UserDto User);

public static class AuthEndpoints
{
    public const string LoginRateLimitPolicy = "login";

    // Hash de relleno: si el usuario no existe se verifica contra él para que la respuesta tarde
    // lo mismo que con un usuario real y no se pueda deducir qué correos están registrados.
    private static readonly Lazy<string> DummyHash = new(() => PasswordHasher.Hash(Guid.NewGuid().ToString()));

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Autenticación");

        group.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(LoginRateLimitPolicy)
            .WithSummary("Valida credenciales y emite un JWT firmado con HS256.");

        group.MapGet("/me", GetCurrentUser)
            .RequireAuthorization()
            .WithSummary("Devuelve el usuario del token presentado.");

        return app;
    }

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> LoginAsync(
        LoginRequest request, FleetDbContext db, JwtService jwt, CancellationToken cancellationToken)
    {
        var email = DatabaseInitializer.NormalizeEmail(request.Email);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email, cancellationToken);

        var passwordMatches = PasswordHasher.Verify(request.Password, user?.PasswordHash ?? DummyHash.Value);
        if (user is null || !passwordMatches)
        {
            // Mensaje genérico: no se revela si falló el correo o la contraseña.
            return TypedResults.Problem(
                title: "Credenciales inválidas.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var issued = jwt.CreateToken(user.Id.ToString(), user.Email, user.Role);
        return TypedResults.Ok(new LoginResponse(
            issued.Token, issued.ExpiresAt, new UserDto(user.Id, user.Email, user.Role)));
    }

    private static Ok<UserDto> GetCurrentUser(ClaimsPrincipal user) =>
        TypedResults.Ok(new UserDto(
            user.GetUserId(),
            user.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            user.FindFirstValue(ClaimTypes.Role) ?? string.Empty));
}
