using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.API.Domain.Entities;

namespace Parking.API.Infrastructure.Persistence.Configurations;

public sealed class ParkingOrderConfiguration : IEntityTypeConfiguration<ParkingOrder>
{
    public void Configure(EntityTypeBuilder<ParkingOrder> builder)
    {
        builder.ToTable("ParkingOrders", "parking", table =>
        {
            table.HasCheckConstraint(
                "CK_ParkingOrders_DurationMinutes_Positive", "[DurationMinutes] > 0");
            table.HasCheckConstraint(
                "CK_ParkingOrders_AmountMinor_Positive", "[AmountMinor] > 0");
            table.HasCheckConstraint(
                "CK_ParkingOrders_PaymentExpiry_AfterCreated",
                "[PaymentExpiresAtUtc] > [CreatedAtUtc]");
            table.HasCheckConstraint("CK_ParkingOrders_Kind", "[Kind] IN (1, 2)");
            table.HasCheckConstraint("CK_ParkingOrders_Status", "[Status] BETWEEN 1 AND 7");
            table.HasCheckConstraint(
                "CK_ParkingOrders_Currency_Uppercase",
                "LEN([Currency]) = 3 AND [Currency] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%'");
            table.HasCheckConstraint(
                "CK_ParkingOrders_IdempotencyKey_NotBlank",
                "LEN(LTRIM(RTRIM([IdempotencyKey]))) > 0");
            table.HasCheckConstraint(
                "CK_ParkingOrders_InitialOrExtension",
                "([Kind] = 1 AND [TargetSessionId] IS NULL AND [SourceSessionExpiresAtUtc] IS NULL) OR " +
                "([Kind] = 2 AND [TargetSessionId] IS NOT NULL AND [SourceSessionExpiresAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_ParkingOrders_AppliedAt_MatchesStatus",
                "([Status] = 3 AND [AppliedAtUtc] IS NOT NULL) OR " +
                "([Status] <> 3 AND [AppliedAtUtc] IS NULL)");
            table.HasCheckConstraint(
                "CK_ParkingOrders_PspInitializationStatus",
                "[PspInitializationState] IN (0, 1, 2, 3, 4, 5)");
            table.HasCheckConstraint(
                "CK_ParkingOrders_PspInitializationData",
                "([PspInitializationState] = 0 AND [PspMerchantId] IS NULL AND [PspMerchantTimestampUtc] IS NULL AND [PspTransactionId] IS NULL) OR " +
                "([PspInitializationState] <> 0 AND [PspMerchantId] IS NOT NULL AND [PspMerchantTimestampUtc] IS NOT NULL AND " +
                "(([PspInitializationState] = 4 AND [PspTransactionId] IS NOT NULL) OR " +
                "([PspInitializationState] <> 4 AND [PspTransactionId] IS NULL)))");
        });

        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).ValueGeneratedNever();

        builder.Property(order => order.UserId).IsRequired();
        builder.Property(order => order.VehicleId).IsRequired();
        builder.Property(order => order.ZoneId).IsRequired();
        builder.Property(order => order.LocationId);
        builder.Property(order => order.TariffId).IsRequired();

        builder.Property(order => order.Kind)
            .HasConversion<int>()
            .IsRequired();
        builder.Property(order => order.TargetSessionId);
        builder.Property(order => order.DurationMinutes)
            .HasColumnType("int")
            .IsRequired();
        builder.Property(order => order.AmountMinor)
            .HasColumnType("bigint")
            .IsRequired();
        builder.Property(order => order.Currency)
            .HasColumnType("varchar(3)")
            .HasMaxLength(3)
            .IsUnicode(false)
            .IsRequired();
        builder.Property(order => order.Status)
            .HasConversion<int>()
            .IsRequired();
        builder.Property(order => order.IdempotencyKey)
            .HasMaxLength(128)
            .IsUnicode(false)
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(order => order.CreatedAtUtc)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();
        builder.Property(order => order.PaymentExpiresAtUtc)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();
        builder.Property(order => order.SourceSessionExpiresAtUtc)
            .HasColumnType("datetimeoffset(7)");
        builder.Property(order => order.AppliedAtUtc)
            .HasColumnType("datetimeoffset(7)");
        builder.Property(order => order.PspInitializationState)
            .HasConversion<int>()
            .IsRequired();
        builder.Property(order => order.PspMerchantId);
        builder.Property(order => order.PspMerchantTimestampUtc)
            .HasColumnType("datetimeoffset(7)");
        builder.Property(order => order.PspTransactionId);
        builder.Property(order => order.RowVersion)
            .IsRowVersion();

        builder.HasIndex(order => new { order.UserId, order.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("UX_ParkingOrders_UserId_IdempotencyKey");

        builder.HasIndex(order => order.TargetSessionId)
            .HasDatabaseName("IX_ParkingOrders_TargetSessionId");

        builder.HasIndex(order => order.PspTransactionId)
            .IsUnique()
            .HasFilter("[PspTransactionId] IS NOT NULL")
            .HasDatabaseName("UX_ParkingOrders_PspTransactionId");

        builder.HasOne<ParkingSession>()
            .WithMany()
            .HasForeignKey(order => order.TargetSessionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
