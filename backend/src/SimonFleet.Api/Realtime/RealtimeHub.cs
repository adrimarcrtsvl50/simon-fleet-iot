using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SimonFleet.Api.Alerts;
using SimonFleet.Api.Data;
using SimonFleet.Api.Data.Entities;
using SimonFleet.Api.Vehicles;
using SimonFleet.Core.Auth;

namespace SimonFleet.Api.Realtime;

/// <summary>Publica cambios hacia los clientes conectados por WebSocket.</summary>
public interface IRealtimePublisher
{
    /// <summary>Nuevo estado de un vehículo. Llega a todos, con la vista que corresponde a su rol.</summary>
    void PublishVehicle(Vehicle vehicle);

    /// <summary>Alerta creada o modificada. Llega solo a administradores.</summary>
    void PublishAlert(Alert alert, Vehicle vehicle);
}

/// <summary>
/// Gestiona las conexiones WebSocket nativas y reparte los mensajes.
/// </summary>
/// <remarks>
/// Protocolo (mensajes JSON de texto):
/// <list type="bullet">
/// <item>Cliente → <c>{"type":"auth","token":"..."}</c> como primer mensaje, en menos de 5 s.
/// El token no viaja en la URL para que no quede en logs ni en el historial.</item>
/// <item>Servidor → <c>{"type":"ready","role":"..."}</c>, y después <c>vehicle</c> y <c>alert</c>.</item>
/// <item>Cliente → <c>{"type":"ping"}</c>; servidor → <c>{"type":"pong"}</c> (latido a nivel de aplicación).</item>
/// </list>
/// Cada conexión tiene su propia cola de salida acotada: un cliente lento pierde los mensajes más
/// antiguos en lugar de frenar la ingesta o a los demás clientes.
/// </remarks>
public sealed class RealtimeHub : IRealtimePublisher
{
    private const int MaxInboundMessageBytes = 8 * 1024;
    private const int OutboxCapacity = 256;
    private static readonly TimeSpan AuthTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

    private readonly ConcurrentDictionary<Guid, Client> _clients = new();
    private readonly JwtService _jwt;
    private readonly TimeProvider _time;
    private readonly IServiceScopeFactory _scopes;
    private readonly JsonSerializerOptions _json;
    private readonly ILogger<RealtimeHub> _logger;
    private readonly byte[] _pong;

    public RealtimeHub(
        JwtService jwt,
        TimeProvider time,
        IServiceScopeFactory scopes,
        IOptions<JsonOptions> json,
        ILogger<RealtimeHub> logger)
    {
        _jwt = jwt;
        _time = time;
        _scopes = scopes;
        _json = json.Value.SerializerOptions;
        _logger = logger;
        _pong = Serialize(new { type = "pong" });
    }

    public int ConnectionCount => _clients.Count;

    public void PublishVehicle(Vehicle vehicle)
    {
        if (_clients.IsEmpty)
        {
            return;
        }

        // Se serializa una vez por rol, no una vez por cliente.
        var forAdmins = Serialize(new { type = "vehicle", vehicle = VehicleMapper.ToDto(vehicle, isAdmin: true) });
        var forUsers = Serialize(new { type = "vehicle", vehicle = VehicleMapper.ToDto(vehicle, isAdmin: false) });

        foreach (var client in _clients.Values)
        {
            client.Enqueue(client.IsAdmin ? forAdmins : forUsers);
        }
    }

    public void PublishAlert(Alert alert, Vehicle vehicle)
    {
        var payload = Serialize(new { type = "alert", alert = AlertMapper.ToDto(alert, vehicle) });

        foreach (var client in _clients.Values.Where(client => client.IsAdmin))
        {
            client.Enqueue(payload);
        }
    }

    /// <summary>Atiende una conexión hasta que se cierra. La llama el endpoint <c>/ws</c>.</summary>
    public async Task RunAsync(WebSocket socket, CancellationToken requestAborted)
    {
        var claims = await AuthenticateAsync(socket, requestAborted);
        var remaining = claims is null ? TimeSpan.Zero : claims.ExpiresAt - _time.GetUtcNow();
        if (claims is null || remaining <= TimeSpan.Zero || !await UserExistsAsync(claims, requestAborted))
        {
            await TryCloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "No autorizado");
            return;
        }

        // La conexión no puede vivir más que el token con el que se autenticó.
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        lifetime.CancelAfter(remaining);

        var client = new Client(socket, claims.Role == Roles.Admin);
        _clients[client.Id] = client;
        _logger.LogInformation("WebSocket conectado ({Role}). Conexiones activas: {Count}.", claims.Role, _clients.Count);

        client.Enqueue(Serialize(new { type = "ready", role = claims.Role }));
        var sending = SendLoopAsync(client, lifetime.Token);
        var receiving = ReceiveLoopAsync(client, lifetime.Token);

        try
        {
            await Task.WhenAny(sending, receiving);
        }
        finally
        {
            _clients.TryRemove(client.Id, out _);
            client.Complete();

            // Cierre iniciado por el cliente: se vacía la cola y se responde al cierre con cortesía.
            if (socket.State == WebSocketState.CloseReceived)
            {
                await Task.WhenAny(sending, Task.Delay(CloseTimeout, CancellationToken.None));
                await TryCloseAsync(socket, WebSocketCloseStatus.NormalClosure, "Hasta luego");
            }

            await lifetime.CancelAsync();
            await Task.WhenAll(sending, receiving);
            _logger.LogInformation("WebSocket desconectado. Conexiones activas: {Count}.", _clients.Count);
        }
    }

    private async Task<JwtClaims?> AuthenticateAsync(WebSocket socket, CancellationToken requestAborted)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        timeout.CancelAfter(AuthTimeout);

        try
        {
            var message = await ReceiveMessageAsync(socket, new byte[4096], timeout.Token);
            if (message is null)
            {
                return null;
            }

            using var json = JsonDocument.Parse(message);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String
                || type.GetString() != "auth"
                || !root.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return _jwt.Validate(token.GetString()).Claims;
        }
        catch (Exception exception) when (IsExpectedDisconnect(exception) || exception is JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Comprueba que el usuario del token siga existiendo. Se hace una sola vez por conexión, no en
    /// cada mensaje, así que cuesta una consulta por clave primaria.
    /// </summary>
    /// <remarks>
    /// Un JWT es válido hasta que expira aunque su usuario se haya eliminado. Sin esta comprobación,
    /// una sesión así seguía recibiendo datos en vivo y solo se descubría al intentar escribir
    /// (reconocer una alerta devolvía 401). Rechazarla al conectar hace que el cliente pida iniciar
    /// sesión de inmediato, y no en mitad de una acción.
    /// </remarks>
    private async Task<bool> UserExistsAsync(JwtClaims claims, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(claims.Subject, out var userId))
        {
            return false;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        var exists = await db.Users.AnyAsync(user => user.Id == userId, cancellationToken);
        if (!exists)
        {
            _logger.LogInformation("WebSocket rechazado: el usuario del token ya no existe.");
        }

        return exists;
    }

    private static async Task SendLoopAsync(Client client, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var payload in client.Outbox.ReadAllAsync(cancellationToken))
            {
                await client.Socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
            }
        }
        catch (Exception exception) when (IsExpectedDisconnect(exception))
        {
            // El cliente se fue o la conexión se canceló: termina el bucle sin más.
        }
    }

    private async Task ReceiveLoopAsync(Client client, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        try
        {
            while (await ReceiveMessageAsync(client.Socket, buffer, cancellationToken) is { } message)
            {
                if (IsPing(message))
                {
                    client.Enqueue(_pong);
                }
            }
        }
        catch (Exception exception) when (IsExpectedDisconnect(exception))
        {
            // Igual que en el envío: una desconexión no es un error.
        }
    }

    /// <summary>Lee un mensaje completo. Devuelve <c>null</c> si el cliente cerró o envió algo inaceptable.</summary>
    private static async Task<byte[]?> ReceiveMessageAsync(
        WebSocket socket, byte[] buffer, CancellationToken cancellationToken)
    {
        using var message = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
            if (result.MessageType != WebSocketMessageType.Text)
            {
                return null;
            }

            await message.WriteAsync(buffer.AsMemory(0, result.Count), cancellationToken);
            if (message.Length > MaxInboundMessageBytes)
            {
                return null;
            }

            if (result.EndOfMessage)
            {
                return message.ToArray();
            }
        }
    }

    private static bool IsPing(byte[] message)
    {
        try
        {
            using var json = JsonDocument.Parse(message);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("type", out var type)
                && type.ValueKind == JsonValueKind.String
                && type.GetString() == "ping";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task TryCloseAsync(WebSocket socket, WebSocketCloseStatus status, string description)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(CloseTimeout);
            await socket.CloseOutputAsync(status, description, timeout.Token);
        }
        catch (Exception exception) when (IsExpectedDisconnect(exception))
        {
            // Si ni siquiera se puede cerrar con cortesía, la conexión ya estaba perdida.
        }
    }

    private static bool IsExpectedDisconnect(Exception exception) =>
        exception is OperationCanceledException or WebSocketException or ObjectDisposedException or IOException;

    private byte[] Serialize<T>(T message) => JsonSerializer.SerializeToUtf8Bytes(message, _json);

    private sealed class Client(WebSocket socket, bool isAdmin)
    {
        private readonly Channel<byte[]> _outbox = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(OutboxCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            });

        public Guid Id { get; } = Guid.NewGuid();

        public WebSocket Socket { get; } = socket;

        public bool IsAdmin { get; } = isAdmin;

        public ChannelReader<byte[]> Outbox => _outbox.Reader;

        public void Enqueue(byte[] payload) => _outbox.Writer.TryWrite(payload);

        public void Complete() => _outbox.Writer.TryComplete();
    }
}

public static class RealtimeEndpoint
{
    public static IEndpointRouteBuilder MapRealtimeEndpoint(this IEndpointRouteBuilder app)
    {
        // Sin RequireAuthorization: el navegador no puede enviar cabeceras en el handshake de un
        // WebSocket, así que la autenticación se hace con el primer mensaje (ver RealtimeHub).
        app.Map("/ws", async (HttpContext context, RealtimeHub hub) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            await hub.RunAsync(socket, context.RequestAborted);
        }).ExcludeFromDescription();

        return app;
    }
}
