using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Data;

namespace SimonFleet.Api.Auth;

public static class ExistingUserFilter
{
    /// <summary>
    /// Un JWT sigue siendo válido hasta que expira aunque su usuario ya no exista (se eliminó, o se
    /// restauró la base de datos). Para las lecturas se acepta ese margen, que es el precio de no
    /// consultar la base de datos en cada petición. Para las operaciones que quedan ligadas al usuario
    /// se comprueba que siga existiendo y, si no, se responde 401 para que el cliente vuelva a
    /// iniciar sesión, en lugar de fallar con un error de integridad.
    /// </summary>
    public static RouteHandlerBuilder RequireExistingUser(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            {
                return TypedResults.Unauthorized();
            }

            var db = http.RequestServices.GetRequiredService<FleetDbContext>();
            var exists = await db.Users.AnyAsync(user => user.Id == userId, http.RequestAborted);

            return exists ? await next(context) : TypedResults.Unauthorized();
        });
}
