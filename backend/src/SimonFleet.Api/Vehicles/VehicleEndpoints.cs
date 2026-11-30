using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Auth;
using SimonFleet.Api.Data;

namespace SimonFleet.Api.Vehicles;

public static class VehicleEndpoints
{
    private static readonly TimeSpan DefaultRange = TimeSpan.FromHours(1);
    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(7);
    private const int DefaultMaxPoints = 300;
    private const int MaxPointsLimit = 2_000;

    public static IEndpointRouteBuilder MapVehicleEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/vehicles").WithTags("Vehículos").RequireAuthorization();

        group.MapGet("/", ListAsync)
            .WithSummary("Flota con el último estado conocido de cada vehículo.");

        group.MapGet("/{id:guid}/telemetry", GetHistoryAsync)
            .WithSummary("Histórico de un vehículo para los gráficos, agregado por intervalos.");

        return app;
    }

    private static async Task<Ok<List<VehicleDto>>> ListAsync(
        ClaimsPrincipal user, FleetDbContext db, CancellationToken cancellationToken)
    {
        var vehicles = await db.Vehicles
            .AsNoTracking()
            .Include(v => v.State)
            .OrderBy(v => v.Name)
            .ToListAsync(cancellationToken);

        var isAdmin = user.IsAdmin();
        return TypedResults.Ok(vehicles.Select(vehicle => VehicleMapper.ToDto(vehicle, isAdmin)).ToList());
    }

    private static async Task<Results<Ok<List<ReadingDto>>, NotFound, ValidationProblem>> GetHistoryAsync(
        [Description("Identificador del vehículo.")] Guid id,
        [Description("Inicio del rango, en UTC. Por defecto, una hora antes de 'to'.")] DateTimeOffset? from,
        [Description("Fin del rango, en UTC. Por defecto, la hora actual.")] DateTimeOffset? to,
        [Description("Cantidad máxima de puntos. Entre 1 y 2000; por defecto, 300.")] int? maxPoints,
        FleetDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var rangeEnd = (to ?? time.GetUtcNow()).ToUniversalTime();
        var rangeStart = (from ?? rangeEnd - DefaultRange).ToUniversalTime();
        var points = maxPoints ?? DefaultMaxPoints;

        var errors = new Dictionary<string, string[]>();
        if (rangeStart >= rangeEnd)
        {
            errors["from"] = ["Debe ser anterior a 'to'."];
        }
        else if (rangeEnd - rangeStart > MaxRange)
        {
            errors["from"] = [$"El rango máximo es de {MaxRange.TotalDays:0} días."];
        }

        if (points is < 1 or > MaxPointsLimit)
        {
            errors["maxPoints"] = [$"Debe estar entre 1 y {MaxPointsLimit}."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (!await db.Vehicles.AnyAsync(v => v.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        // Muestreo en la base de datos: se agrupan las lecturas en intervalos de tamaño fijo y se
        // promedian, de modo que un rango de 24 h devuelve como mucho `maxPoints` puntos y no miles.
        var bucketSeconds = Math.Max(1d, Math.Ceiling((rangeEnd - rangeStart).TotalSeconds / points));
        var history = await db.Database
            .SqlQuery<ReadingDto>($"""
                SELECT date_bin(make_interval(secs => {bucketSeconds}), r.recorded_at, {rangeStart}) AS recorded_at,
                       avg(r.latitude) AS latitude,
                       avg(r.longitude) AS longitude,
                       avg(r.speed_kmh) AS speed_kmh,
                       avg(r.fuel_liters) AS fuel_liters,
                       avg(r.temperature_c) AS temperature_c
                FROM telemetry_readings AS r
                WHERE r.vehicle_id = {id} AND r.recorded_at >= {rangeStart} AND r.recorded_at < {rangeEnd}
                GROUP BY 1
                ORDER BY 1
                """)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(history);
    }
}
