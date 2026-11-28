using Microsoft.EntityFrameworkCore;
using SimonFleet.Api.Data.Entities;

namespace SimonFleet.Api.Data;

public sealed class FleetDbContext(DbContextOptions<FleetDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<VehicleState> VehicleStates => Set<VehicleState>();

    public DbSet<TelemetryReading> TelemetryReadings => Set<TelemetryReading>();

    public DbSet<Alert> Alerts => Set<Alert>();

    public DbSet<PushToken> PushTokens => Set<PushToken>();

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        NormalizeTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        NormalizeTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <summary>
    /// Deja las fechas tal como las guarda PostgreSQL (UTC, precisión de microsegundos) antes de
    /// persistir. Así el valor que devuelve la API justo después de guardar es idéntico al que
    /// devolverá al releerlo, algo de lo que dependen los clientes para sincronizar por fechas.
    /// </summary>
    private void NormalizeTimestamps()
    {
        const long TicksPerMicrosecond = 10;

        var changedValues = ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified)
            .SelectMany(entry => entry.Properties)
            .Where(property => property.CurrentValue is DateTimeOffset);

        foreach (var property in changedValues)
        {
            var utc = ((DateTimeOffset)property.CurrentValue!).ToUniversalTime();
            property.CurrentValue = new DateTimeOffset(utc.Ticks - utc.Ticks % TicksPerMicrosecond, TimeSpan.Zero);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(user =>
        {
            user.ToTable("users");
            user.Property(u => u.Email).HasMaxLength(254);
            user.Property(u => u.Role).HasMaxLength(16);
            user.HasIndex(u => u.Email).IsUnique();
        });

        modelBuilder.Entity<Vehicle>(vehicle =>
        {
            vehicle.ToTable("vehicles");
            vehicle.Property(v => v.DeviceId).HasMaxLength(64);
            vehicle.Property(v => v.Plate).HasMaxLength(16);
            vehicle.Property(v => v.Name).HasMaxLength(100);
            vehicle.HasIndex(v => v.DeviceId).IsUnique();
            vehicle.HasOne(v => v.State)
                .WithOne()
                .HasForeignKey<VehicleState>(s => s.VehicleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VehicleState>(state =>
        {
            state.ToTable("vehicle_states");
            state.HasKey(s => s.VehicleId);
            state.Property(s => s.FuelStatus).HasConversion<string>().HasMaxLength(32);
        });

        modelBuilder.Entity<TelemetryReading>(reading =>
        {
            reading.ToTable("telemetry_readings");
            reading.HasOne<Vehicle>()
                .WithMany()
                .HasForeignKey(r => r.VehicleId)
                .OnDelete(DeleteBehavior.Cascade);

            // Un solo índice cubre dos necesidades: la idempotencia de la ingesta (no puede haber dos
            // lecturas del mismo vehículo en el mismo instante) y las consultas «últimas lecturas de X».
            reading.HasIndex(r => new { r.VehicleId, r.RecordedAt })
                .IsUnique()
                .IsDescending(false, true);
        });

        modelBuilder.Entity<Alert>(alert =>
        {
            alert.ToTable("alerts");
            alert.Property(a => a.Type).HasConversion<string>().HasMaxLength(32);
            alert.Property(a => a.Severity).HasConversion<string>().HasMaxLength(16);
            alert.Property(a => a.Message).HasMaxLength(300);
            alert.HasOne(a => a.Vehicle)
                .WithMany()
                .HasForeignKey(a => a.VehicleId)
                .OnDelete(DeleteBehavior.Cascade);
            alert.HasOne<User>()
                .WithMany()
                .HasForeignKey(a => a.AcknowledgedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            // Garantía a nivel de base de datos: como mucho una alerta sin resolver por vehículo y tipo.
            alert.HasIndex(a => new { a.VehicleId, a.Type })
                .IsUnique()
                .HasFilter("resolved_at IS NULL");
            alert.HasIndex(a => a.UpdatedAt);
        });

        modelBuilder.Entity<PushToken>(token =>
        {
            token.ToTable("push_tokens");
            token.Property(t => t.Token).HasMaxLength(200);
            token.HasIndex(t => t.Token).IsUnique();
            token.HasOne<User>()
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
