using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PSP.API.Domain.Entities;

namespace PSP.API.Infrastructure.Persistence.Configurations;

public sealed class PspPaymentConfiguration : IEntityTypeConfiguration<PspPayment>
{
    public void Configure(EntityTypeBuilder<PspPayment> builder)
    {
        builder.ToTable("PspPayments", "psp", table =>
        {
            table.HasCheckConstraint("CK_PspPayments_Amount_Positive", "[AmountMinor] > 0");
            table.HasCheckConstraint("CK_PspPayments_Status", "[Status] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_PspPayments_Currency_Uppercase",
                "LEN([Currency]) = 3 AND [Currency] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%' ");
            table.HasCheckConstraint(
                "CK_PspPayments_Expiry_AfterCreated", "[PaymentExpiresAtUtc] > [CreatedAtUtc]");
            table.HasCheckConstraint(
                "CK_PspPayments_HashFormats",
                "LEN([RequestFingerprint]) = 64 AND LEN([CheckoutTokenHash]) = 64");
        });

        builder.HasKey(payment => payment.PspTransactionId);
        builder.Property(payment => payment.PspTransactionId).ValueGeneratedNever();
        builder.Property(payment => payment.MerchantId).IsRequired();
        builder.Property(payment => payment.MerchantOrderId)
            .HasColumnType("varchar(64)")
            .HasMaxLength(64)
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.AmountMinor).HasColumnType("bigint").IsRequired();
        builder.Property(payment => payment.Currency)
            .HasColumnType("varchar(3)")
            .HasMaxLength(3)
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.MerchantTimestampUtc).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(payment => payment.CreatedAtUtc).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(payment => payment.PaymentExpiresAtUtc).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(payment => payment.Status).HasConversion<int>().IsRequired();
        builder.Property(payment => payment.RequestFingerprint)
            .HasColumnType("char(64)")
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.CheckoutTokenHash)
            .HasColumnType("char(64)")
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.SuccessUrl).HasMaxLength(2048).IsRequired();
        builder.Property(payment => payment.FailedUrl).HasMaxLength(2048).IsRequired();
        builder.Property(payment => payment.ErrorUrl).HasMaxLength(2048).IsRequired();
        builder.Property(payment => payment.BankPaymentId);
        builder.Property(payment => payment.BankPaymentUrl).HasMaxLength(2048);

        builder.HasIndex(payment => new { payment.MerchantId, payment.MerchantOrderId })
            .IsUnique()
            .HasDatabaseName("UX_PspPayments_MerchantId_MerchantOrderId");
        builder.HasIndex(payment => payment.CheckoutTokenHash)
            .IsUnique()
            .HasDatabaseName("UX_PspPayments_CheckoutTokenHash");
        builder.HasIndex(payment => payment.MerchantId)
            .HasDatabaseName("IX_PspPayments_MerchantId");

        builder.HasOne(payment => payment.Merchant)
            .WithMany()
            .HasForeignKey(payment => payment.MerchantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
