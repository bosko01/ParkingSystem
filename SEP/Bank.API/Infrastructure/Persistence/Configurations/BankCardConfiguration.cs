using Bank.API.Domain.Entities;
using Bank.API.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bank.API.Infrastructure.Persistence.Configurations;

public sealed class BankCardConfiguration : IEntityTypeConfiguration<BankCard>
{
    public void Configure(EntityTypeBuilder<BankCard> builder)
    {
        builder.ToTable("BankCards", "bank", table =>
        {
            table.HasCheckConstraint("CK_BankCards_Status", "[Status] IN (1, 2, 3)");
            table.HasCheckConstraint("CK_BankCards_ExpiryMonth", "[ExpiryMonth] BETWEEN 1 AND 12");
            table.HasCheckConstraint("CK_BankCards_ExpiryYear", "[ExpiryYear] >= 2000");
            table.HasCheckConstraint(
                "CK_BankCards_FingerprintPair",
                "([PanFingerprint] IS NULL AND [CardholderNameFingerprint] IS NULL) OR " +
                "([PanFingerprint] IS NOT NULL AND [CardholderNameFingerprint] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_BankCards_PanFingerprint", "[PanFingerprint] IS NULL OR LEN([PanFingerprint]) = 64");
            table.HasCheckConstraint(
                "CK_BankCards_NameFingerprint",
                "[CardholderNameFingerprint] IS NULL OR LEN([CardholderNameFingerprint]) = 64");
        });

        builder.HasKey(card => card.Id);
        builder.Property(card => card.Id).ValueGeneratedNever();
        builder.Property(card => card.BankAccountId).IsRequired();
        builder.Property(card => card.CardToken).IsRequired();
        builder.Property(card => card.Status)
            .HasConversion<int>()
            .IsRequired();
        builder.Property(card => card.ExpiryMonth)
            .HasColumnType("int")
            .IsRequired();
        builder.Property(card => card.ExpiryYear)
            .HasColumnType("int")
            .IsRequired();
        builder.Property(card => card.PanFingerprint)
            .HasColumnType("char(64)")
            .UseCollation("Latin1_General_100_BIN2");
        builder.Property(card => card.CardholderNameFingerprint)
            .HasColumnType("char(64)")
            .UseCollation("Latin1_General_100_BIN2");

        builder.HasIndex(card => card.CardToken)
            .IsUnique()
            .HasDatabaseName("UX_BankCards_CardToken");
        builder.HasIndex(card => card.BankAccountId)
            .HasDatabaseName("IX_BankCards_BankAccountId");
        builder.HasIndex(card => card.PanFingerprint)
            .IsUnique()
            .HasFilter("[PanFingerprint] IS NOT NULL")
            .HasDatabaseName("UX_BankCards_PanFingerprint");

        builder.HasOne<BankAccount>()
            .WithMany()
            .HasForeignKey(card => card.BankAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        // A fixed opaque GUID token is a synthetic test credential, never a PAN/CVV.
        builder.HasData(new
        {
            Id = BankSeedData.CardId,
            BankAccountId = BankSeedData.AccountId,
            CardToken = BankSeedData.CardToken,
            Status = BankCardStatus.Active,
            ExpiryMonth = 12,
            ExpiryYear = 2099
        });
    }
}
