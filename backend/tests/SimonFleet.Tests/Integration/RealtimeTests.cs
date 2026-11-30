using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using SimonFleet.Core.Auth;

namespace SimonFleet.Tests.Integration;

[Collection(ApiCollection.Name)]
public class RealtimeTests(FleetApiFactory factory)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string Truck = FleetApiFactory.TruckDeviceId;

    [Fact]
    public async Task Tras_autenticarse_el_cliente_recibe_ready_y_responde_a_ping()
    {
        using var socket = await ConnectAsync(FleetApiFactory.UserEmail);

        await SendAsync(socket, new { type = "ping" });
        var pong = await ReceiveAsync(socket);

        Assert.Equal("pong", pong.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Sin_un_token_valido_el_servidor_cierra_la_conexion()
    {
        var result = await AuthenticateWithAsync("esto.no.vale");

        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, result.CloseStatus);
    }

    [Fact]
    public async Task Un_token_valido_de_un_usuario_que_ya_no_existe_no_abre_la_conexion()
    {
        // Sesión huérfana: firma y fechas correctas, pero el usuario ya no está en la base de datos.
        // Se rechaza al conectar para que el cliente pida iniciar sesión cuanto antes.
        var orphanToken = new JwtService(new JwtOptions { Secret = FleetApiFactory.JwtSecret }, TimeProvider.System)
            .CreateToken(Guid.NewGuid().ToString(), FleetApiFactory.AdminEmail, Roles.Admin).Token;

        var result = await AuthenticateWithAsync(orphanToken);

        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, result.CloseStatus);
    }

    [Fact]
    public async Task La_telemetria_llega_en_vivo_con_la_vista_que_corresponde_a_cada_rol()
    {
        await factory.ResetTelemetryAsync();
        using var adminSocket = await ConnectAsync(FleetApiFactory.AdminEmail);
        using var userSocket = await ConnectAsync(FleetApiFactory.UserEmail);
        using var device = factory.CreateDeviceClient();

        await device.PostAsJsonAsync("/api/telemetry", Readings.One(Truck, Readings.Now(), fuelLiters: 150, speedKmh: 61));
        var forAdmin = await ReceiveAsync(adminSocket);
        var forUser = await ReceiveAsync(userSocket);

        Assert.Equal("vehicle", forAdmin.GetProperty("type").GetString());
        Assert.Equal(Truck, forAdmin.GetProperty("vehicle").GetProperty("deviceId").GetString());
        Assert.Equal(61, forAdmin.GetProperty("vehicle").GetProperty("lastReading").GetProperty("speedKmh").GetDouble());
        Assert.NotEqual(JsonValueKind.Null, forAdmin.GetProperty("vehicle").GetProperty("prediction").ValueKind);

        Assert.Equal("DEV-****-TK01", forUser.GetProperty("vehicle").GetProperty("deviceId").GetString());
        Assert.Equal(JsonValueKind.Null, forUser.GetProperty("vehicle").GetProperty("prediction").ValueKind);
    }

    [Fact]
    public async Task Las_alertas_se_emiten_solo_a_los_administradores()
    {
        await factory.ResetTelemetryAsync();
        using var adminSocket = await ConnectAsync(FleetApiFactory.AdminEmail);
        using var userSocket = await ConnectAsync(FleetApiFactory.UserEmail);
        using var device = factory.CreateDeviceClient();

        // 30 L a 40 L/h → 45 min de autonomía: se crea la alerta.
        await device.PostAsJsonAsync("/api/telemetry/batch", new
        {
            readings = Readings.Series(Truck, Readings.Now(), TimeSpan.FromMinutes(20), endFuel: 30, rateLph: 40),
        });

        var adminMessages = new[] { await ReceiveAsync(adminSocket), await ReceiveAsync(adminSocket) };
        var alert = adminMessages.Single(message => message.GetProperty("type").GetString() == "alert");
        Assert.Equal("warning", alert.GetProperty("alert").GetProperty("severity").GetString());
        Assert.Contains(adminMessages, message => message.GetProperty("type").GetString() == "vehicle");

        // El operador recibe el vehículo y nada más: tras el ping lo siguiente que llega es el pong.
        Assert.Equal("vehicle", (await ReceiveAsync(userSocket)).GetProperty("type").GetString());
        await SendAsync(userSocket, new { type = "ping" });
        Assert.Equal("pong", (await ReceiveAsync(userSocket)).GetProperty("type").GetString());
    }

    /// <summary>Abre una conexión, envía el token indicado y devuelve lo primero que responde el servidor.</summary>
    private async Task<WebSocketReceiveResult> AuthenticateWithAsync(string token)
    {
        using var socket = await factory.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);

        await SendAsync(socket, new { type = "auth", token });
        using var timeout = new CancellationTokenSource(Timeout);
        return await socket.ReceiveAsync(new byte[256], timeout.Token);
    }

    private async Task<WebSocket> ConnectAsync(string email)
    {
        var token = await factory.LoginAsync(email);
        var socket = await factory.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);

        await SendAsync(socket, new { type = "auth", token });
        var ready = await ReceiveAsync(socket);
        Assert.Equal("ready", ready.GetProperty("type").GetString());
        return socket;
    }

    private static async Task SendAsync(WebSocket socket, object message)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var payload = JsonSerializer.SerializeToUtf8Bytes(message);
        await socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, timeout.Token);
    }

    private static async Task<JsonElement> ReceiveAsync(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var buffer = new byte[16 * 1024];
        var length = 0;
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            length += result.Count;
        }
        while (!result.EndOfMessage);

        return JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, length)).RootElement.Clone();
    }
}
