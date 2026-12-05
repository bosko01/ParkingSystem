using Bank.API.Application.Models;
using Bank.API.Security;
using Microsoft.EntityFrameworkCore;

namespace Bank.API.Infrastructure.Persistence;

/// <summary>
/// Optional, development-only mapping for the existing synthetic CardToken.
/// Raw card values are read from local configuration, used in memory, and never logged or saved.
/// </summary>
public sealed class BankSyntheticCardSeeder(
    BankDbContext dbContext,
    IConfiguration configuration,
    BankPaymentSecurityService security,
    TimeProvider timeProvider)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var pan = configuration["Bank:SyntheticCard:Pan"];
        var cardholderName = configuration["Bank:SyntheticCard:CardHolderName"];
        if (string.IsNullOrWhiteSpace(pan) || string.IsNullOrWhiteSpace(cardholderName))
        {
            throw new InvalidOperationException(
                "Development synthetic-card seeding requires Bank:SyntheticCard:Pan and CardHolderName.");
        }

        security.EnsureConfigured();
        var normalized = BankCardFormValidator.Validate(
            new BankCardFormSubmission(pan, "123", cardholderName, "12/99"),
            timeProvider.GetUtcNow());
        var panFingerprint = security.CreatePanFingerprint(normalized.PanDigits);
        var nameFingerprint = security.CreateCardholderFingerprint(normalized.NormalizedCardHolderName);

        var card = await dbContext.BankCards.SingleOrDefaultAsync(
            item => item.Id == BankSeedData.CardId,
            cancellationToken);
        if (card is null)
        {
            throw new InvalidOperationException("Razvojna sintetička kartica nije pronađena u banci.");
        }

        card.ConfigureCardEntryFingerprints(panFingerprint, nameFingerprint);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
