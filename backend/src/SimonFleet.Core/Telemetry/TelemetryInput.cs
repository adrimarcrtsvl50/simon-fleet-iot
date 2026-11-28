namespace SimonFleet.Core.Telemetry;

/// <summary>Lectura enviada por un dispositivo IoT a bordo de un vehículo.</summary>
public sealed record TelemetryInput(
    string DeviceId,
    DateTimeOffset RecordedAt,
    double Latitude,
    double Longitude,
    double SpeedKmh,
    double FuelLiters,
    double TemperatureC);

public readonly record struct ValidationError(string Field, string Message);

/// <summary>Reglas de validación de una lectura. Función pura: recibe la hora actual por parámetro.</summary>
public static class TelemetryValidator
{
    /// <summary>Margen para relojes de dispositivo adelantados.</summary>
    public static readonly TimeSpan MaxFutureSkew = TimeSpan.FromMinutes(5);

    /// <summary>Antigüedad máxima aceptada para lecturas reenviadas tras un periodo sin conexión.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    public const int MaxDeviceIdLength = 64;
    public const double MaxSpeedKmh = 300;
    public const double MaxFuelLiters = 2_000;
    public const double MinTemperatureC = -60;
    public const double MaxTemperatureC = 200;

    public static IReadOnlyList<ValidationError> Validate(TelemetryInput reading, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var errors = new List<ValidationError>();

        if (string.IsNullOrWhiteSpace(reading.DeviceId) || reading.DeviceId.Length > MaxDeviceIdLength)
        {
            errors.Add(new("deviceId", $"El ID de dispositivo es obligatorio (máx. {MaxDeviceIdLength} caracteres)."));
        }

        if (reading.RecordedAt > now + MaxFutureSkew)
        {
            errors.Add(new("recordedAt", "La fecha de la lectura está en el futuro."));
        }
        else if (reading.RecordedAt < now - MaxAge)
        {
            errors.Add(new("recordedAt", "La lectura es demasiado antigua."));
        }

        CheckRange(errors, "latitude", reading.Latitude, -90, 90);
        CheckRange(errors, "longitude", reading.Longitude, -180, 180);
        CheckRange(errors, "speedKmh", reading.SpeedKmh, 0, MaxSpeedKmh);
        CheckRange(errors, "fuelLiters", reading.FuelLiters, 0, MaxFuelLiters);
        CheckRange(errors, "temperatureC", reading.TemperatureC, MinTemperatureC, MaxTemperatureC);

        return errors;
    }

    private static void CheckRange(List<ValidationError> errors, string field, double value, double min, double max)
    {
        // La comparación negada también rechaza NaN.
        if (!(value >= min && value <= max))
        {
            errors.Add(new(field, $"Debe estar entre {min} y {max}."));
        }
    }
}
