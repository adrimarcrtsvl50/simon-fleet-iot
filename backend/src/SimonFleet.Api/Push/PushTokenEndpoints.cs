using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Auth;
using SimonFleet.Api.Data;
using SimonFleet.Api.Data.Entities;

namespace SimonFleet.Api.Push;

/// <summary>Token de notificaciones del teléfono.</summary>
/// <param name="Token">Token de Expo, con la forma <c>ExponentPushToken[...]</c>.</param>
public sealed record PushTokenRequest(string Token);

public static partial class PushTokenEndpoints
{
    public static IEndpointRouteBuilder MapPushTokenEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/push-tokens").WithTags("Notificaciones push").RequireAuthorization();

        group.MapPost("/", RegisterAsync)
            .RequireExistingUser()
            .WithSummary("Registra el token Expo del dispositivo móvil del usuario.");

        group.MapPost("/unregister", UnregisterAsync)
            .WithSummary("Elimina el token (al cerrar sesión en el móvil).");

        return app;
    }

    private static async Task<Results<NoContent, ValidationProblem>> RegisterAsync(
        PushTokenRequest request,
        ClaimsPrincipal user,
        FleetDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!ExpoTokenPattern().IsMatch(request.Token))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["token"] = ["No es un token de Expo válido."],
            });
        }

        // Un dispositivo pertenece al último usuario que inició sesión en él.
        var userId = user.GetUserId();
        var existing = await db.PushTokens.SingleOrDefaultAsync(t => t.Token == request.Token, cancellationToken);
        if (existing is null)
        {
            db.PushTokens.Add(new PushToken
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                Token = request.Token,
                CreatedAt = time.GetUtcNow(),
            });
        }
        else
        {
            existing.UserId = userId;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> UnregisterAsync(
        PushTokenRequest request, ClaimsPrincipal user, FleetDbContext db, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        await db.PushTokens
            .Where(t => t.Token == request.Token && t.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        return TypedResults.NoContent();
    }

    [GeneratedRegex(@"^Expo(nent)?PushToken\[[A-Za-z0-9_-]{10,150}\]$")]
    private static partial Regex ExpoTokenPattern();
}
