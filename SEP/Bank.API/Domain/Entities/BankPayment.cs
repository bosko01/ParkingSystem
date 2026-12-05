using Bank.API.Domain.Enums;

namespace Bank.API.Domain.Entities;

/// <summary>
/// A single bank-side form and payment attempt. Id is the PAYMENT_ID; it is
/// deliberately distinct from PspTransactionId and GlobalTransactionId.
/// </summary>
public sealed class BankPayment
{
    private byte[] _rowVersion = [];

    private BankPayment()
    {
    }

    private BankPayment(
        Guid id,
        string merchantId,
        Guid pspTransactionId,
        string stan,
        DateTimeOffset pspTimestampUtc,
        long amountMinor,
        string currency,
        BankPaymentStatus status,
        DateTimeOffset createdAtUtc,
        DateTimeOffset paymentExpiresAtUtc,
        DateTimeOffset formExpiresAtUtc,
        string formTokenHash,
        string requestFingerprint)
    {
        Id = id;
        MerchantId = merchantId;
        PspTransactionId = pspTransactionId;
        Stan = stan;
        PspTimestampUtc = pspTimestampUtc.ToUniversalTime();
        AmountMinor = amountMinor;
        Currency = currency;
        Status = status;
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
        PaymentExpiresAtUtc = paymentExpiresAtUtc.ToUniversalTime();
        FormExpiresAtUtc = formExpiresAtUtc.ToUniversalTime();
        FormTokenHash = formTokenHash;
        RequestFingerprint = requestFingerprint;
    }

    public Guid Id { get; private set; }
    public string MerchantId { get; private set; } = string.Empty;
    public Guid PspTransactionId { get; private set; }
    public string Stan { get; private set; } = string.Empty;
    public DateTimeOffset PspTimestampUtc { get; private set; }
    public long AmountMinor { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public BankPaymentStatus Status { get; private set; }
    public BankPaymentDeclineReason? DeclineReason { get; private set; }
    public Guid? BankAccountId { get; private set; }
    public Guid? BankCardId { get; private set; }
    public Guid? GlobalTransactionId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset PaymentExpiresAtUtc { get; private set; }
    public DateTimeOffset FormExpiresAtUtc { get; private set; }
    public DateTimeOffset? ProcessedAtUtc { get; private set; }
    public DateTimeOffset? AcquirerTimestampUtc { get; private set; }

    /// <summary>SHA-256 of the bearer form token. The raw token is never persisted.</summary>
    public string FormTokenHash { get; private set; } = string.Empty;

    /// <summary>SHA-256 fingerprint of immutable initialization fields.</summary>
    public string RequestFingerprint { get; private set; } = string.Empty;

    /// <summary>SQL Server concurrency token; generated only by the database.</summary>
    public byte[] RowVersion
    {
        get => (byte[])_rowVersion.Clone();
        private set => _rowVersion = value is null ? [] : (byte[])value.Clone();
    }

    public static BankPayment CreateAwaitingCardEntry(
        string merchantId,
        Guid pspTransactionId,
        string stan,
        DateTimeOffset pspTimestampUtc,
        long amountMinor,
        string currency,
        DateTimeOffset createdAtUtc,
        DateTimeOffset paymentExpiresAtUtc,
        DateTimeOffset formExpiresAtUtc,
        string formTokenHash,
        string requestFingerprint,
        Guid? paymentId = null)
    {
        var id = paymentId ?? Guid.NewGuid();
        EnsureGuid(id, nameof(paymentId));
        EnsureGuid(pspTransactionId, nameof(pspTransactionId));
        if (id == pspTransactionId)
        {
            throw new ArgumentException("PAYMENT_ID mora biti različit od PSP transaction ID-a.", nameof(paymentId));
        }

        if (string.IsNullOrWhiteSpace(merchantId) || merchantId.Length > 64 ||
            merchantId.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
        {
            throw new ArgumentException("Bankarski MERCHANT_ID nije ispravan.", nameof(merchantId));
        }

        if (string.IsNullOrWhiteSpace(stan) || stan.Length > 12 || stan.Any(character => !char.IsAsciiDigit(character)))
        {
            throw new ArgumentException("STAN mora sadržati od 1 do 12 cifara.", nameof(stan));
        }

        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinor), "Iznos mora biti veći od nule.");
        }

        ValidateCurrency(currency);
        ValidateHash(formTokenHash, nameof(formTokenHash));
        ValidateHash(requestFingerprint, nameof(requestFingerprint));

        var createdUtc = createdAtUtc.ToUniversalTime();
        var paymentExpiresUtc = paymentExpiresAtUtc.ToUniversalTime();
        var formExpiresUtc = formExpiresAtUtc.ToUniversalTime();
        if (paymentExpiresUtc <= createdUtc)
        {
            throw new ArgumentException("Rok plaćanja mora biti nakon inicijalizacije.", nameof(paymentExpiresAtUtc));
        }

        if (formExpiresUtc <= createdUtc || formExpiresUtc > paymentExpiresUtc)
        {
            throw new ArgumentException("Rok forme mora biti nakon inicijalizacije i ne kasnije od roka plaćanja.",
                nameof(formExpiresAtUtc));
        }

        return new BankPayment(
            id,
            merchantId,
            pspTransactionId,
            stan,
            pspTimestampUtc,
            amountMinor,
            currency,
            BankPaymentStatus.AwaitingCardEntry,
            createdUtc,
            paymentExpiresUtc,
            formExpiresUtc,
            formTokenHash,
            requestFingerprint);
    }

    public void MarkReserved(
        Guid bankAccountId,
        Guid bankCardId,
        Guid globalTransactionId,
        DateTimeOffset acquirerTimestampUtc)
    {
        EnsureAwaitingCardEntry();
        EnsureGuid(bankAccountId, nameof(bankAccountId));
        EnsureGuid(bankCardId, nameof(bankCardId));
        ValidateGlobalTransactionId(globalTransactionId);
        var timestamp = acquirerTimestampUtc.ToUniversalTime();

        BankAccountId = bankAccountId;
        BankCardId = bankCardId;
        GlobalTransactionId = globalTransactionId;
        AcquirerTimestampUtc = timestamp;
        ProcessedAtUtc = timestamp;
        Status = BankPaymentStatus.Reserved;
        DeclineReason = null;
    }

    public void MarkDeclined(
        BankPaymentDeclineReason declineReason,
        Guid globalTransactionId,
        DateTimeOffset processedAtUtc,
        Guid? bankAccountId = null,
        Guid? bankCardId = null)
    {
        EnsureAwaitingCardEntry();
        if (!Enum.IsDefined(declineReason))
        {
            throw new ArgumentOutOfRangeException(nameof(declineReason));
        }

        if ((bankAccountId is null) != (bankCardId is null))
        {
            throw new ArgumentException("Račun i kartica moraju biti navedeni zajedno.");
        }

        if (bankAccountId is Guid accountId)
        {
            EnsureGuid(accountId, nameof(bankAccountId));
        }

        if (bankCardId is Guid cardId)
        {
            EnsureGuid(cardId, nameof(bankCardId));
        }

        ValidateGlobalTransactionId(globalTransactionId);
        var timestamp = processedAtUtc.ToUniversalTime();

        BankAccountId = bankAccountId;
        BankCardId = bankCardId;
        GlobalTransactionId = globalTransactionId;
        ProcessedAtUtc = timestamp;
        Status = BankPaymentStatus.Declined;
        DeclineReason = declineReason;
    }

    private void EnsureAwaitingCardEntry()
    {
        if (Status != BankPaymentStatus.AwaitingCardEntry)
        {
            throw new InvalidOperationException($"Plaćanje je već obrađeno u stanju {Status}.");
        }
    }

    private void ValidateGlobalTransactionId(Guid value)
    {
        EnsureGuid(value, nameof(value));
        if (value == Id || value == PspTransactionId)
        {
            throw new ArgumentException("GLOBAL_TRANSACTION_ID mora biti različit od PAYMENT_ID i PSP transaction ID-a.",
                nameof(value));
        }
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
        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3 ||
            currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException("Valuta mora biti ISO oznaka od tri velika slova.", nameof(currency));
        }
    }

    private static void ValidateHash(string value, string parameterName)
    {
        if (value is null || value.Length != 64 || value.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new ArgumentException("Vrednost mora biti SHA-256 heksadecimalni otisak.", parameterName);
        }
    }
}
