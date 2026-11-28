using Bank.API.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bank.API.Infrastructure.Persistence.Configurations;

public sealed class BankAccountConfiguration : IEntityTypeConfiguration<BankAccount>
{
    public void Configure(EntityTypeBuilder<BankAccount> builder)
    {
        builder.ToTable("BankAccounts", "bank", table =>
        {
            table.HasCheckConstraint(
                "CK_BankAccounts_AvailableBalance_NonNegative", "[AvailableBalanceMinor] >= 0");
            table.HasCheckConstraint(
                "CK_BankAccounts_ReservedBalance_NonNegative", "[ReservedBalanceMinor] >= 0");
            table.HasCheckConstraint(
                "CK_BankAccounts_Currency", "[Currency] LIKE '[A-Z][A-Z][A-Z]'");
        });

        builder.HasKey(account => account.Id);
        builder.Property(account => account.Id).ValueGeneratedNever();
        builder.Property(account => account.AvailableBalanceMinor)
            .HasColumnType("bigint")
            .IsRequired();
        builder.Property(account => account.ReservedBalanceMinor)
            .HasColumnType("bigint")
            .IsRequired();
        builder.Property(account => account.Currency)
            .HasColumnType("varchar(3)")
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        builder.Property(account => account.RowVersion)
            .IsRowVersion();

        // This account contains only synthetic development funds, not customer data.
        builder.HasData(new
        {
            Id = BankSeedData.AccountId,
            AvailableBalanceMinor = 250_000L,
            ReservedBalanceMinor = 0L,
            Currency = "RSD"
        });
    }
}
