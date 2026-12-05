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
            table.HasCheckConstraint("CK_BankPayments_Status", "[Status] IN (1, 2, 3)");
            table.HasCheckConstraint(
                "CK_BankPayments_DeclineReason",
                "[DeclineReason] IS NULL OR [DeclineReason] IN (1, 2, 3, 4, 5, 6, 7)");
            table.HasCheckConstraint(
                "CK_BankPayments_Status_Outcome",
                "([Status] = 3 AND [DeclineReason] IS NULL AND [BankAccountId] IS NULL AND " +
                "[BankCardId] IS NULL AND [GlobalTransactionId] IS NULL AND " +
                "[AcquirerTimestampUtc] IS NULL AND [ProcessedAtUtc] IS NULL) OR " +
                "([Status] = 1 AND [DeclineReason] IS NULL AND [BankAccountId] IS NOT NULL AND " +
                "[BankCardId] IS NOT NULL AND " +
                "(([MerchantId] = '!LEGACY!' AND [GlobalTransactionId] IS NULL) OR " +
                "([MerchantId] <> '!LEGACY!' AND [GlobalTransactionId] IS NOT NULL)) AND " +
                "[AcquirerTimestampUtc] IS NOT NULL AND [ProcessedAtUtc] IS NOT NULL) OR " +
                "([Status] = 2 AND [DeclineReason] IS NOT NULL AND [AcquirerTimestampUtc] IS NULL AND " +
                "[ProcessedAtUtc] IS NOT NULL AND " +
                "(([MerchantId] = '!LEGACY!' AND [GlobalTransactionId] IS NULL) OR " +
                "([MerchantId] <> '!LEGACY!' AND [GlobalTransactionId] IS NOT NULL)) AND " +
                "(([BankAccountId] IS NULL AND [BankCardId] IS NULL) OR " +
                "([BankAccountId] IS NOT NULL AND [BankCardId] IS NOT NULL)))");
            table.HasCheckConstraint(
                "CK_BankPayments_AccountCardPair",
                "([BankAccountId] IS NULL AND [BankCardId] IS NULL) OR " +
                "([BankAccountId] IS NOT NULL AND [BankCardId] IS NOT NULL)");
            table.HasCheckConstraint("CK_BankPayments_Currency", "[Currency] LIKE '[A-Z][A-Z][A-Z]'");
            table.HasCheckConstraint("CK_BankPayments_FormExpiry", "[FormExpiresAtUtc] <= [PaymentExpiresAtUtc]");
            table.HasCheckConstraint(
                "CK_BankPayments_IndependentIds",
                "[Id] <> [PspTransactionId] AND ([GlobalTransactionId] IS NULL OR " +
                "([GlobalTransactionId] <> [Id] AND [GlobalTransactionId] <> [PspTransactionId]))");
            table.HasCheckConstraint("CK_BankPayments_FormTokenHash", "LEN([FormTokenHash]) = 64");
            table.HasCheckConstraint("CK_BankPayments_RequestFingerprint", "LEN([RequestFingerprint]) = 64");
            table.HasCheckConstraint("CK_BankPayments_ProcessedAfterCreated",
                "[ProcessedAtUtc] IS NULL OR [ProcessedAtUtc] >= [CreatedAtUtc]");
        });

        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Id).ValueGeneratedNever();
        builder.Property(payment => payment.MerchantId).HasMaxLength(64).IsRequired();
        builder.Property(payment => payment.PspTransactionId).IsRequired();
        builder.Property(payment => payment.Stan).HasColumnType("varchar(12)").IsRequired();
        builder.Property(payment => payment.PspTimestampUtc).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(payment => payment.BankAccountId);
        builder.Property(payment => payment.BankCardId);
        builder.Property(payment => payment.AmountMinor).HasColumnType("bigint").IsRequired();
        builder.Property(payment => payment.Currency)
            .HasColumnType("varchar(3)")
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.Status).HasConversion<int>().IsRequired();
        builder.Property(payment => payment.DeclineReason).HasConversion<int?>();
        builder.Property(payment => payment.GlobalTransactionId);
        builder.Property(payment => payment.CreatedAtUtc).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(payment => payment.PaymentExpiresAtUtc).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(payment => payment.FormExpiresAtUtc).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(payment => payment.ProcessedAtUtc).HasColumnType("datetimeoffset(7)");
        builder.Property(payment => payment.AcquirerTimestampUtc).HasColumnType("datetimeoffset(7)");
        builder.Property(payment => payment.FormTokenHash)
            .HasColumnType("char(64)")
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.RequestFingerprint)
            .HasColumnType("char(64)")
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(payment => payment.RowVersion).IsRowVersion();

        builder.HasIndex(payment => payment.PspTransactionId)
            .IsUnique()
            .HasDatabaseName("UX_BankPayments_PspTransactionId");
        builder.HasIndex(payment => payment.GlobalTransactionId)
            .IsUnique()
            .HasFilter("[GlobalTransactionId] IS NOT NULL")
            .HasDatabaseName("UX_BankPayments_GlobalTransactionId");
        builder.HasIndex(payment => payment.BankAccountId).HasDatabaseName("IX_BankPayments_BankAccountId");
        builder.HasIndex(payment => payment.BankCardId).HasDatabaseName("IX_BankPayments_BankCardId");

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
