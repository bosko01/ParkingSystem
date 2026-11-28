namespace Bank.API.Infrastructure.Persistence;

/// <summary>
/// Synthetic development-only account and token. No real PAN or CVV is stored.
/// </summary>
internal static class BankSeedData
{
    internal static readonly Guid AccountId = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    internal static readonly Guid CardId = Guid.Parse("a1000000-0000-4000-8000-000000000002");
    internal static readonly Guid CardToken = Guid.Parse("a1000000-0000-4000-8000-000000000003");
}
