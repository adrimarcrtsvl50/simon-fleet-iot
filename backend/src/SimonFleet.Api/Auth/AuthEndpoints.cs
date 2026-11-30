using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Data;
using SimonFleet.Core.Auth;

namespace SimonFleet.Api.Auth;

public sealed record LoginRequest(string Email, string Password);
public sealed record UserDto(Guid Id, string Email, string Role);
public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, UserDto User);

public static class AuthEndpoints
{
    public const string LoginRateLimitPolicy = "login";

    // Si el correo no existe se verifica contra este hash, para que la respuesta tarde lo mismo.
    private static readonly Lazy<string> DummyHash = new(() => PasswordHasher.Hash(Guid.NewGuid().ToString()));

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Autenticación");
        group.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(LoginRateLimitPolicy)
            .WithSummary("Valida credenciales y emite un JWT firmado con HS256.");
        group.MapGet("/me", GetCurrentUser).RequireAuthorization()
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
            return TypedResults.Problem(title: "Credenciales inválidas.", statusCode: StatusCodes.Status401Unauthorized);

        var issued = jwt.CreateToken(user.Id.ToString(), user.Email, user.Role);
        return TypedResults.Ok(new LoginResponse(issued.Token, issued.ExpiresAt, new UserDto(user.Id, user.Email, user.Role)));
    }

    private static Ok<UserDto> GetCurrentUser(ClaimsPrincipal user) => TypedResults.Ok(new UserDto(
        user.GetUserId(),
        user.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
        user.FindFirstValue(ClaimTypes.Role) ?? string.Empty));
}
