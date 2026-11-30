using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Data;
using SimonFleet.Api.Data.Entities;
using SimonFleet.Api.Push;
using SimonFleet.Api.Realtime;
using SimonFleet.Core.Fuel;
using SimonFleet.Core.Telemetry;

namespace SimonFleet.Api.Telemetry;

/// <summary>Lectura que no se guardó.</summary>
/// <param name="Index">Posición de la lectura dentro del lote, empezando en 0.</param>
/// <param name="DeviceId">Identificador de dispositivo que traía la lectura.</param>
/// <param name="Reason">Por qué se rechazó: validación o dispositivo desconocido.</param>
public sealed record RejectedReading(int Index, string DeviceId, string Reason);

/// <param name="Accepted">Lecturas nuevas guardadas.</param>
/// <param name="Duplicates">Lecturas que ya existían (reintentos) y se ignoraron.</param>
/// <param name="Rejected">Lecturas inválidas o de dispositivos desconocidos, con su posición en el lote.</param>
public sealed record IngestResult(int Accepted, int Duplicates, IReadOnlyList<RejectedReading> Rejected);

/// <summary>
/// Caso de uso central del backend: guarda lecturas, recalcula el estado y la predicción de cada
/// vehículo afectado, mantiene sus alertas y avisa a los clientes conectados.
/// </summary>
public sealed class TelemetryIngestionService(
    FleetDbContext db,
    FuelPredictor predictor,
    LowFuelAlertPolicy alertPolicy,
    FuelPredictorOptions fuelOptions,
    IRealtimePublisher realtime,
    IPushNotifier push,
    TimeProvider time,
    ILogger<TelemetryIngestionService> logger)
{
    public async Task<IngestResult> IngestAsync(
        IReadOnlyList<TelemetryInput> readings, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var rejected = new List<RejectedReading>();
        var valid = new List<(int Index, TelemetryInput Reading)>();

        for (var index = 0; index < readings.Count; index++)
        {
            var errors = TelemetryValidator.Validate(readings[index], now);
            if (errors.Count == 0)
            {
                valid.Add((index, readings[index]));
            }
            else
            {
                var reason = string.Join(" ", errors.Select(error => $"{error.Field}: {error.Message}"));
                rejected.Add(new RejectedReading(index, readings[index].DeviceId, reason));
            }
        }

        var byDevice = valid.ToLookup(item => item.Reading.DeviceId);
        var deviceIds = byDevice.Select(group => group.Key).ToArray();

        // El lote completo se guarda en una transacción: lecturas, estado y alertas quedan coherentes.
        // La estrategia de ejecución reintenta el bloque completo ante fallos transitorios de conexión.
        var strategy = db.Database.CreateExecutionStrategy();
        var (inserted, changes, knownDevices) = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var vehicles = await db.Vehicles
                .Include(v => v.State)
                .Where(v => deviceIds.Contains(v.DeviceId))
                .ToDictionaryAsync(v => v.DeviceId, cancellationToken);

            var insertedCount = 0;
            var vehicleChanges = new List<VehicleChange>();
            foreach (var (deviceId, vehicle) in vehicles)
            {
                var deviceReadings = byDevice[deviceId].Select(item => item.Reading).ToList();
                var count = await InsertReadingsAsync(vehicle.Id, deviceReadings, now, cancellationToken);
                insertedCount += count;

                // Si solo había duplicados no cambió nada: no hay que recalcular ni notificar.
                if (count > 0)
                {
                    vehicleChanges.Add(await RefreshVehicleAsync(vehicle, now, cancellationToken));
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (insertedCount, vehicleChanges, vehicles.Keys.ToHashSet());
        });

        var knownCount = 0;
        foreach (var (index, reading) in valid)
        {
            if (knownDevices.Contains(reading.DeviceId))
            {
                knownCount++;
            }
            else
            {
                rejected.Add(new RejectedReading(index, reading.DeviceId, "Dispositivo no registrado."));
            }
        }

        // Las notificaciones salen solo después de confirmar la transacción.
        foreach (var change in changes)
        {
            Notify(change);
        }

        if (rejected.Count > 0)
        {
            logger.LogWarning("Ingesta: {Rejected} de {Total} lecturas rechazadas.", rejected.Count, readings.Count);
        }

        return new IngestResult(inserted, knownCount - inserted, rejected.OrderBy(item => item.Index).ToList());
    }

    /// <summary>
    /// Inserta el lote en una sola sentencia. <c>ON CONFLICT DO NOTHING</c> sobre el índice único
    /// (vehículo, instante) hace que reenviar las mismas lecturas no cree duplicados.
    /// </summary>
    private Task<int> InsertReadingsAsync(
        Guid vehicleId, List<TelemetryInput> readings, DateTimeOffset receivedAt, CancellationToken cancellationToken)
    {
        var recordedAt = readings.Select(r => r.RecordedAt.UtcDateTime).ToArray();
        var latitude = readings.Select(r => r.Latitude).ToArray();
        var longitude = readings.Select(r => r.Longitude).ToArray();
        var speed = readings.Select(r => r.SpeedKmh).ToArray();
        var fuel = readings.Select(r => r.FuelLiters).ToArray();
        var temperature = readings.Select(r => r.TemperatureC).ToArray();

        return db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO telemetry_readings
                (vehicle_id, recorded_at, latitude, longitude, speed_kmh, fuel_liters, temperature_c, received_at)
            SELECT {vehicleId}, t.recorded_at, t.latitude, t.longitude, t.speed_kmh, t.fuel_liters, t.temperature_c, {receivedAt}
            FROM unnest({recordedAt}, {latitude}, {longitude}, {speed}, {fuel}, {temperature})
                AS t(recorded_at, latitude, longitude, speed_kmh, fuel_liters, temperature_c)
            ON CONFLICT (vehicle_id, recorded_at) DO NOTHING
            """, cancellationToken);
    }

    /// <summary>Recalcula último estado, predicción y alerta de un vehículo a partir de lo guardado.</summary>
    private async Task<VehicleChange> RefreshVehicleAsync(
        Vehicle vehicle, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var latest = await db.TelemetryReadings
            .AsNoTracking()
            .Where(r => r.VehicleId == vehicle.Id)
            .OrderByDescending(r => r.RecordedAt)
            .FirstAsync(cancellationToken);

        var windowStart = latest.RecordedAt - fuelOptions.Window;
        var window = await db.TelemetryReadings
            .AsNoTracking()
            .Where(r => r.VehicleId == vehicle.Id && r.RecordedAt >= windowStart)
            .OrderBy(r => r.RecordedAt)
            .Select(r => new { r.RecordedAt, r.FuelLiters })
            .ToListAsync(cancellationToken);

        var prediction = predictor.Predict(
            window.Select(r => new FuelSample(r.RecordedAt, r.FuelLiters)), vehicle.TankCapacityLiters);

        if (vehicle.State is null)
        {
            vehicle.State = new VehicleState { VehicleId = vehicle.Id };
            db.VehicleStates.Add(vehicle.State);
        }

        var state = vehicle.State;
        state.RecordedAt = latest.RecordedAt;
        state.Latitude = latest.Latitude;
        state.Longitude = latest.Longitude;
        state.SpeedKmh = latest.SpeedKmh;
        state.FuelLiters = latest.FuelLiters;
        state.TemperatureC = latest.TemperatureC;
        state.FuelStatus = prediction.Status;
        state.ConsumptionRateLph = prediction.ConsumptionRateLph;
        state.AutonomyHours = prediction.AutonomyHours;
        state.UpdatedAt = now;

        var (alert, isNewRisk) = await ApplyAlertPolicyAsync(vehicle, prediction, now, cancellationToken);
        return new VehicleChange(vehicle, alert, isNewRisk);
    }

    private async Task<(Alert? Changed, bool IsNewRisk)> ApplyAlertPolicyAsync(
        Vehicle vehicle, FuelPrediction prediction, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var active = await db.Alerts.SingleOrDefaultAsync(
            a => a.VehicleId == vehicle.Id && a.Type == AlertType.LowFuelPredicted && a.ResolvedAt == null,
            cancellationToken);

        var decision = alertPolicy.Decide(prediction, active?.Severity);
        switch (decision.Action)
        {
            case AlertAction.Raise:
                var created = new Alert
                {
                    Id = Guid.CreateVersion7(),
                    VehicleId = vehicle.Id,
                    Type = AlertType.LowFuelPredicted,
                    Severity = decision.Severity!.Value,
                    Message = Describe(prediction),
                    AutonomyHours = prediction.AutonomyHours,
                    FuelLiters = prediction.CurrentFuelLiters,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.Alerts.Add(created);
                return (created, true);

            case AlertAction.Escalate:
                active!.Severity = decision.Severity!.Value;
                active.Message = Describe(prediction);
                active.AutonomyHours = prediction.AutonomyHours;
                active.FuelLiters = prediction.CurrentFuelLiters;
                active.UpdatedAt = now;
                return (active, true);

            case AlertAction.Resolve:
                active!.ResolvedAt = now;
                active.UpdatedAt = now;
                return (active, false);

            default:
                return (null, false);
        }
    }

    private void Notify(VehicleChange change)
    {
        realtime.PublishVehicle(change.Vehicle);

        if (change.Alert is null)
        {
            return;
        }

        realtime.PublishAlert(change.Alert, change.Vehicle);
        if (change.IsNewRisk)
        {
            push.NotifyAlert(change.Alert, change.Vehicle);
        }
    }

    private static string Describe(FuelPrediction prediction) => string.Create(
        CultureInfo.InvariantCulture,
        $"Autonomía estimada de {prediction.AutonomyHours * 60:0} min: quedan {prediction.CurrentFuelLiters:0.0} L y consume {prediction.ConsumptionRateLph:0.0} L/h.");

    private sealed record VehicleChange(Vehicle Vehicle, Alert? Alert, bool IsNewRisk);
}
