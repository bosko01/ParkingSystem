using Microsoft.EntityFrameworkCore;
using Parking.API.Domain.Entities;

namespace Parking.API.Infrastructure.Persistence;

public sealed class ParkingDbContext(DbContextOptions<ParkingDbContext> options)
    : DbContext(options)
{
    public DbSet<ParkingOrder> ParkingOrders => Set<ParkingOrder>();
    public DbSet<ParkingSession> ParkingSessions => Set<ParkingSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ParkingDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
