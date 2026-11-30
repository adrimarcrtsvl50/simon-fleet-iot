using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimonFleet.Api.Auth;
using SimonFleet.Api.Data;
using Testcontainers.PostgreSql;

namespace SimonFleet.Tests.Integration;

/// <summary>
/// Arranca la API real en memoria contra un PostgreSQL desechable (Testcontainers), con migraciones
/// y seed incluidos. Requiere Docker en marcha.
/// </summary>
public sealed class FleetApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@integration.test";
    public const string UserEmail = "operador@integration.test";
    public const string Password = "Integration#Test1";
    public const string DeviceKey = "integration-device-key-0123456789";
    public const string JwtSecret = "integration-jwt-secret-0123456789-abcdefghij";

    public const string TruckDeviceId = "DEV-1A2B-TK01";
    public const string VanDeviceId = "DEV-3C4D-VN02";
    public const double TruckTankLiters = 200;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Fleet"] = _postgres.GetConnectionString(),
                ["Jwt:Secret"] = JwtSecret,
                ["Ingest:DeviceKey"] = DeviceKey,
                ["Auth:LoginAttemptsPerMinute"] = "1000",
                ["Database:MigrateOnStartup"] = "true",
                ["Push:Enabled"] = "false",
                ["Seed:Enabled"] = "true",
                ["Seed:Users:0:Email"] = AdminEmail,
                ["Seed:Users:0:Password"] = Password,
                ["Seed:Users:0:Role"] = "admin",
                ["Seed:Users:1:Email"] = UserEmail,
                ["Seed:Users:1:Password"] = Password,
                ["Seed:Users:1:Role"] = "user",
                ["Seed:Vehicles:0:DeviceId"] = TruckDeviceId,
                ["Seed:Vehicles:0:Plate"] = "TST-001",
                ["Seed:Vehicles:0:Name"] = "Camión de pruebas",
                ["Seed:Vehicles:0:TankCapacityLiters"] = "200",
                ["Seed:Vehicles:1:DeviceId"] = VanDeviceId,
                ["Seed:Vehicles:1:Plate"] = "TST-002",
                ["Seed:Vehicles:1:Name"] = "Van de pruebas",
                ["Seed:Vehicles:1:TankCapacityLiters"] = "70",
            }));
    }

    /// <summary>Cliente autenticado como dispositivo IoT.</summary>
    public HttpClient CreateDeviceClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(DeviceKeyAuthenticationHandler.HeaderName, DeviceKey);
        return client;
    }

    /// <summary>Cliente con el JWT obtenido al iniciar sesión con el usuario indicado.</summary>
    public async Task<HttpClient> CreateClientForAsync(string email)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await LoginAsync(email));
        return client;
    }

    public async Task<string> LoginAsync(string email)
    {
        using var client = CreateClient();
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    /// <summary>Borra telemetría, estados y alertas para que cada test parta de una flota sin historial.</summary>
    public async Task ResetTelemetryAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE telemetry_readings, vehicle_states, alerts");
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<FleetApiFactory>
{
    public const string Name = "api";
}

/// <summary>Constructores de lecturas para los tests.</summary>
public static class Readings
{
    public static object One(string deviceId, DateTimeOffset recordedAt, double fuelLiters,
        double latitude = 4.65, double longitude = -74.06, double speedKmh = 40, double temperatureC = 88) =>
        new { deviceId, recordedAt, latitude, longitude, speedKmh, fuelLiters, temperatureC };

    /// <summary>Serie con consumo constante, una lectura cada 30 s, que termina en <paramref name="end"/>.</summary>
    public static object[] Series(string deviceId, DateTimeOffset end, TimeSpan duration, double endFuel, double rateLph)
    {
        var count = (int)(duration.TotalSeconds / 30) + 1;
        return Enumerable.Range(0, count)
            .Select(i => end - TimeSpan.FromSeconds(30 * (count - 1 - i)))
            .Select(at => One(deviceId, at, endFuel + rateLph * (end - at).TotalHours))
            .ToArray();
    }

    /// <summary>La marca de tiempo se trunca a segundos para que el reenvío sea exactamente idéntico.</summary>
    public static DateTimeOffset Now() => DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
}
