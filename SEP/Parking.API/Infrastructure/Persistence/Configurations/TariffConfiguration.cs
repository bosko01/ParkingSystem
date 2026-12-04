using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.API.Domain.Entities;

namespace Parking.API.Infrastructure.Persistence.Configurations;

public sealed class TariffConfiguration : IEntityTypeConfiguration<Tariff>
{
    public void Configure(EntityTypeBuilder<Tariff> builder)
    {
        builder.ToTable("ParkingTariffs", "parking", table =>
        {
            table.HasCheckConstraint(
                "CK_ParkingTariffs_PricePerMinute_Positive", "[PricePerMinuteMinor] > 0");
            table.HasCheckConstraint(
                "CK_ParkingTariffs_DurationRange",
                "[MinimumDurationMinutes] > 0 AND [MaximumDurationMinutes] >= [MinimumDurationMinutes]");
            table.HasCheckConstraint(
                "CK_ParkingTariffs_Currency_Uppercase",
                "LEN([Currency]) = 3 AND [Currency] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%'");
        });

        builder.HasKey(tariff => tariff.Id);
        builder.Property(tariff => tariff.Id).ValueGeneratedNever();
        builder.Property(tariff => tariff.ZoneId).IsRequired();
        builder.Property(tariff => tariff.Code).HasMaxLength(32).IsRequired();
        builder.Property(tariff => tariff.Name).HasMaxLength(100).IsRequired();
        builder.Property(tariff => tariff.PricePerMinuteMinor)
            .HasColumnType("bigint")
            .IsRequired();
        builder.Property(tariff => tariff.Currency)
            .HasColumnType("varchar(3)")
            .HasMaxLength(3)
            .IsUnicode(false)
            .IsRequired();
        builder.Property(tariff => tariff.MinimumDurationMinutes).IsRequired();
        builder.Property(tariff => tariff.MaximumDurationMinutes).IsRequired();
        builder.Property(tariff => tariff.IsActive).IsRequired();

        builder.HasIndex(tariff => new { tariff.ZoneId, tariff.Code })
            .IsUnique()
            .HasDatabaseName("UX_ParkingTariffs_ZoneId_Code");

        builder.HasOne<ParkingZone>()
            .WithMany()
            .HasForeignKey(tariff => tariff.ZoneId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasData(
            new
            {
                Id = ParkingZoneConfiguration.DevelopmentTariffId,
                ZoneId = ParkingZoneConfiguration.DevelopmentZoneId,
                Code = "CENTAR-STANDARD",
                Name = "Standard",
                PricePerMinuteMinor = 500L,
                Currency = "RSD",
                MinimumDurationMinutes = 15,
                MaximumDurationMinutes = 180,
                IsActive = true
            },
            new
            {
                Id = ParkingZoneConfiguration.SecondaryDevelopmentTariffId,
                ZoneId = ParkingZoneConfiguration.SecondaryDevelopmentZoneId,
                Code = "NOVI-BEOGRAD-STANDARD",
                Name = "Standard",
                PricePerMinuteMinor = 300L,
                Currency = "RSD",
                MinimumDurationMinutes = 15,
                MaximumDurationMinutes = 360,
                IsActive = true
            });
    }
}
