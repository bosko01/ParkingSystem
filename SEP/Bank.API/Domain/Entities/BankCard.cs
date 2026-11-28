using Bank.API.Domain.Enums;

namespace Bank.API.Domain.Entities;

public sealed class BankCard
{
    private BankCard()
    {
    }

    private BankCard(
        Guid id,
        Guid bankAccountId,
        Guid cardToken,
        BankCardStatus status,
        int expiryMonth,
        int expiryYear)
    {
        Id = id;
        BankAccountId = bankAccountId;
        CardToken = cardToken;
        Status = status;
        ExpiryMonth = expiryMonth;
        ExpiryYear = expiryYear;
    }

    public Guid Id { get; private set; }
    public Guid BankAccountId { get; private set; }
    public Guid CardToken { get; private set; }
    public BankCardStatus Status { get; private set; }
    public int ExpiryMonth { get; private set; }
    public int ExpiryYear { get; private set; }

    public static BankCard Create(
        Guid id,
        Guid bankAccountId,
        Guid cardToken,
        BankCardStatus status,
        int expiryMonth,
        int expiryYear)
    {
        EnsureGuid(id, nameof(id));
        EnsureGuid(bankAccountId, nameof(bankAccountId));
        EnsureGuid(cardToken, nameof(cardToken));

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), "Nepoznat status kartice.");
        }

        if (expiryMonth is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(expiryMonth));
        }

        if (expiryYear < 2000)
        {
            throw new ArgumentOutOfRangeException(nameof(expiryYear));
        }

        return new BankCard(id, bankAccountId, cardToken, status, expiryMonth, expiryYear);
    }

    public bool IsExpiredAt(DateTimeOffset businessTimeUtc)
    {
        var now = businessTimeUtc.ToUniversalTime();
        return ExpiryYear < now.Year ||
               (ExpiryYear == now.Year && ExpiryMonth < now.Month);
    }

    public bool IsUsableAt(DateTimeOffset businessTimeUtc) =>
        Status == BankCardStatus.Active && !IsExpiredAt(businessTimeUtc);

    public void Block()
    {
        if (Status == BankCardStatus.Blocked)
        {
            return;
        }

        EnsureStatus(BankCardStatus.Active, "blokirati karticu");
        Status = BankCardStatus.Blocked;
    }

    public void Cancel()
    {
        if (Status == BankCardStatus.Cancelled)
        {
            return;
        }

        if (Status is not (BankCardStatus.Active or BankCardStatus.Blocked))
        {
            throw InvalidTransition("otkazati karticu");
        }

        Status = BankCardStatus.Cancelled;
    }

    private void EnsureStatus(BankCardStatus expected, string operation)
    {
        if (Status != expected)
        {
            throw InvalidTransition(operation);
        }
    }

    private InvalidOperationException InvalidTransition(string operation) =>
        new($"Nije moguće {operation} kada je kartica u stanju {Status}.");

    private static void EnsureGuid(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Identifikator ne sme biti prazan.", parameterName);
        }
    }
}
