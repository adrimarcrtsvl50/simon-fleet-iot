using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Auth;
using SimonFleet.Api.Data;
using SimonFleet.Api.Data.Entities;
using SimonFleet.Api.Realtime;
using SimonFleet.Core.Fuel;

namespace SimonFleet.Api.Alerts;

/// <summary>Alerta predictiva de combustible bajo. Solo la recibe un administrador.</summary>
/// <param name="Id">Identificador de la alerta. Se usa para reconocerla.</param>
/// <param name="VehicleId">Vehículo al que pertenece.</param>
/// <param name="VehicleName">Nombre del vehículo en el momento de consultar.</param>
/// <param name="Plate">Placa del vehículo.</param>
/// <param name="DeviceId">Identificador del dispositivo, sin enmascarar.</param>
/// <param name="Type">Tipo de alerta. Hoy solo existe combustible bajo previsto.</param>
/// <param name="Severity"><c>warning</c> por debajo de una hora de autonomía, o <c>critical</c> por debajo de 30 minutos.</param>
/// <param name="Message">Texto listo para mostrar.</param>
/// <param name="AutonomyHours">Horas de autonomía estimadas al crear o actualizar la alerta.</param>
/// <param name="FuelLiters">Litros restantes en ese momento.</param>
/// <param name="CreatedAt">Momento en que se abrió la alerta.</param>
/// <param name="UpdatedAt">Último cambio: apertura, escalada, reconocimiento o cierre.</param>
/// <param name="AcknowledgedAt">Momento en que un administrador la marcó como vista. Nulo si nadie la ha reconocido.</param>
/// <param name="ResolvedAt">Momento en que se cerró, al recargar o al superar 1,2 horas de autonomía. Nulo mientras sigue activa.</param>
public sealed record AlertDto(
    Guid Id,
    Guid VehicleId,
    string VehicleName,
    string Plate,
    string DeviceId,
    AlertType Type,
    AlertSeverity Severity,
    string Message,
    double? AutonomyHours,
    double? FuelLiters,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? ResolvedAt);

public static class AlertMapper
{
    /// <summary>Las alertas solo llegan a administradores, por eso el ID de dispositivo va sin enmascarar.</summary>
    public static AlertDto ToDto(Alert alert, Vehicle vehicle) => new(
        alert.Id, vehicle.Id, vehicle.Name, vehicle.Plate, vehicle.DeviceId,
        alert.Type, alert.Severity, alert.Message, alert.AutonomyHours, alert.FuelLiters,
        alert.CreatedAt, alert.UpdatedAt, alert.AcknowledgedAt, alert.ResolvedAt);
}

public static class AlertEndpoints
{
    private const int MaxResults = 200;

    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        // El grupo entero exige rol admin: un usuario normal recibe 403 aunque conozca la URL.
        var group = app.MapGroup("/api/alerts").WithTags("Alertas").RequireAuthorization(Policies.AdminOnly);

        group.MapGet("/", ListAsync)
            .WithSummary("Alertas predictivas más recientes. Con 'activeOnly=true', solo las no resueltas.");

        group.MapPost("/{id:guid}/ack", AcknowledgeAsync)
            .RequireExistingUser()
            .WithSummary("Marca una alerta como reconocida. Es idempotente.");

        return app;
    }

    /// <summary>
    /// Devuelve una instantánea, no un incremento: el cliente la usa para reconciliar su caché y
    /// eliminar lo que el servidor ya no tiene. Los cambios posteriores le llegan por WebSocket.
    /// </summary>
    private static async Task<Ok<List<AlertDto>>> ListAsync(
        [Description("Si es true, solo devuelve alertas que aún no se han cerrado.")] bool? activeOnly,
        FleetDbContext db,
        CancellationToken cancellationToken)
    {
        var query = db.Alerts.AsNoTracking().Include(a => a.Vehicle).AsQueryable();

        if (activeOnly == true)
        {
            query = query.Where(a => a.ResolvedAt == null);
        }

        var alerts = await query
            .OrderByDescending(a => a.UpdatedAt)
            .Take(MaxResults)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(alerts.Select(alert => AlertMapper.ToDto(alert, alert.Vehicle!)).ToList());
    }

    private static async Task<Results<Ok<AlertDto>, NotFound>> AcknowledgeAsync(
        Guid id,
        ClaimsPrincipal user,
        FleetDbContext db,
        IRealtimePublisher realtime,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var alert = await db.Alerts.Include(a => a.Vehicle).SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (alert is null)
        {
            return TypedResults.NotFound();
        }

        // Idempotente: repetir el reconocimiento (p. ej. al reenviar la cola offline) no cambia nada.
        if (alert.AcknowledgedAt is null)
        {
            var now = time.GetUtcNow();
            alert.AcknowledgedAt = now;
            alert.AcknowledgedByUserId = user.GetUserId();
            alert.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            realtime.PublishAlert(alert, alert.Vehicle!);
        }

        return TypedResults.Ok(AlertMapper.ToDto(alert, alert.Vehicle!));
    }
}
