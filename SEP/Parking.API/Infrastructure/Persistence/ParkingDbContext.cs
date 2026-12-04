using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Parking.API.Domain.Entities;

namespace Parking.API.Infrastructure.Persistence;

public sealed class ParkingDbContext(DbContextOptions<ParkingDbContext> options)
    : IdentityDbContext<ParkingUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<ParkingOrder> ParkingOrders => Set<ParkingOrder>();
    public DbSet<ParkingSession> ParkingSessions => Set<ParkingSession>();
    public DbSet<ParkingVehicle> ParkingVehicles => Set<ParkingVehicle>();
    public DbSet<ParkingZone> ParkingZones => Set<ParkingZone>();
    public DbSet<Tariff> ParkingTariffs => Set<Tariff>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ParkingDbContext).Assembly);

        modelBuilder.Entity<ParkingUser>()
            .HasIndex(user => user.NormalizedEmail)
            .IsUnique()
            .HasDatabaseName("UX_AspNetUsers_NormalizedEmail")
            .HasFilter("[NormalizedEmail] IS NOT NULL");
    }
}
