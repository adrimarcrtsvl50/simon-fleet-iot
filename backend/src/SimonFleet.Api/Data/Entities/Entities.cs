using SimonFleet.Core.Fuel;

namespace SimonFleet.Api.Data.Entities;

public sealed class User
{
    public Guid Id { get; set; }

    public required string Email { get; set; }

    public required string PasswordHash { get; set; }

    public required string Role { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Vehicle
{
    public Guid Id { get; set; }

    /// <summary>Identificador del dispositivo IoT a bordo, p. ej. <c>DEV-8F3A-XC54</c>. Dato sensible.</summary>
    public required string DeviceId { get; set; }

    public required string Plate { get; set; }

    public required string Name { get; set; }

    public double TankCapacityLiters { get; set; }

    public VehicleState? State { get; set; }
}

/// <summary>
/// Proyección con el último estado conocido de cada vehículo. Se actualiza en la ingesta para que
/// el dashboard lea una fila por vehículo en lugar de recorrer el histórico.
/// </summary>
public sealed class VehicleState
{
    public Guid VehicleId { get; set; }

    public DateTimeOffset RecordedAt { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public double SpeedKmh { get; set; }

    public double FuelLiters { get; set; }

    public double TemperatureC { get; set; }

    public FuelStatus FuelStatus { get; set; }

    public double? ConsumptionRateLph { get; set; }

    public double? AutonomyHours { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class TelemetryReading
{
    public long Id { get; set; }

    public Guid VehicleId { get; set; }

    /// <summary>Momento en que el dispositivo tomó la lectura.</summary>
    public DateTimeOffset RecordedAt { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public double SpeedKmh { get; set; }

    public double FuelLiters { get; set; }

    public double TemperatureC { get; set; }

    /// <summary>Momento en que el servidor la recibió (puede ser muy posterior si el dispositivo estuvo sin conexión).</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>Motivo de una alerta.</summary>
public enum AlertType
{
    /// <summary>La autonomía prevista bajó del umbral.</summary>
    LowFuelPredicted,
}

public sealed class Alert
{
    public Guid Id { get; set; }

    public Guid VehicleId { get; set; }

    public Vehicle? Vehicle { get; set; }

    public AlertType Type { get; set; }

    public AlertSeverity Severity { get; set; }

    public required string Message { get; set; }

    public double? AutonomyHours { get; set; }

    public double? FuelLiters { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Último cambio (creación, escalado, reconocimiento o resolución). Ordena el listado y dice cuál de dos versiones es la más reciente.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? AcknowledgedAt { get; set; }

    public Guid? AcknowledgedByUserId { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
}

/// <summary>Token de notificaciones push (Expo) de un dispositivo móvil.</summary>
public sealed class PushToken
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public required string Token { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
