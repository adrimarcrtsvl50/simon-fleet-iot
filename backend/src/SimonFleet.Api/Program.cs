using Scalar.AspNetCore;
using SimonFleet.Api.Alerts;
using SimonFleet.Api.Auth;
using SimonFleet.Api.Configuration;
using SimonFleet.Api.Data;
using SimonFleet.Api.Push;
using SimonFleet.Api.Realtime;
using SimonFleet.Api.Telemetry;
using SimonFleet.Api.Vehicles;

var builder = WebApplication.CreateBuilder(args);

// Registro por capas: configuración, dominio puro, PostgreSQL, JWT + clave de dispositivo,
// WebSocket/push y CORS/JSON. El detalle está en Configuration/ServiceRegistration.cs.
builder.Services
    .AddFleetSettings()
    .AddFleetDomain()
    .AddFleetPersistence()
    .AddFleetAuth()
    .AddFleetRealtimeAndPush()
    .AddFleetWeb();

var app = builder.Build();

// Errores no controlados → ProblemDetails, en lugar de una página HTML.
app.UseExceptionHandler();
// 404 y demás códigos sin cuerpo también salen como ProblemDetails.
app.UseStatusCodePages();
// Orígenes permitidos (el panel web). El WebSocket usa el mismo origen.
app.UseCors();
// Límite de intentos de login por IP (política "login").
app.UseRateLimiter();
// El handshake de /ws necesita esto antes de autenticación.
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
// ManualJwt lee Authorization: Bearer. DeviceKey lee X-Device-Key. Son esquemas distintos.
app.UseAuthentication();
app.UseAuthorization();

// Documentación interactiva (Scalar) a partir del OpenAPI generado.
app.MapOpenApi();
app.MapScalarApiReference();
// Docker y el balanceador consultan esto para saber si la API y Postgres responden.
app.MapHealthChecks("/health");

app.MapAuthEndpoints();       // POST /api/auth/login, GET /api/auth/me
app.MapTelemetryEndpoints();  // POST /api/telemetry y /batch (solo dispositivos)
app.MapVehicleEndpoints();    // GET /api/vehicles y el histórico
app.MapAlertEndpoints();      // GET /api/alerts y POST .../ack (solo admin)
app.MapPushTokenEndpoints();  // registro del token Expo del móvil
app.MapRealtimeEndpoint();    // GET /ws  (el token va en el primer mensaje, no en la URL)

// Aplica migraciones y, si la base está vacía, crea usuarios y vehículos de demostración.
await app.InitializeDatabaseAsync();
await app.RunAsync();
