using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PSP.API.Domain.Entities;

namespace PSP.API.Infrastructure.Persistence.Configurations;

public sealed class MerchantConfiguration : IEntityTypeConfiguration<Merchant>
{
    public void Configure(EntityTypeBuilder<Merchant> builder)
    {
        builder.ToTable("Merchants", "psp", table =>
        {
            table.HasCheckConstraint("CK_Merchants_DisplayName_NotBlank", "LEN(LTRIM(RTRIM([DisplayName]))) > 0");
        });

        builder.HasKey(merchant => merchant.Id);
        builder.Property(merchant => merchant.Id).ValueGeneratedNever();
        builder.Property(merchant => merchant.DisplayName).HasMaxLength(160).IsRequired();
        builder.Property(merchant => merchant.IsActive).IsRequired();

        builder.HasData(new
        {
            Id = Merchant.DevelopmentParkingMerchantId,
            DisplayName = "ParkingSystem Development",
            IsActive = true
        });
    }
}
