using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.API.Domain.Entities;

namespace Parking.API.Infrastructure.Persistence.Configurations;

public sealed class ParkingZoneConfiguration : IEntityTypeConfiguration<ParkingZone>
{
    public static readonly Guid DevelopmentZoneId =
        Guid.Parse("d0000000-0000-4000-8000-000000000001");

    public static readonly Guid DevelopmentTariffId =
        Guid.Parse("d0000000-0000-4000-8000-000000000101");

    public static readonly Guid SecondaryDevelopmentZoneId =
        Guid.Parse("d0000000-0000-4000-8000-000000000002");

    public static readonly Guid SecondaryDevelopmentTariffId =
        Guid.Parse("d0000000-0000-4000-8000-000000000102");

    public void Configure(EntityTypeBuilder<ParkingZone> builder)
    {
        builder.ToTable("ParkingZones", "parking", table =>
        {
            table.HasCheckConstraint(
                "CK_ParkingZones_DurationRange",
                "[MinimumDurationMinutes] > 0 AND [MaximumDurationMinutes] >= [MinimumDurationMinutes]");
        });

        builder.HasKey(zone => zone.Id);
        builder.Property(zone => zone.Id).ValueGeneratedNever();
        builder.Property(zone => zone.Code).HasMaxLength(32).IsRequired();
        builder.Property(zone => zone.Name).HasMaxLength(100).IsRequired();
        builder.Property(zone => zone.MinimumDurationMinutes).IsRequired();
        builder.Property(zone => zone.MaximumDurationMinutes).IsRequired();
        builder.Property(zone => zone.IsActive).IsRequired();

        builder.HasIndex(zone => zone.Code)
            .IsUnique()
            .HasDatabaseName("UX_ParkingZones_Code");

        builder.HasData(
            new
            {
                Id = DevelopmentZoneId,
                Code = "CENTAR",
                Name = "Centar",
                MinimumDurationMinutes = 15,
                MaximumDurationMinutes = 240,
                IsActive = true
            },
            new
            {
                Id = SecondaryDevelopmentZoneId,
                Code = "NOVI-BEOGRAD",
                Name = "Novi Beograd",
                MinimumDurationMinutes = 15,
                MaximumDurationMinutes = 360,
                IsActive = true
            });
    }
}
