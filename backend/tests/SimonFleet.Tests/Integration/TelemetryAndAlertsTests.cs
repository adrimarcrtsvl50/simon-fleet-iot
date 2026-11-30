using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using SimonFleet.Api.Data;
using SimonFleet.Core.Auth;

namespace SimonFleet.Tests.Integration;

[Collection(ApiCollection.Name)]
public class TelemetryIngestionTests(FleetApiFactory factory)
{
    private const string Truck = FleetApiFactory.TruckDeviceId;

    [Fact]
    public async Task Solo_un_dispositivo_con_su_clave_puede_enviar_telemetria()
    {
        var reading = Readings.One(Truck, Readings.Now(), fuelLiters: 100);
        using var anonymous = factory.CreateClient();
        using var admin = await factory.CreateClientForAsync(FleetApiFactory.AdminEmail);
        using var wrongKey = factory.CreateClient();
        wrongKey.DefaultRequestHeaders.Add("X-Device-Key", "clave-equivocada-0123456789");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/telemetry", reading)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrongKey.PostAsJsonAsync("/api/telemetry", reading)).StatusCode);
        // Un JWT de usuario, aunque sea de administrador, no sirve para inyectar telemetría.
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.PostAsJsonAsync("/api/telemetry", reading)).StatusCode);
    }

    [Fact]
    public async Task Una_lectura_valida_se_guarda_y_actualiza_el_estado_del_vehiculo()
    {
        await factory.ResetTelemetryAsync();
        using var device = factory.CreateDeviceClient();
        var now = Readings.Now();

        using var response = await device.PostAsJsonAsync("/api/telemetry",
            Readings.One(Truck, now, fuelLiters: 123.4, latitude: 4.701, longitude: -74.052, speedKmh: 57));
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, result.GetProperty("accepted").GetInt32());

        var truck = await GetTruckAsync();
        var last = truck.GetProperty("lastReading");
        Assert.Equal(now, last.GetProperty("recordedAt").GetDateTimeOffset());
        Assert.Equal(4.701, last.GetProperty("latitude").GetDouble(), precision: 6);
        Assert.Equal(123.4, last.GetProperty("fuelLiters").GetDouble(), precision: 6);
        Assert.Equal("insufficientData", truck.GetProperty("prediction").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Reenviar_las_mismas_lecturas_no_crea_duplicados()
    {
        await factory.ResetTelemetryAsync();
        using var device = factory.CreateDeviceClient();
        var batch = new { readings = Readings.Series(Truck, Readings.Now(), TimeSpan.FromMinutes(5), endFuel: 100, rateLph: 12) };

        var first = await PostBatchAsync(device, batch);
        var retry = await PostBatchAsync(device, batch);

        Assert.Equal(11, first.GetProperty("accepted").GetInt32());
        Assert.Equal(0, first.GetProperty("duplicates").GetInt32());
        Assert.Equal(0, retry.GetProperty("accepted").GetInt32());
        Assert.Equal(11, retry.GetProperty("duplicates").GetInt32());
    }

    [Fact]
    public async Task Un_lote_se_acepta_parcialmente_y_reporta_lo_rechazado()
    {
        await factory.ResetTelemetryAsync();
        using var device = factory.CreateDeviceClient();
        var now = Readings.Now();
        var batch = new
        {
            readings = new[]
            {
                Readings.One(Truck, now.AddSeconds(-30), fuelLiters: 100),
                Readings.One(Truck, now, fuelLiters: 99.9, latitude: 95),            // latitud imposible
                Readings.One("DEV-0000-NOPE", now, fuelLiters: 50),                  // dispositivo desconocido
                Readings.One(Truck, now.AddHours(2), fuelLiters: 99),                // en el futuro
                Readings.One(Truck, now, fuelLiters: 99.8),
            },
        };

        var result = await PostBatchAsync(device, batch);
        var rejected = result.GetProperty("rejected").EnumerateArray().ToList();

        Assert.Equal(2, result.GetProperty("accepted").GetInt32());
        Assert.Equal([1, 2, 3], rejected.Select(r => r.GetProperty("index").GetInt32()));
        Assert.Contains("latitude", rejected[0].GetProperty("reason").GetString());
        Assert.Equal("Dispositivo no registrado.", rejected[1].GetProperty("reason").GetString());
        Assert.Contains("recordedAt", rejected[2].GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Una_lectura_individual_invalida_devuelve_422_y_un_JSON_incompleto_400()
    {
        using var device = factory.CreateDeviceClient();
        var now = Readings.Now();

        using var unknown = await device.PostAsJsonAsync("/api/telemetry", Readings.One("DEV-0000-NOPE", now, 50));
        using var invalid = await device.PostAsJsonAsync("/api/telemetry", Readings.One(Truck, now, fuelLiters: -5));
        using var incomplete = await device.PostAsJsonAsync("/api/telemetry", new { deviceId = Truck, recordedAt = now });
        using var empty = await device.PostAsJsonAsync("/api/telemetry/batch", new { readings = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task El_historico_se_devuelve_ordenado_y_muestreado()
    {
        await factory.ResetTelemetryAsync();
        using var device = factory.CreateDeviceClient();
        var now = Readings.Now();
        await PostBatchAsync(device, new { readings = Readings.Series(Truck, now, TimeSpan.FromMinutes(40), endFuel: 100, rateLph: 12) });
        using var user = await factory.CreateClientForAsync(FleetApiFactory.UserEmail);
        var truckId = (await GetTruckAsync()).GetProperty("id").GetGuid();
        var range = $"from={Uri.EscapeDataString(now.AddMinutes(-40).ToString("O"))}"
            + $"&to={Uri.EscapeDataString(now.AddSeconds(1).ToString("O"))}";

        var full = await user.GetFromJsonAsync<JsonElement>($"/api/vehicles/{truckId}/telemetry?{range}&maxPoints=2000");
        var sampled = await user.GetFromJsonAsync<JsonElement>($"/api/vehicles/{truckId}/telemetry?{range}&maxPoints=10");
        using var missing = await user.GetAsync($"/api/vehicles/{Guid.NewGuid()}/telemetry");
        using var badRange = await user.GetAsync($"/api/vehicles/{truckId}/telemetry?maxPoints=0");

        // Con margen de sobra salen las 81 lecturas; con maxPoints=10 se agrupan en 10 intervalos.
        Assert.Equal(81, full.GetArrayLength());
        Assert.InRange(sampled.GetArrayLength(), 9, 10);

        var times = sampled.EnumerateArray().Select(p => p.GetProperty("recordedAt").GetDateTimeOffset()).ToList();
        var fuel = sampled.EnumerateArray().Select(p => p.GetProperty("fuelLiters").GetDouble()).ToList();
        Assert.Equal(times.Order(), times);
        Assert.Equal(fuel.OrderDescending(), fuel);

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);
    }

    private async Task<JsonElement> GetTruckAsync()
    {
        using var admin = await factory.CreateClientForAsync(FleetApiFactory.AdminEmail);
        var vehicles = await admin.GetFromJsonAsync<JsonElement>("/api/vehicles");
        return vehicles.EnumerateArray().Single(v => v.GetProperty("deviceId").GetString() == Truck);
    }

    internal static async Task<JsonElement> PostBatchAsync(HttpClient device, object batch)
    {
        using var response = await device.PostAsJsonAsync("/api/telemetry/batch", batch);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}

[Collection(ApiCollection.Name)]
public class PredictiveAlertTests(FleetApiFactory factory)
{
    private const string Truck = FleetApiFactory.TruckDeviceId;

    [Fact]
    public async Task Ciclo_completo_de_una_alerta_predictiva()
    {
        await factory.ResetTelemetryAsync();
        using var device = factory.CreateDeviceClient();
        using var admin = await factory.CreateClientForAsync(FleetApiFactory.AdminEmail);
        var end = Readings.Now().AddMinutes(-1);

        // 1. Un vehículo con consumo normal (7 L/h y 50 L → 7 h de autonomía) no genera alertas.
        await Send(Readings.Series(FleetApiFactory.VanDeviceId, end, TimeSpan.FromMinutes(20), endFuel: 50, rateLph: 7));
        Assert.Empty(await ActiveAlerts());

        // 2. Al camión le quedan 30 L y gasta 40 L/h → 0.75 h de autonomía: nace la alerta (warning).
        await Send(Readings.Series(Truck, end.AddMinutes(-10), TimeSpan.FromMinutes(20), endFuel: 30, rateLph: 40));
        var alert = Assert.Single(await ActiveAlerts());
        Assert.Equal("lowFuelPredicted", alert.GetProperty("type").GetString());
        Assert.Equal("warning", alert.GetProperty("severity").GetString());
        Assert.Equal(0.75, alert.GetProperty("autonomyHours").GetDouble(), precision: 2);
        Assert.Equal(Truck, alert.GetProperty("deviceId").GetString());
        var alertId = alert.GetProperty("id").GetGuid();

        // 3. Cinco minutos más al mismo ritmo (26.7 L → 0.67 h): sigue habiendo UNA sola alerta.
        await Send(Readings.Series(Truck, end.AddMinutes(-5), TimeSpan.FromMinutes(4.5), endFuel: 30 - 40 * 5 / 60d, rateLph: 40));
        Assert.Equal(alertId, Assert.Single(await ActiveAlerts()).GetProperty("id").GetGuid());

        // 4. El consumo se dispara y quedan 18 L: menos de 30 min. La misma alerta se escala a crítica.
        await Send(Readings.Series(Truck, end, TimeSpan.FromMinutes(4.5), endFuel: 18, rateLph: 104));
        var escalated = Assert.Single(await ActiveAlerts());
        Assert.Equal(alertId, escalated.GetProperty("id").GetGuid());
        Assert.Equal("critical", escalated.GetProperty("severity").GetString());

        // 5. El administrador la reconoce; repetirlo no cambia nada (idempotente).
        using var ack = await admin.PostAsync($"/api/alerts/{alertId}/ack", null);
        var acknowledged = await ack.Content.ReadFromJsonAsync<JsonElement>();
        using var ackAgain = await admin.PostAsync($"/api/alerts/{alertId}/ack", null);
        var acknowledgedAgain = await ackAgain.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, ack.StatusCode);
        Assert.NotEqual(JsonValueKind.Null, acknowledged.GetProperty("acknowledgedAt").ValueKind);
        Assert.Equal(
            acknowledged.GetProperty("acknowledgedAt").GetDateTimeOffset(),
            acknowledgedAgain.GetProperty("acknowledgedAt").GetDateTimeOffset());

        // 6. El vehículo reposta: la alerta se resuelve y deja de estar activa.
        await Send([Readings.One(Truck, end.AddSeconds(30), fuelLiters: 180)]);
        Assert.Empty(await ActiveAlerts());
        var all = await admin.GetFromJsonAsync<JsonElement>("/api/alerts");
        var resolved = Assert.Single(all.EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, resolved.GetProperty("resolvedAt").ValueKind);

        Task Send(object[] readings) => TelemetryIngestionTests.PostBatchAsync(device, new { readings });

        async Task<List<JsonElement>> ActiveAlerts() =>
            (await admin.GetFromJsonAsync<JsonElement>("/api/alerts?activeOnly=true")).EnumerateArray().ToList();
    }

    [Fact]
    public async Task Reconocer_una_alerta_inexistente_devuelve_404()
    {
        using var admin = await factory.CreateClientForAsync(FleetApiFactory.AdminEmail);

        using var response = await admin.PostAsync($"/api/alerts/{Guid.NewGuid()}/ack", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Un_token_valido_de_un_usuario_que_ya_no_existe_no_puede_escribir()
    {
        // Caso real: se reinicia la base de datos y un navegador conserva la sesión del usuario anterior.
        await factory.ResetTelemetryAsync();
        using var device = factory.CreateDeviceClient();
        using var admin = await factory.CreateClientForAsync(FleetApiFactory.AdminEmail);
        await TelemetryIngestionTests.PostBatchAsync(device, new
        {
            readings = Readings.Series(Truck, Readings.Now(), TimeSpan.FromMinutes(20), endFuel: 30, rateLph: 40),
        });
        var alerts = await admin.GetFromJsonAsync<JsonElement>("/api/alerts?activeOnly=true");
        var alertId = alerts[0].GetProperty("id").GetGuid();

        var orphanToken = new JwtService(new JwtOptions { Secret = FleetApiFactory.JwtSecret }, TimeProvider.System)
            .CreateToken(Guid.NewGuid().ToString(), FleetApiFactory.AdminEmail, Roles.Admin).Token;
        using var orphan = factory.CreateClient();
        orphan.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", orphanToken);

        using var ack = await orphan.PostAsync($"/api/alerts/{alertId}/ack", null);
        using var push = await orphan.PostAsJsonAsync("/api/push-tokens", new { token = "ExponentPushToken[abcdefghij0123456789]" });
        using var read = await orphan.GetAsync("/api/vehicles");

        // 401 (vuelve a iniciar sesión), no un error 500 por integridad referencial.
        Assert.Equal(HttpStatusCode.Unauthorized, ack.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, push.StatusCode);
        // Las lecturas siguen aceptando el token hasta que expire: es el margen asumido de un JWT sin estado.
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var after = await admin.GetFromJsonAsync<JsonElement>("/api/alerts?activeOnly=true");
        Assert.Equal(JsonValueKind.Null, after[0].GetProperty("acknowledgedAt").ValueKind);
    }

    [Fact]
    public async Task Una_sesion_anterior_a_recrear_la_base_de_datos_puede_seguir_escribiendo()
    {
        // Caso real: «docker compose down -v» con el navegador abierto. El usuario de demostración renace
        // con el mismo identificador, así que el token que emitió la base de datos anterior sigue sirviendo.
        await factory.ResetTelemetryAsync();
        using var device = factory.CreateDeviceClient();
        await TelemetryIngestionTests.PostBatchAsync(device, new
        {
            readings = Readings.Series(Truck, Readings.Now(), TimeSpan.FromMinutes(20), endFuel: 30, rateLph: 40),
        });

        var previousToken = new JwtService(new JwtOptions { Secret = FleetApiFactory.JwtSecret }, TimeProvider.System)
            .CreateToken(
                DatabaseInitializer.SeedUserId(FleetApiFactory.AdminEmail).ToString(),
                FleetApiFactory.AdminEmail,
                Roles.Admin)
            .Token;
        using var previous = factory.CreateClient();
        previous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", previousToken);

        var alerts = await previous.GetFromJsonAsync<JsonElement>("/api/alerts?activeOnly=true");
        using var ack = await previous.PostAsync($"/api/alerts/{alerts[0].GetProperty("id").GetGuid()}/ack", null);
        var acknowledged = await ack.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, ack.StatusCode);
        Assert.NotEqual(JsonValueKind.Null, acknowledged.GetProperty("acknowledgedAt").ValueKind);
    }
}
