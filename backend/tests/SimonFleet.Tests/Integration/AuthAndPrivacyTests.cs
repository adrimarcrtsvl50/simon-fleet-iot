using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using SimonFleet.Core.Auth;

namespace SimonFleet.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AuthenticationTests(FleetApiFactory factory)
{
    [Fact]
    public async Task Login_correcto_devuelve_un_token_utilizable()
    {
        using var client = factory.CreateClient();

        using var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "  ADMIN@integration.test ", password = FleetApiFactory.Password });
        var body = await login.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("admin", body.GetProperty("user").GetProperty("role").GetString());
        Assert.True(body.GetProperty("expiresAt").GetDateTimeOffset() > DateTimeOffset.UtcNow);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");

        Assert.Equal(FleetApiFactory.AdminEmail, me.GetProperty("email").GetString());
    }

    [Theory]
    [InlineData(FleetApiFactory.AdminEmail, "contraseña-incorrecta")]
    [InlineData("no-existe@integration.test", FleetApiFactory.Password)]
    public async Task Credenciales_invalidas_devuelven_401_con_el_mismo_mensaje(string email, string password)
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Credenciales inválidas.", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Un_login_sin_campos_obligatorios_devuelve_400()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email = FleetApiFactory.AdminEmail });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Sin_token_los_endpoints_protegidos_devuelven_401()
    {
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/vehicles")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/alerts")).StatusCode);
    }

    [Fact]
    public async Task Un_token_manipulado_o_firmado_con_otra_clave_devuelve_401()
    {
        var valid = await factory.LoginAsync(FleetApiFactory.UserEmail);
        var tampered = valid[..^2] + (valid.EndsWith("AA", StringComparison.Ordinal) ? "BB" : "AA");
        var foreign = new JwtService(
                new JwtOptions { Secret = "otra-clave-distinta-0123456789-abcdefghijkl" }, TimeProvider.System)
            .CreateToken(Guid.NewGuid().ToString(), FleetApiFactory.AdminEmail, Roles.Admin).Token;

        Assert.Equal(HttpStatusCode.Unauthorized, await GetVehiclesWith(tampered));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetVehiclesWith(foreign));
        Assert.Equal(HttpStatusCode.OK, await GetVehiclesWith(valid));
    }

    [Fact]
    public async Task Un_token_expirado_devuelve_401()
    {
        var past = new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(-3));
        var expired = new JwtService(new JwtOptions { Secret = FleetApiFactory.JwtSecret }, past)
            .CreateToken(Guid.NewGuid().ToString(), FleetApiFactory.AdminEmail, Roles.Admin).Token;

        Assert.Equal(HttpStatusCode.Unauthorized, await GetVehiclesWith(expired));
    }

    private async Task<HttpStatusCode> GetVehiclesWith(string token)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync("/api/vehicles");
        return response.StatusCode;
    }
}

[Collection(ApiCollection.Name)]
public class PrivacyAndRolesTests(FleetApiFactory factory)
{
    [Fact]
    public async Task Un_administrador_ve_los_IDs_de_dispositivo_completos()
    {
        using var admin = await factory.CreateClientForAsync(FleetApiFactory.AdminEmail);

        var vehicles = await admin.GetFromJsonAsync<JsonElement>("/api/vehicles");
        var deviceIds = vehicles.EnumerateArray().Select(v => v.GetProperty("deviceId").GetString()).ToList();

        Assert.Contains(FleetApiFactory.TruckDeviceId, deviceIds);
        Assert.Contains(FleetApiFactory.VanDeviceId, deviceIds);
    }

    [Fact]
    public async Task Un_usuario_normal_solo_recibe_IDs_enmascarados_y_ninguna_prediccion()
    {
        await factory.ResetTelemetryAsync();
        using var device = factory.CreateDeviceClient();
        var now = Readings.Now();
        await device.PostAsJsonAsync("/api/telemetry/batch", new
        {
            readings = Readings.Series(FleetApiFactory.TruckDeviceId, now, TimeSpan.FromMinutes(10), endFuel: 100, rateLph: 20),
        });
        using var user = await factory.CreateClientForAsync(FleetApiFactory.UserEmail);

        using var response = await user.GetAsync("/api/vehicles");
        var raw = await response.Content.ReadAsStringAsync();
        var vehicles = JsonDocument.Parse(raw).RootElement;

        // El ID real no aparece en ninguna parte de la respuesta.
        Assert.DoesNotContain("1A2B", raw);
        Assert.DoesNotContain("3C4D", raw);
        Assert.Contains(vehicles.EnumerateArray(), v => v.GetProperty("deviceId").GetString() == "DEV-****-TK01");
        Assert.All(vehicles.EnumerateArray(), v => Assert.Equal(JsonValueKind.Null, v.GetProperty("prediction").ValueKind));

        // La telemetría en sí (posición, combustible) sí es visible para el operador.
        var truck = vehicles.EnumerateArray().Single(v => v.GetProperty("deviceId").GetString() == "DEV-****-TK01");
        Assert.Equal(100, truck.GetProperty("lastReading").GetProperty("fuelLiters").GetDouble(), precision: 6);
    }

    [Fact]
    public async Task Las_alertas_son_solo_para_administradores()
    {
        using var user = await factory.CreateClientForAsync(FleetApiFactory.UserEmail);
        using var admin = await factory.CreateClientForAsync(FleetApiFactory.AdminEmail);

        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/alerts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await user.PostAsync($"/api/alerts/{Guid.NewGuid()}/ack", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/alerts")).StatusCode);
    }
}
