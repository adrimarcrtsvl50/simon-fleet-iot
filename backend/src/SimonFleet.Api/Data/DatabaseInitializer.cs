using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SimonFleet.Api.Configuration;
using SimonFleet.Api.Data.Entities;
using SimonFleet.Core.Auth;

namespace SimonFleet.Api.Data;

/// <summary>Aplica migraciones y carga los datos de demostración al arrancar, según la configuración.</summary>
public static class DatabaseInitializer
{
    private const string SeedUserNamespace = "simon-fleet:seed-user:";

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

    /// <summary>
    /// Identificador estable de un usuario de demostración: el mismo correo produce siempre el mismo
    /// <see cref="Guid"/>, en cualquier base de datos.
    /// </summary>
    /// <remarks>
    /// Con un identificador aleatorio, recrear la base de datos (<c>docker compose down -v</c>) dejaba
    /// huérfanas las sesiones abiertas: el token seguía siendo válido, pero su <c>sub</c> apuntaba a un
    /// usuario que ya no existía y la primera escritura devolvía 401. Derivarlo del correo hace que el
    /// usuario renazca con su identificador y la sesión siga sirviendo.
    /// </remarks>
    public static Guid SeedUserId(string email)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(SeedUserNamespace + NormalizeEmail(email)), hash);

        // UUID versión 8 (RFC 9562, contenido definido por la aplicación): se fijan versión y variante.
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }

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
                Id = SeedUserId(user.Email),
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
