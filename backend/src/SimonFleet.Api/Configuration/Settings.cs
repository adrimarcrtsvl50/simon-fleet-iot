using System.ComponentModel.DataAnnotations;
using SimonFleet.Core.Auth;

namespace SimonFleet.Api.Configuration;

public sealed class JwtSettings
{
    public const string Section = "Jwt";

    [Required, MinLength(32, ErrorMessage = "Jwt:Secret debe tener al menos 32 caracteres.")]
    public string Secret { get; set; } = string.Empty;

    [Required]
    public string Issuer { get; set; } = "simon-fleet";

    [Required]
    public string Audience { get; set; } = "simon-fleet-clients";

    [Range(1, 1440)]
    public int LifetimeMinutes { get; set; } = 60;

    public JwtOptions ToJwtOptions() => new()
    {
        Secret = Secret,
        Issuer = Issuer,
        Audience = Audience,
        Lifetime = TimeSpan.FromMinutes(LifetimeMinutes),
    };
}

public sealed class AuthSettings
{
    public const string Section = "Auth";

    /// <summary>Intentos de login permitidos por minuto y por IP.</summary>
    [Range(1, 10_000)]
    public int LoginAttemptsPerMinute { get; set; } = 10;
}

public sealed class IngestSettings
{
    public const string Section = "Ingest";

    /// <summary>Clave compartida con la que los dispositivos se autentican al enviar telemetría.</summary>
    [Required, MinLength(16, ErrorMessage = "Ingest:DeviceKey debe tener al menos 16 caracteres.")]
    public string DeviceKey { get; set; } = string.Empty;

    [Range(1, 5_000)]
    public int MaxBatchSize { get; set; } = 1_000;
}

public sealed class DatabaseSettings
{
    public const string Section = "Database";

    /// <summary>Aplica las migraciones pendientes al arrancar (desarrollo y demo).</summary>
    public bool MigrateOnStartup { get; set; }
}

public sealed class SeedSettings
{
    public const string Section = "Seed";

    public bool Enabled { get; set; }

    public List<SeedUser> Users { get; set; } = [];

    public List<SeedVehicle> Vehicles { get; set; } = [];
}

public sealed class SeedUser
{
    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string Role { get; set; } = Roles.User;
}

public sealed class SeedVehicle
{
    public string DeviceId { get; set; } = string.Empty;

    public string Plate { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public double TankCapacityLiters { get; set; }
}

public sealed class CorsSettings
{
    public const string Section = "Cors";

    public string[] AllowedOrigins { get; set; } = [];
}

public sealed class PushSettings
{
    public const string Section = "Push";

    public bool Enabled { get; set; } = true;

    [Required, Url]
    public string ExpoEndpoint { get; set; } = "https://exp.host/--/api/v2/push/send";
}
