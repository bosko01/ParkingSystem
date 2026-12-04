using Microsoft.EntityFrameworkCore;
using PSP.API.Domain.Entities;

namespace PSP.API.Infrastructure.Persistence;

public sealed class PspDbContext(DbContextOptions<PspDbContext> options) : DbContext(options)
{
    public DbSet<Merchant> Merchants => Set<Merchant>();
    public DbSet<PspPayment> PspPayments => Set<PspPayment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PspDbContext).Assembly);
    }
}
