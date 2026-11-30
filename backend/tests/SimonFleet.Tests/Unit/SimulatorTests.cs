using Microsoft.Extensions.Configuration;
using SimonFleet.Api.Configuration;
using SimonFleet.Core.Fuel;
using SimonFleet.Simulator;

namespace SimonFleet.Tests.Unit;

public class VehicleSimulationTests
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(5);
    private static readonly DateTimeOffset Start = new(2026, 11, 27, 8, 0, 0, TimeSpan.Zero);

    private static SimulatedVehicleOptions Options(double startAutonomyHours = 5) => new()
    {
        DeviceId = "DEV-TEST-0001",
        Route = "carrera-7",
        CruiseSpeedKmh = 40,
        TankCapacityLiters = 60,
        ConsumptionLph = 12,
        StartAutonomyHours = startAutonomyHours,
    };

    [Fact]
    public void El_combustible_baja_al_ritmo_configurado()
    {
        var simulation = new VehicleSimulation(Options(startAutonomyHours: 3), RouteCatalog.Get("carrera-7"), TimeSpan.Zero);
        var initial = simulation.FuelLiters;
        Run(simulation, TimeSpan.FromMinutes(30));
        // 12 L/h durante media hora = 6 L.
        Assert.Equal(initial - 6, simulation.FuelLiters, precision: 6);
    }

    [Fact]
    public void Llega_al_inicio_en_vivo_con_la_autonomia_pedida()
    {
        var backfill = TimeSpan.FromMinutes(30);
        var simulation = new VehicleSimulation(Options(startAutonomyHours: 1.5), RouteCatalog.Get("carrera-7"), backfill);
        Run(simulation, backfill);
        Assert.Equal(12 * 1.5, simulation.FuelLiters, precision: 6);
    }

    [Fact]
    public void Reposta_antes_de_quedarse_sin_combustible()
    {
        var readings = Run(
            new VehicleSimulation(Options(startAutonomyHours: 0.3), RouteCatalog.Get("carrera-7"), TimeSpan.Zero),
            TimeSpan.FromMinutes(30));
        Assert.All(readings, reading => Assert.True(reading.FuelLiters > 0));
        Assert.Contains(readings.Zip(readings.Skip(1)), pair => pair.Second.FuelLiters - pair.First.FuelLiters > 30);
    }

    [Fact]
    public void Las_lecturas_son_fisicamente_plausibles_y_siguen_la_ruta()
    {
        var readings = Run(new VehicleSimulation(Options(), RouteCatalog.Get("carrera-7"), TimeSpan.Zero), TimeSpan.FromHours(1));
        Assert.All(readings, reading =>
        {
            Assert.InRange(reading.Latitude, 4.59, 4.70);
            Assert.InRange(reading.Longitude, -74.08, -74.03);
            Assert.InRange(reading.SpeedKmh, 0, 60);
            Assert.InRange(reading.TemperatureC, 80, 100);
        });
        Assert.Contains(readings, reading => reading.SpeedKmh <= 0);
        Assert.True(readings.Select(reading => reading.Latitude).Distinct().Count() > 100);
    }

    [Fact]
    public void Es_determinista() =>
        Assert.Equal(
            Run(new VehicleSimulation(Options(), RouteCatalog.Get("carrera-7"), TimeSpan.Zero), TimeSpan.FromMinutes(10)),
            Run(new VehicleSimulation(Options(), RouteCatalog.Get("carrera-7"), TimeSpan.Zero), TimeSpan.FromMinutes(10)));

    [Fact]
    public void Una_ruta_desconocida_falla_con_un_mensaje_claro() =>
        Assert.Contains("carrera-7", Assert.Throws<ArgumentException>(() => RouteCatalog.Get("no-existe")).Message);

    internal static List<Reading> Run(VehicleSimulation simulation, TimeSpan duration, DateTimeOffset? from = null)
    {
        var origin = from ?? Start;
        var steps = (int)(duration / Step);
        return Enumerable.Range(1, steps).Select(i => simulation.Advance(Step, origin + Step * i)).ToList();
    }
}

public class RoutePathTests
{
    [Fact]
    public void Recorre_la_ruta_de_ida_y_vuelta_de_forma_continua()
    {
        var route = new RoutePath([new GeoPoint(4.60, -74.08), new GeoPoint(4.70, -74.08)]);
        Assert.Equal(new GeoPoint(4.60, -74.08), route.PositionAt(0));
        Assert.Equal(4.65, route.PositionAt(route.LengthKm / 4).Latitude, precision: 6);
        Assert.Equal(4.70, route.PositionAt(route.LengthKm / 2).Latitude, precision: 6);
        Assert.Equal(4.65, route.PositionAt(route.LengthKm * 0.75).Latitude, precision: 6);
        Assert.Equal(4.65, route.PositionAt(route.LengthKm * 1.25).Latitude, precision: 6);
    }

    [Fact]
    public void Calcula_distancias_reales() =>
        // Un grado de latitud son unos 111 km.
        Assert.InRange(RoutePath.DistanceKm(new GeoPoint(4, -74), new GeoPoint(5, -74)), 110.5, 111.7);
}

/// <summary>
/// Leen los appsettings del repositorio. Si alguien cambia la demo y rompe el escenario, estos tests lo detectan.
/// </summary>
public class DemoScenarioTests
{
    private static readonly SimulatorOptions Simulator = Load("src/SimonFleet.Simulator/appsettings.json")
        .GetSection(SimulatorOptions.Section).Get<SimulatorOptions>()!;
    private static readonly SeedSettings Seed = Load("src/SimonFleet.Api/appsettings.Development.json")
        .GetSection(SeedSettings.Section).Get<SeedSettings>()!;

    [Fact]
    public void Cada_vehiculo_simulado_esta_registrado_en_la_API_con_el_mismo_tanque()
    {
        var registered = Seed.Vehicles.ToDictionary(vehicle => vehicle.DeviceId, vehicle => vehicle.TankCapacityLiters);
        Assert.NotEmpty(Simulator.Vehicles);
        Assert.All(Simulator.Vehicles, vehicle =>
        {
            Assert.True(registered.ContainsKey(vehicle.DeviceId), $"{vehicle.DeviceId} no está en el seed de la API.");
            Assert.Equal(registered[vehicle.DeviceId], vehicle.TankCapacityLiters);
            Assert.Contains(vehicle.Route, RouteCatalog.Names);
        });
    }

    [Fact]
    public void El_camion_de_demo_dispara_la_alerta_predictiva_a_los_pocos_minutos_de_arrancar()
    {
        var truck = Simulator.Vehicles.Single(vehicle => vehicle.DeviceId == "DEV-9K2M-TR07");
        var backfill = TimeSpan.FromMinutes(Simulator.BackfillMinutes);
        var simulation = new VehicleSimulation(truck, RouteCatalog.Get(truck.Route), backfill);
        var predictor = new FuelPredictor(new FuelPredictorOptions());
        var liveStart = new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.Zero);
        var history = VehicleSimulationTests.Run(simulation, backfill, liveStart - backfill);

        // Al arrancar ya hay predicción, gracias a la historia inicial, y todavía no hay alerta.
        Assert.Equal(FuelStatus.Normal, Predict(history).Status);
        var firstAlert = VehicleSimulationTests.Run(simulation, TimeSpan.FromMinutes(6), liveStart).FirstOrDefault(reading =>
        {
            history.Add(reading);
            return Predict(history).IsLow;
        });
        Assert.NotNull(firstAlert);
        Assert.InRange(firstAlert.RecordedAt - liveStart, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));

        FuelPrediction Predict(List<Reading> readings) => predictor.Predict(
            readings.Select(reading => new FuelSample(reading.RecordedAt, reading.FuelLiters)), truck.TankCapacityLiters);
    }

    private static IConfigurationRoot Load(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SimonFleet.sln")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return new ConfigurationBuilder().AddJsonFile(Path.Combine(directory.FullName, relativePath)).Build();
    }
}
