namespace SimonFleet.Simulator;

public readonly record struct GeoPoint(double Latitude, double Longitude);

/// <summary>
/// Recorrido de ida y vuelta sobre una lista de puntos. Dada la distancia recorrida devuelve la
/// posición interpolada, de modo que el vehículo se mueve de forma continua sobre el mapa.
/// </summary>
public sealed class RoutePath
{
    private const double EarthRadiusKm = 6_371;

    private readonly GeoPoint[] _points;
    private readonly double[] _cumulativeKm;

    public RoutePath(IReadOnlyList<GeoPoint> waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        if (waypoints.Count < 2)
        {
            throw new ArgumentException("Una ruta necesita al menos dos puntos.", nameof(waypoints));
        }

        // Ida y vuelta: A → B → C → B → A.
        _points = [.. waypoints, .. waypoints.Reverse().Skip(1)];
        _cumulativeKm = new double[_points.Length];
        for (var i = 1; i < _points.Length; i++)
        {
            _cumulativeKm[i] = _cumulativeKm[i - 1] + DistanceKm(_points[i - 1], _points[i]);
        }
    }

    public double LengthKm => _cumulativeKm[^1];

    public GeoPoint PositionAt(double distanceKm)
    {
        var lap = distanceKm % LengthKm;
        if (lap < 0)
        {
            lap += LengthKm;
        }

        var next = Array.FindIndex(_cumulativeKm, km => km >= lap);
        if (next <= 0)
        {
            return _points[0];
        }

        var segmentKm = _cumulativeKm[next] - _cumulativeKm[next - 1];
        var fraction = segmentKm > 0 ? (lap - _cumulativeKm[next - 1]) / segmentKm : 0;
        var from = _points[next - 1];
        var to = _points[next];

        return new GeoPoint(
            from.Latitude + (to.Latitude - from.Latitude) * fraction,
            from.Longitude + (to.Longitude - from.Longitude) * fraction);
    }

    /// <summary>Distancia sobre la superficie terrestre (fórmula del haversine).</summary>
    public static double DistanceKm(GeoPoint a, GeoPoint b)
    {
        var dLat = ToRadians(b.Latitude - a.Latitude);
        var dLon = ToRadians(b.Longitude - a.Longitude);
        var h = Math.Pow(Math.Sin(dLat / 2), 2)
            + Math.Cos(ToRadians(a.Latitude)) * Math.Cos(ToRadians(b.Latitude)) * Math.Pow(Math.Sin(dLon / 2), 2);

        return 2 * EarthRadiusKm * Math.Asin(Math.Sqrt(h));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}

/// <summary>Corredores viales de Bogotá (coordenadas aproximadas) por los que circula la flota simulada.</summary>
public static class RouteCatalog
{
    private static readonly Dictionary<string, GeoPoint[]> Routes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["autopista-norte"] =
        [
            new(4.6672, -74.0607), new(4.6857, -74.0572), new(4.7032, -74.0541),
            new(4.7305, -74.0484), new(4.7524, -74.0461), new(4.7620, -74.0452),
        ],
        ["calle-26"] =
        [
            new(4.6142, -74.0707), new(4.6306, -74.0841), new(4.6455, -74.0975),
            new(4.6583, -74.1040), new(4.6710, -74.1130), new(4.6830, -74.1240),
        ],
        ["carrera-7"] =
        [
            new(4.5981, -74.0760), new(4.6130, -74.0690), new(4.6315, -74.0645),
            new(4.6560, -74.0560), new(4.6810, -74.0440), new(4.6950, -74.0330),
        ],
        ["avenida-boyaca"] =
        [
            new(4.6100, -74.1480), new(4.6300, -74.1390), new(4.6680, -74.1120),
            new(4.6940, -74.0920), new(4.7120, -74.0790), new(4.7480, -74.0640),
        ],
        ["avenida-americas"] =
        [
            new(4.6290, -74.1000), new(4.6310, -74.1180), new(4.6300, -74.1390),
            new(4.6320, -74.1530), new(4.6290, -74.1720),
        ],
    };

    public static IReadOnlyCollection<string> Names => Routes.Keys;

    public static RoutePath Get(string name) =>
        Routes.TryGetValue(name, out var waypoints)
            ? new RoutePath(waypoints)
            : throw new ArgumentException(
                $"Ruta desconocida '{name}'. Disponibles: {string.Join(", ", Routes.Keys)}.", nameof(name));
}
