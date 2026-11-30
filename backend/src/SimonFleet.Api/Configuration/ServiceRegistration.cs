using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SimonFleet.Api.Auth;
using SimonFleet.Api.Data;
using SimonFleet.Api.Push;
using SimonFleet.Api.Realtime;
using SimonFleet.Api.Telemetry;
using SimonFleet.Core.Auth;
using SimonFleet.Core.Fuel;

namespace SimonFleet.Api.Configuration;

/// <summary>
/// Registro de dependencias, agrupado por responsabilidad. Toda la configuración se resuelve de forma
/// diferida (patrón Options): nada se lee al construir el contenedor, de modo que los tests de
/// integración pueden sustituirla sin tocar este código.
/// </summary>
public static class ServiceRegistration
{
    public static IServiceCollection AddFleetSettings(this IServiceCollection services)
    {
        services.AddOptions<JwtSettings>().BindConfiguration(JwtSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<IngestSettings>().BindConfiguration(IngestSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<AuthSettings>().BindConfiguration(AuthSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PushSettings>().BindConfiguration(PushSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<DatabaseSettings>().BindConfiguration(DatabaseSettings.Section);
        services.AddOptions<SeedSettings>().BindConfiguration(SeedSettings.Section);
        services.AddOptions<CorsSettings>().BindConfiguration(CorsSettings.Section);
        services.AddOptions<FuelPredictorOptions>().BindConfiguration("FuelPrediction");

        services.AddSingleton(TimeProvider.System);
        return services;
    }

    public static IServiceCollection AddFleetDomain(this IServiceCollection services)
    {
        // Servicios puros del dominio (SimonFleet.Core). Son singletons porque no guardan estado.
        services.AddSingleton(provider => new JwtService(
            provider.GetRequiredService<IOptions<JwtSettings>>().Value.ToJwtOptions(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<FuelPredictorOptions>>().Value);
        services.AddSingleton<FuelPredictor>();
        services.AddSingleton<LowFuelAlertPolicy>();

        services.AddScoped<TelemetryIngestionService>();
        return services;
    }

    public static IServiceCollection AddFleetPersistence(this IServiceCollection services)
    {
        services.AddDbContext<FleetDbContext>((provider, options) => options
            .UseNpgsql(
                provider.GetRequiredService<IConfiguration>().GetConnectionString("Fleet"),
                npgsql => npgsql.EnableRetryOnFailure(maxRetryCount: 5))
            .UseSnakeCaseNamingConvention());

        services.AddHealthChecks().AddDbContextCheck<FleetDbContext>("postgres");
        return services;
    }

    public static IServiceCollection AddFleetAuth(this IServiceCollection services)
    {
        services.AddAuthentication(AuthSchemes.Jwt)
            .AddScheme<AuthenticationSchemeOptions, ManualJwtAuthenticationHandler>(AuthSchemes.Jwt, null)
            .AddScheme<AuthenticationSchemeOptions, DeviceKeyAuthenticationHandler>(AuthSchemes.DeviceKey, null);

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.AdminOnly, policy => policy.RequireRole(Roles.Admin))
            .AddPolicy(Policies.Device, policy => policy
                .AddAuthenticationSchemes(AuthSchemes.DeviceKey)
                .RequireAuthenticatedUser());

        // Freno a la fuerza bruta: ventana fija por IP sobre el endpoint de login.
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(AuthEndpoints.LoginRateLimitPolicy, context =>
            {
                var settings = context.RequestServices.GetRequiredService<IOptions<AuthSettings>>().Value;
                var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = settings.LoginAttemptsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
        });

        return services;
    }

    public static IServiceCollection AddFleetRealtimeAndPush(this IServiceCollection services)
    {
        services.AddSingleton<RealtimeHub>();
        services.AddSingleton<IRealtimePublisher>(provider => provider.GetRequiredService<RealtimeHub>());

        services.AddHttpClient(ExpoPushDispatcher.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<ExpoPushDispatcher>();
        services.AddSingleton<IPushNotifier>(provider => provider.GetRequiredService<ExpoPushDispatcher>());
        services.AddHostedService(provider => provider.GetRequiredService<ExpoPushDispatcher>());
        return services;
    }

    public static IServiceCollection AddFleetWeb(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(json =>
        {
            // Los enums viajan como texto ("warning", "critical") y un JSON al que le falten campos
            // obligatorios se rechaza con 400 en lugar de rellenarse con ceros.
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
            json.SerializerOptions.RespectRequiredConstructorParameters = true;
            json.SerializerOptions.RespectNullableAnnotations = true;
        });
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

        services.AddProblemDetails();
        services.AddOpenApi(OpenApiDocumentation.Configure);

        services.AddCors();
        services.AddOptions<CorsOptions>().Configure<IOptions<CorsSettings>>((cors, settings) =>
            cors.AddDefaultPolicy(policy => policy
                .WithOrigins(settings.Value.AllowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()));

        return services;
    }
}
