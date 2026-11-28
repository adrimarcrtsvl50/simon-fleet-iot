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

builder.Services
    .AddFleetSettings()
    .AddFleetDomain()
    .AddFleetPersistence()
    .AddFleetAuth()
    .AddFleetRealtimeAndPush()
    .AddFleetWeb();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseRateLimiter();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.MapScalarApiReference();
app.MapHealthChecks("/health");

app.MapAuthEndpoints();
app.MapTelemetryEndpoints();
app.MapVehicleEndpoints();
app.MapAlertEndpoints();
app.MapPushTokenEndpoints();
app.MapRealtimeEndpoint();

await app.InitializeDatabaseAsync();
await app.RunAsync();

/// <summary>Punto de entrada. Se declara parcial para que los tests de integración puedan arrancar la API.</summary>
public partial class Program;
