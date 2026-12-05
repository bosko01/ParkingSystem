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
        int expiryYear,
        string? panFingerprint,
        string? cardholderNameFingerprint)
    {
        Id = id;
        BankAccountId = bankAccountId;
        CardToken = cardToken;
        Status = status;
        ExpiryMonth = expiryMonth;
        ExpiryYear = expiryYear;
        PanFingerprint = panFingerprint;
        CardholderNameFingerprint = cardholderNameFingerprint;
    }

    public Guid Id { get; private set; }
    public Guid BankAccountId { get; private set; }
    public Guid CardToken { get; private set; }
    public BankCardStatus Status { get; private set; }
    public int ExpiryMonth { get; private set; }
    public int ExpiryYear { get; private set; }

    /// <summary>Keyed HMAC of the normalized synthetic PAN. The PAN itself is never stored.</summary>
    public string? PanFingerprint { get; private set; }

    /// <summary>Keyed HMAC of the normalized cardholder name; no submitted form value is stored.</summary>
    public string? CardholderNameFingerprint { get; private set; }

    public static BankCard Create(
        Guid id,
        Guid bankAccountId,
        Guid cardToken,
        BankCardStatus status,
        int expiryMonth,
        int expiryYear,
        string? panFingerprint = null,
        string? cardholderNameFingerprint = null)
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

        if ((panFingerprint is null) != (cardholderNameFingerprint is null))
        {
            throw new ArgumentException("Otisci PAN-a i imena vlasnika moraju biti navedeni zajedno.");
        }

        ValidateFingerprint(panFingerprint, nameof(panFingerprint));
        ValidateFingerprint(cardholderNameFingerprint, nameof(cardholderNameFingerprint));

        return new BankCard(
            id,
            bankAccountId,
            cardToken,
            status,
            expiryMonth,
            expiryYear,
            panFingerprint,
            cardholderNameFingerprint);
    }

    public bool IsExpiredAt(DateTimeOffset businessTimeUtc)
    {
        var now = businessTimeUtc.ToUniversalTime();
        return ExpiryYear < now.Year ||
               (ExpiryYear == now.Year && ExpiryMonth < now.Month);
    }

    public bool IsUsableAt(DateTimeOffset businessTimeUtc) =>
        Status == BankCardStatus.Active && !IsExpiredAt(businessTimeUtc);

    /// <summary>
    /// Associates an existing synthetic CardToken with one HMAC PAN/name mapping.
    /// It is intended for explicit development provisioning and cannot replace a mapping.
    /// </summary>
    public void ConfigureCardEntryFingerprints(string panFingerprint, string cardholderNameFingerprint)
    {
        ValidateFingerprint(panFingerprint, nameof(panFingerprint));
        ValidateFingerprint(cardholderNameFingerprint, nameof(cardholderNameFingerprint));

        if (PanFingerprint is null && CardholderNameFingerprint is null)
        {
            PanFingerprint = panFingerprint;
            CardholderNameFingerprint = cardholderNameFingerprint;
            return;
        }

        if (string.Equals(PanFingerprint, panFingerprint, StringComparison.Ordinal) &&
            string.Equals(CardholderNameFingerprint, cardholderNameFingerprint, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidOperationException("Sintetička kartica već ima drugačije podatke za mapiranje.");
    }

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

    private static void ValidateFingerprint(string? value, string parameterName)
    {
        if (value is not null &&
            (value.Length != 64 || value.Any(character => !Uri.IsHexDigit(character))))
        {
            throw new ArgumentException("Otisak kartice mora biti SHA-256 heksadecimalna vrednost.", parameterName);
        }
    }
}
