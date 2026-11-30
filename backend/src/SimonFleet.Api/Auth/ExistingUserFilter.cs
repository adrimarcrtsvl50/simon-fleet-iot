using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Data;

namespace SimonFleet.Api.Auth;

public static class ExistingUserFilter
{
    /// <summary>El JWT vale hasta que expira. En una escritura, si el usuario ya no existe, se responde 401.</summary>
    public static RouteHandlerBuilder RequireExistingUser(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return TypedResults.Unauthorized();

            var db = http.RequestServices.GetRequiredService<FleetDbContext>();
            var exists = await db.Users.AnyAsync(user => user.Id == userId, http.RequestAborted);
            return exists ? await next(context) : TypedResults.Unauthorized();
        });
}
