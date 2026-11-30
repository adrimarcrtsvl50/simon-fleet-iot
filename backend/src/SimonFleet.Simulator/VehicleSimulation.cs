namespace SimonFleet.Simulator;

/// <summary>Lectura tal como la envía el dispositivo (mismo contrato JSON que espera la API).</summary>
public sealed record Reading(
    string DeviceId, DateTimeOffset RecordedAt, double Latitude, double Longitude,
    double SpeedKmh, double FuelLiters, double TemperatureC);

/// <summary>
/// Avanza por su ruta, gasta combustible a ritmo constante y reposta cuando casi se queda sin él.
/// La semilla es fija por vehículo, así que la misma configuración produce siempre el mismo recorrido.
/// </summary>
public sealed class VehicleSimulation
{
    private const double RefuelBelowFraction = 0.05;
    private const double RefuelToFraction = 0.90;
    private const double FuelSensorNoiseLiters = 0.05;
    private const double TrafficLightEverySeconds = 360;
    private const double TrafficLightStopSeconds = 20;

    private readonly SimulatedVehicleOptions _options;
    private readonly RoutePath _route;
    private readonly double _phase;
    private uint _noiseState;
    private double _elapsedSeconds;
    private double _distanceKm;
    private double _fuelLiters;

    public VehicleSimulation(SimulatedVehicleOptions options, RoutePath route, TimeSpan backfill)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(route);

        _options = options;
        _route = route;
        var seed = StableHash(options.DeviceId);
        _noiseState = (uint)seed;
        _phase = seed % 360;
        _distanceKm = seed % 1_000 / 1_000d * route.LengthKm;

        // Combustible para llegar al inicio en vivo con la autonomía pedida.
        var fuelAtLiveStart = options.ConsumptionLph * options.StartAutonomyHours;
        var fuelAtBackfillStart = fuelAtLiveStart + options.ConsumptionLph * backfill.TotalHours;
        _fuelLiters = Math.Min(fuelAtBackfillStart, options.TankCapacityLiters * RefuelToFraction);
    }

    /// <summary>Combustible real en el tanque, sin el ruido del sensor.</summary>
    public double FuelLiters => _fuelLiters;

    /// <summary>Avanza un paso y devuelve la lectura que reportaría el dispositivo.</summary>
    public Reading Advance(TimeSpan step, DateTimeOffset timestamp)
    {
        _elapsedSeconds += step.TotalSeconds;
        var speedKmh = CurrentSpeedKmh();
        _distanceKm += speedKmh * step.TotalHours;

        // Consumo constante con el motor encendido, también en los semáforos.
        _fuelLiters -= _options.ConsumptionLph * step.TotalHours;
        if (_fuelLiters <= _options.TankCapacityLiters * RefuelBelowFraction)
            _fuelLiters = _options.TankCapacityLiters * RefuelToFraction;

        var position = _route.PositionAt(_distanceKm);
        return new Reading(
            _options.DeviceId, timestamp,
            Math.Round(position.Latitude, 6), Math.Round(position.Longitude, 6),
            Math.Round(speedKmh, 1),
            Math.Round(Math.Max(0, _fuelLiters + Noise(FuelSensorNoiseLiters)), 2),
            Math.Round(84 + 8 * speedKmh / Math.Max(_options.CruiseSpeedKmh, 1) + Noise(0.5), 1));
    }

    private double CurrentSpeedKmh()
    {
        if ((_elapsedSeconds + _phase) % TrafficLightEverySeconds < TrafficLightStopSeconds)
            return 0;

        var wave = Math.Sin(2 * Math.PI * (_elapsedSeconds + _phase) / 240);
        return Math.Max(0, _options.CruiseSpeedKmh * (0.8 + 0.2 * wave) + Noise(2));
    }

    private double Noise(double amplitude)
    {
        // Semilla fija por vehículo: el recorrido de demostración tiene que repetirse igual.
        _noiseState = unchecked(1664525 * _noiseState + 1013904223);
        return (_noiseState / (double)uint.MaxValue * 2 - 1) * amplitude;
    }

    /// <summary>Hash estable entre ejecuciones. string.GetHashCode cambia en cada proceso.</summary>
    private static int StableHash(string value)
    {
        unchecked
        {
            var hash = 17;
            foreach (var character in value)
                hash = hash * 31 + character;
            return hash & int.MaxValue;
        }
    }
}
