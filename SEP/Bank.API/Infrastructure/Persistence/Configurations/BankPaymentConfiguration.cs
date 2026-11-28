using Bank.API.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bank.API.Infrastructure.Persistence.Configurations;

public sealed class BankPaymentConfiguration : IEntityTypeConfiguration<BankPayment>
{
    public void Configure(EntityTypeBuilder<BankPayment> builder)
    {
        builder.ToTable("BankPayments", "bank", table =>
        {
            table.HasCheckConstraint("CK_BankPayments_Amount_Positive", "[AmountMinor] > 0");
            table.HasCheckConstraint("CK_BankPayments_Status", "[Status] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_BankPayments_DeclineReason",
                "[DeclineReason] IS NULL OR [DeclineReason] IN (1, 2, 3, 4, 5)");
            table.HasCheckConstraint(
                "CK_BankPayments_Status_DeclineReason",
                "([Status] = 1 AND [DeclineReason] IS NULL) OR " +
                "([Status] = 2 AND [DeclineReason] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_BankPayments_AccountCardPair",
                "([BankAccountId] IS NULL AND [BankCardId] IS NULL) OR " +
                "([BankAccountId] IS NOT NULL AND [BankCardId] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_BankPayments_Currency", "[Currency] LIKE '[A-Z][A-Z][A-Z]'");
            table.HasCheckConstraint(
                "CK_BankPayments_ProcessedAfterCreated", "[ProcessedAtUtc] >= [CreatedAtUtc]");
        });

        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Id).ValueGeneratedNever();
        builder.Property(payment => payment.PspTransactionId).IsRequired();
        builder.Property(payment => payment.BankAccountId);
        builder.Property(payment => payment.BankCardId);
        builder.Property(payment => payment.AmountMinor)
            .HasColumnType("bigint")
            .IsRequired();
        builder.Property(payment => payment.Currency)
            .HasColumnType("varchar(3)")
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.Status)
            .HasConversion<int>()
            .IsRequired();
        builder.Property(payment => payment.DeclineReason)
            .HasConversion<int?>();
        builder.Property(payment => payment.RequestFingerprint)
            .HasColumnType("char(64)")
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.CreatedAtUtc)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();
        builder.Property(payment => payment.ProcessedAtUtc)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();

        builder.HasIndex(payment => payment.PspTransactionId)
            .IsUnique()
            .HasDatabaseName("UX_BankPayments_PspTransactionId");
        builder.HasIndex(payment => payment.BankAccountId)
            .HasDatabaseName("IX_BankPayments_BankAccountId");
        builder.HasIndex(payment => payment.BankCardId)
            .HasDatabaseName("IX_BankPayments_BankCardId");

        builder.HasOne<BankAccount>()
            .WithMany()
            .HasForeignKey(payment => payment.BankAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BankCard>()
            .WithMany()
            .HasForeignKey(payment => payment.BankCardId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
