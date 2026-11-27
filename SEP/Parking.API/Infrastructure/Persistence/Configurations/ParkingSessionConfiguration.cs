using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.API.Domain.Entities;

namespace Parking.API.Infrastructure.Persistence.Configurations;

public sealed class ParkingSessionConfiguration : IEntityTypeConfiguration<ParkingSession>
{
    public void Configure(EntityTypeBuilder<ParkingSession> builder)
    {
        builder.ToTable("ParkingSessions", "parking", table =>
        {
            table.HasCheckConstraint(
                "CK_ParkingSessions_Expiry_AfterStart", "[ExpiresAtUtc] > [StartsAtUtc]");
            table.HasCheckConstraint(
                "CK_ParkingSessions_ExtensionCount_NonNegative", "[ExtensionCount] >= 0");
            table.HasCheckConstraint("CK_ParkingSessions_Status", "[Status] IN (1, 2)");
        });

        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).ValueGeneratedNever();

        builder.Property(session => session.InitialOrderId).IsRequired();
        builder.Property(session => session.UserId).IsRequired();
        builder.Property(session => session.VehicleId).IsRequired();
        builder.Property(session => session.ZoneId).IsRequired();
        builder.Property(session => session.LocationId);
        builder.Property(session => session.StartsAtUtc)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();
        builder.Property(session => session.ExpiresAtUtc)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();
        builder.Property(session => session.Status)
            .HasConversion<int>()
            .IsRequired();
        builder.Property(session => session.ExtensionCount)
            .HasColumnType("int")
            .IsRequired();
        builder.Property(session => session.RowVersion)
            .IsRowVersion();

        builder.HasIndex(session => session.InitialOrderId)
            .IsUnique()
            .HasDatabaseName("UX_ParkingSessions_InitialOrderId");

        builder.HasOne<ParkingOrder>()
            .WithOne()
            .HasForeignKey<ParkingSession>(session => session.InitialOrderId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
