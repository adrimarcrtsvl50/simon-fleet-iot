using System.ComponentModel.DataAnnotations;

namespace SimonFleet.Simulator;

public sealed class SimulatorOptions
{
    public const string Section = "Simulator";

    [Required, Url]
    public string ApiBaseUrl { get; set; } = "http://localhost:5080";

    [Required]
    public string DeviceKey { get; set; } = string.Empty;

    /// <summary>Cada cuántos segundos reporta cada vehículo.</summary>
    [Range(1, 300)]
    public int IntervalSeconds { get; set; } = 5;

    /// <summary>Minutos de historia al arrancar, para que los gráficos y la predicción tengan datos desde el inicio.</summary>
    [Range(0, 1_440)]
    public int BackfillMinutes { get; set; } = 30;

    /// <summary>Lecturas que se conservan en memoria mientras la API no responde.</summary>
    [Range(1, 1_000_000)]
    public int MaxBufferedReadings { get; set; } = 20_000;

    [Range(1, 1_000)]
    public int MaxBatchSize { get; set; } = 500;

    [MinLength(1)]
    public List<SimulatedVehicleOptions> Vehicles { get; set; } = [];
}

public sealed class SimulatedVehicleOptions
{
    public string DeviceId { get; set; } = string.Empty;

    /// <summary>Nombre de una ruta de RouteCatalog.</summary>
    public string Route { get; set; } = string.Empty;

    public double CruiseSpeedKmh { get; set; } = 40;
    public double TankCapacityLiters { get; set; } = 60;
    public double ConsumptionLph { get; set; } = 7;

    /// <summary>Horas de autonomía al empezar en vivo. Un valor apenas por encima de 1 dispara la alerta a los pocos minutos.</summary>
    public double StartAutonomyHours { get; set; } = 5;
}
