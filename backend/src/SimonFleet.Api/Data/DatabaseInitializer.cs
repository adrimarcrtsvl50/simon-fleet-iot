using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SimonFleet.Api.Configuration;
using SimonFleet.Api.Data.Entities;
using SimonFleet.Core.Auth;

namespace SimonFleet.Api.Data;

/// <summary>Aplica migraciones y carga los datos de demostración al arrancar, según la configuración.</summary>
public static class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<FleetDbContext>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseInitializer));

        if (services.GetRequiredService<IOptions<DatabaseSettings>>().Value.MigrateOnStartup)
        {
            await db.Database.MigrateAsync();
            logger.LogInformation("Migraciones aplicadas.");
        }

        var seed = services.GetRequiredService<IOptions<SeedSettings>>().Value;
        if (seed.Enabled)
        {
            await SeedAsync(db, seed, services.GetRequiredService<TimeProvider>(), logger);
        }
    }

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    /// <summary>Idempotente: solo inserta los usuarios y vehículos que todavía no existen.</summary>
    private static async Task SeedAsync(FleetDbContext db, SeedSettings seed, TimeProvider time, ILogger logger)
    {
        var existingEmails = await db.Users.Select(u => u.Email).ToListAsync();
        foreach (var user in seed.Users.Where(u => !existingEmails.Contains(NormalizeEmail(u.Email))))
        {
            if (!Roles.IsValid(user.Role))
            {
                throw new InvalidOperationException($"Seed: rol desconocido '{user.Role}' para {user.Email}.");
            }

            db.Users.Add(new User
            {
                Id = Guid.CreateVersion7(),
                Email = NormalizeEmail(user.Email),
                PasswordHash = PasswordHasher.Hash(user.Password),
                Role = user.Role,
                CreatedAt = time.GetUtcNow(),
            });
        }

        var existingDevices = await db.Vehicles.Select(v => v.DeviceId).ToListAsync();
        foreach (var vehicle in seed.Vehicles.Where(v => !existingDevices.Contains(v.DeviceId)))
        {
            db.Vehicles.Add(new Vehicle
            {
                Id = Guid.CreateVersion7(),
                DeviceId = vehicle.DeviceId,
                Plate = vehicle.Plate,
                Name = vehicle.Name,
                TankCapacityLiters = vehicle.TankCapacityLiters,
            });
        }

        var inserted = await db.SaveChangesAsync();
        if (inserted > 0)
        {
            logger.LogInformation("Datos de demostración cargados ({Count} registros).", inserted);
        }
    }
}
