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

/// <summary>Alerta predictiva de combustible bajo. Solo la recibe un administrador. Los campos se describen en la documentación de la API.</summary>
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

    /// <summary>Instantánea para reconciliar la caché. Lo que cambie después llega por WebSocket.</summary>
    private static async Task<Ok<List<AlertDto>>> ListAsync(
        [Description("Si es true, solo devuelve alertas que aún no se han cerrado.")] bool? activeOnly,
        FleetDbContext db,
        CancellationToken cancellationToken)
    {
        var alerts = await db.Alerts.AsNoTracking()
            .Include(a => a.Vehicle)
            .Where(a => activeOnly != true || a.ResolvedAt == null)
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
