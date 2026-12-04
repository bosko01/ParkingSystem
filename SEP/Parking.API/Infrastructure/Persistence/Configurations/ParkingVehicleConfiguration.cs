using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.API.Domain.Entities;

namespace Parking.API.Infrastructure.Persistence.Configurations;

public sealed class ParkingVehicleConfiguration : IEntityTypeConfiguration<ParkingVehicle>
{
    public void Configure(EntityTypeBuilder<ParkingVehicle> builder)
    {
        builder.ToTable("ParkingVehicles", "parking", table =>
        {
            table.HasCheckConstraint(
                "CK_ParkingVehicles_LicensePlate_NotBlank",
                "LEN(LTRIM(RTRIM([LicensePlate]))) > 0");
        });

        builder.HasKey(vehicle => vehicle.Id);
        builder.Property(vehicle => vehicle.Id).ValueGeneratedNever();
        builder.Property(vehicle => vehicle.UserId).IsRequired();
        builder.Property(vehicle => vehicle.LicensePlate)
            .HasMaxLength(15)
            .IsUnicode(false)
            .UseCollation("Latin1_General_100_CI_AS")
            .IsRequired();
        builder.Property(vehicle => vehicle.CreatedAtUtc)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();
        builder.Property(vehicle => vehicle.IsActive).IsRequired();

        builder.HasIndex(vehicle => new { vehicle.UserId, vehicle.LicensePlate })
            .IsUnique()
            .HasDatabaseName("UX_ParkingVehicles_UserId_LicensePlate");

        builder.HasOne<ParkingUser>()
            .WithMany()
            .HasForeignKey(vehicle => vehicle.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
