using Bank.API.Domain.Enums;

namespace Bank.API.Domain.Entities;

public sealed class BankPayment
{
    private BankPayment()
    {
    }

    private BankPayment(
        Guid id,
        Guid pspTransactionId,
        Guid? bankAccountId,
        Guid? bankCardId,
        long amountMinor,
        string currency,
        BankPaymentStatus status,
        BankPaymentDeclineReason? declineReason,
        string requestFingerprint,
        DateTimeOffset createdAtUtc,
        DateTimeOffset processedAtUtc)
    {
        Id = id;
        PspTransactionId = pspTransactionId;
        BankAccountId = bankAccountId;
        BankCardId = bankCardId;
        AmountMinor = amountMinor;
        Currency = currency;
        Status = status;
        DeclineReason = declineReason;
        RequestFingerprint = requestFingerprint;
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
        ProcessedAtUtc = processedAtUtc.ToUniversalTime();
    }

    public Guid Id { get; private set; }
    public Guid PspTransactionId { get; private set; }
    public Guid? BankAccountId { get; private set; }
    public Guid? BankCardId { get; private set; }
    public long AmountMinor { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public BankPaymentStatus Status { get; private set; }
    public BankPaymentDeclineReason? DeclineReason { get; private set; }

    /// <summary>
    /// SHA-256 fingerprint of the card token, amount, and currency. The supplied token
    /// itself is never copied into the payment record.
    /// </summary>
    public string RequestFingerprint { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset ProcessedAtUtc { get; private set; }

    public static BankPayment CreateReserved(
        Guid pspTransactionId,
        Guid bankAccountId,
        Guid bankCardId,
        long amountMinor,
        string currency,
        string requestFingerprint,
        DateTimeOffset processedAtUtc,
        Guid? id = null) =>
        Create(
            pspTransactionId,
            bankAccountId,
            bankCardId,
            amountMinor,
            currency,
            BankPaymentStatus.Reserved,
            null,
            requestFingerprint,
            processedAtUtc,
            id);

    public static BankPayment CreateDeclined(
        Guid pspTransactionId,
        Guid? bankAccountId,
        Guid? bankCardId,
        long amountMinor,
        string currency,
        BankPaymentDeclineReason declineReason,
        string requestFingerprint,
        DateTimeOffset processedAtUtc,
        Guid? id = null) =>
        Create(
            pspTransactionId,
            bankAccountId,
            bankCardId,
            amountMinor,
            currency,
            BankPaymentStatus.Declined,
            declineReason,
            requestFingerprint,
            processedAtUtc,
            id);

    private static BankPayment Create(
        Guid pspTransactionId,
        Guid? bankAccountId,
        Guid? bankCardId,
        long amountMinor,
        string currency,
        BankPaymentStatus status,
        BankPaymentDeclineReason? declineReason,
        string requestFingerprint,
        DateTimeOffset processedAtUtc,
        Guid? id)
    {
        var paymentId = id ?? Guid.NewGuid();
        EnsureGuid(paymentId, nameof(id));
        EnsureGuid(pspTransactionId, nameof(pspTransactionId));

        if (bankAccountId is Guid accountId)
        {
            EnsureGuid(accountId, nameof(bankAccountId));
        }

        if (bankCardId is Guid cardId)
        {
            EnsureGuid(cardId, nameof(bankCardId));
        }

        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinor));
        }

        ValidateCurrency(currency);
        ValidateFingerprint(requestFingerprint);

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        if (status == BankPaymentStatus.Reserved &&
            (bankAccountId is null || bankCardId is null || declineReason is not null))
        {
            throw new ArgumentException("Rezervisana uplata mora imati račun i karticu, bez razloga odbijanja.");
        }

        if (status == BankPaymentStatus.Declined &&
            (declineReason is null || !Enum.IsDefined(declineReason.Value)))
        {
            throw new ArgumentException("Odbijena uplata mora imati ispravan razlog odbijanja.",
                nameof(declineReason));
        }

        if ((bankAccountId is null) != (bankCardId is null))
        {
            throw new ArgumentException("Račun i kartica uplate moraju biti navedeni zajedno.");
        }

        var processedUtc = processedAtUtc.ToUniversalTime();

        return new BankPayment(
            paymentId,
            pspTransactionId,
            bankAccountId,
            bankCardId,
            amountMinor,
            currency,
            status,
            declineReason,
            requestFingerprint,
            processedUtc,
            processedUtc);
    }

    private static void EnsureGuid(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Identifikator ne sme biti prazan.", parameterName);
        }
    }

    private static void ValidateCurrency(string currency)
    {
        if (string.IsNullOrWhiteSpace(currency) ||
            currency.Length != 3 ||
            currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException(
                "Valuta mora biti ISO oznaka od tri velika slova.", nameof(currency));
        }
    }

    private static void ValidateFingerprint(string requestFingerprint)
    {
        if (requestFingerprint is null ||
            requestFingerprint.Length != 64 ||
            requestFingerprint.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new ArgumentException("Fingerprint zahteva mora biti SHA-256 heksadecimalna vrednost.",
                nameof(requestFingerprint));
        }
    }
}
