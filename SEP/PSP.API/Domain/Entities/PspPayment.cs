using PSP.API.Domain.Enums;

namespace PSP.API.Domain.Entities;

public sealed class PspPayment
{
    private PspPayment()
    {
    }

    private PspPayment(
        Guid pspTransactionId,
        Guid merchantId,
        string merchantOrderId,
        long amountMinor,
        string currency,
        DateTimeOffset merchantTimestampUtc,
        DateTimeOffset createdAtUtc,
        DateTimeOffset paymentExpiresAtUtc,
        string requestFingerprint,
        string checkoutTokenHash,
        string successUrl,
        string failedUrl,
        string errorUrl)
    {
        PspTransactionId = pspTransactionId;
        MerchantId = merchantId;
        MerchantOrderId = merchantOrderId;
        AmountMinor = amountMinor;
        Currency = currency;
        MerchantTimestampUtc = merchantTimestampUtc.ToUniversalTime();
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
        PaymentExpiresAtUtc = paymentExpiresAtUtc.ToUniversalTime();
        RequestFingerprint = requestFingerprint;
        CheckoutTokenHash = checkoutTokenHash;
        SuccessUrl = successUrl;
        FailedUrl = failedUrl;
        ErrorUrl = errorUrl;
        Status = PspPaymentStatus.Pending;
    }

    public Guid PspTransactionId { get; private set; }
    public Guid MerchantId { get; private set; }
    public string MerchantOrderId { get; private set; } = string.Empty;
    public long AmountMinor { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public DateTimeOffset MerchantTimestampUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset PaymentExpiresAtUtc { get; private set; }
    public PspPaymentStatus Status { get; private set; }

    /// <summary>SHA-256 of the normalized immutable initialization request.</summary>
    public string RequestFingerprint { get; private set; } = string.Empty;

    /// <summary>Only the SHA-256 hash is stored; the bearer token is returned once.</summary>
    public string CheckoutTokenHash { get; private set; } = string.Empty;

    // Redirect destinations are validated configuration snapshots, never request input.
    public string SuccessUrl { get; private set; } = string.Empty;
    public string FailedUrl { get; private set; } = string.Empty;
    public string ErrorUrl { get; private set; } = string.Empty;

    public PspBankInitializationStatus BankInitializationStatus { get; private set; }
    public string? BankStan { get; private set; }
    public DateTimeOffset? BankPspTimestampUtc { get; private set; }
    public Guid? BankPaymentId { get; private set; }
    // Kept nullable for schema compatibility; bearer PAYMENT_URL values are not persisted.
    public string? BankPaymentUrl { get; private set; }
    /// <summary>The raw form URL contains a bearer token and is intentionally never saved.</summary>
    public DateTimeOffset? BankFormExpiresAtUtc { get; private set; }
    public PspBankPaymentStatus? LastBankPaymentStatus { get; private set; }
    public Guid? GlobalTransactionId { get; private set; }
    public DateTimeOffset? AcquirerTimestampUtc { get; private set; }

    /// <summary>SQL Server rowversion used when concurrent browser requests update the payment.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public Merchant Merchant { get; private set; } = null!;

    public static PspPayment Create(
        Guid merchantId,
        string merchantOrderId,
        long amountMinor,
        string currency,
        DateTimeOffset merchantTimestampUtc,
        DateTimeOffset createdAtUtc,
        DateTimeOffset paymentExpiresAtUtc,
        string requestFingerprint,
        string checkoutTokenHash,
        string successUrl,
        string failedUrl,
        string errorUrl,
        Guid? pspTransactionId = null)
    {
        var transactionId = pspTransactionId ?? Guid.NewGuid();
        if (transactionId == Guid.Empty || merchantId == Guid.Empty)
        {
            throw new ArgumentException("Identifikatori transakcije i trgovca ne smeju biti prazni.");
        }

        if (string.IsNullOrWhiteSpace(merchantOrderId) ||
            merchantOrderId.Length > 64 ||
            merchantOrderId.Any(character => character is < '!' or > '~'))
        {
            throw new ArgumentException(
                "MerchantOrderId mora sadržati 1–64 vidljiva ASCII karaktera.", nameof(merchantOrderId));
        }

        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinor), "Iznos mora biti pozitivan.");
        }

        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3 ||
            currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException("Valuta mora biti ISO oznaka od tri velika slova.", nameof(currency));
        }

        var createdUtc = createdAtUtc.ToUniversalTime();
        if (paymentExpiresAtUtc.ToUniversalTime() <= createdUtc)
        {
            throw new ArgumentException("Rok plaćanja mora biti nakon kreiranja transakcije.",
                nameof(paymentExpiresAtUtc));
        }

        ValidateHash(requestFingerprint, nameof(requestFingerprint));
        ValidateHash(checkoutTokenHash, nameof(checkoutTokenHash));

        return new PspPayment(
            transactionId,
            merchantId,
            merchantOrderId,
            amountMinor,
            currency,
            merchantTimestampUtc,
            createdUtc,
            paymentExpiresAtUtc,
            requestFingerprint,
            checkoutTokenHash,
            ValidateConfiguredUrl(successUrl, nameof(successUrl)),
            ValidateConfiguredUrl(failedUrl, nameof(failedUrl)),
            ValidateConfiguredUrl(errorUrl, nameof(errorUrl)));
    }

    public bool MarkExpired(DateTimeOffset businessTimeUtc)
    {
        if (Status != PspPaymentStatus.Pending)
        {
            // Expiration checks also run during reads and idempotent replays. Final statuses
            // are already resolved and must remain stable instead of turning a read into an error.
            return false;
        }

        // An unresolved bank request might already have created a form or reserved funds.
        // Reconcile with Bank.API before concluding that this payment simply expired.
        if (BankInitializationStatus is PspBankInitializationStatus.InProgress or
            PspBankInitializationStatus.TemporarilyUnavailable or
            PspBankInitializationStatus.Unknown or
            PspBankInitializationStatus.Initialized)
        {
            return false;
        }

        if (businessTimeUtc.ToUniversalTime() < PaymentExpiresAtUtc)
        {
            return false;
        }

        Status = PspPaymentStatus.Expired;
        return true;
    }

    public bool StartBankInitialization(string stan, DateTimeOffset pspTimestampUtc)
    {
        if (Status != PspPaymentStatus.Pending)
        {
            throw new InvalidOperationException("Samo PSP transakcija na čekanju može da se inicijalizuje u banci.");
        }

        if (BankInitializationStatus != PspBankInitializationStatus.NotStarted)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(stan) || stan.Length > 12 ||
            stan.Any(character => !char.IsAsciiDigit(character)))
        {
            throw new ArgumentException("STAN mora sadržati od 1 do 12 cifara.", nameof(stan));
        }

        if (pspTimestampUtc == default)
        {
            throw new ArgumentException("PSP_TIMESTAMP mora biti postavljen.", nameof(pspTimestampUtc));
        }

        BankStan = stan;
        BankPspTimestampUtc = pspTimestampUtc.ToUniversalTime();
        BankInitializationStatus = PspBankInitializationStatus.InProgress;
        return true;
    }

    public bool MarkBankInitializationUnavailable()
    {
        return MarkBankInitializationIssue(PspBankInitializationStatus.TemporarilyUnavailable);
    }

    public bool MarkBankInitializationUnknown()
    {
        return MarkBankInitializationIssue(PspBankInitializationStatus.Unknown);
    }

    public bool MarkBankInitializationRejected()
    {
        return MarkBankInitializationIssue(PspBankInitializationStatus.Rejected);
    }

    public bool MarkBankInitialized(Guid paymentId, DateTimeOffset formExpiresAtUtc)
    {
        if (paymentId == Guid.Empty)
        {
            throw new ArgumentException("PAYMENT_ID ne sme biti prazan.", nameof(paymentId));
        }

        if (formExpiresAtUtc <= CreatedAtUtc || formExpiresAtUtc > PaymentExpiresAtUtc)
        {
            throw new ArgumentOutOfRangeException(nameof(formExpiresAtUtc),
                "Rok bankarske forme mora biti nakon kreiranja i najkasnije do roka PSP transakcije.");
        }

        if (BankInitializationStatus == PspBankInitializationStatus.Initialized)
        {
            if (BankPaymentId != paymentId || BankFormExpiresAtUtc != formExpiresAtUtc.ToUniversalTime())
            {
                throw new InvalidOperationException("Ponovljena inicijalizacija vratila je drugačiji bankarski zapis.");
            }

            return false;
        }

        if (BankInitializationStatus == PspBankInitializationStatus.Rejected)
        {
            throw new InvalidOperationException("Odbijena bankarska inicijalizacija ne može postati uspešna.");
        }

        BankPaymentId = paymentId;
        BankFormExpiresAtUtc = formExpiresAtUtc.ToUniversalTime();
        LastBankPaymentStatus = PspBankPaymentStatus.AwaitingCardEntry;
        BankInitializationStatus = PspBankInitializationStatus.Initialized;
        return true;
    }

    public bool ApplyBankStatus(
        PspBankPaymentStatus bankStatus,
        Guid? globalTransactionId,
        DateTimeOffset? acquirerTimestampUtc,
        DateTimeOffset businessTimeUtc)
    {
        if (BankInitializationStatus != PspBankInitializationStatus.Initialized || BankPaymentId is null)
        {
            throw new InvalidOperationException("Status banke može se primeniti tek nakon inicijalizacije forme.");
        }

        if (globalTransactionId == Guid.Empty)
        {
            throw new ArgumentException("GLOBAL_TRANSACTION_ID ne sme biti prazan.", nameof(globalTransactionId));
        }

        switch (bankStatus)
        {
            case PspBankPaymentStatus.Reserved:
                if (globalTransactionId is null || acquirerTimestampUtc is null)
                {
                    throw new ArgumentException(
                        "Rezervacija mora sadržati validan GLOBAL_TRANSACTION_ID i ACQUIRER_TIMESTAMP.");
                }

                if (Status == PspPaymentStatus.Reserved)
                {
                    if (GlobalTransactionId != globalTransactionId ||
                        AcquirerTimestampUtc != acquirerTimestampUtc.Value.ToUniversalTime())
                    {
                        throw new InvalidOperationException("Ponovljena potvrda Reserved sadrži drugačije podatke.");
                    }

                    return false;
                }

                if (Status == PspPaymentStatus.Declined)
                {
                    throw new InvalidOperationException("Kontradiktoran bankarski status: transakcija je već odbijena.");
                }

                Status = PspPaymentStatus.Reserved;
                GlobalTransactionId = globalTransactionId;
                AcquirerTimestampUtc = acquirerTimestampUtc.Value.ToUniversalTime();
                break;

            case PspBankPaymentStatus.Declined:
                if (Status == PspPaymentStatus.Declined)
                {
                    if (GlobalTransactionId != globalTransactionId)
                    {
                        throw new InvalidOperationException("Ponovljena potvrda Declined sadrži drugačije podatke.");
                    }

                    return false;
                }

                if (Status == PspPaymentStatus.Reserved)
                {
                    throw new InvalidOperationException("Kontradiktoran bankarski status: sredstva su već rezervisana.");
                }

                Status = PspPaymentStatus.Declined;
                GlobalTransactionId = globalTransactionId;
                AcquirerTimestampUtc = null;
                break;

            case PspBankPaymentStatus.AwaitingCardEntry:
                if (Status is PspPaymentStatus.Reserved or PspPaymentStatus.Declined)
                {
                    return false;
                }

                LastBankPaymentStatus = bankStatus;
                if (Status == PspPaymentStatus.Pending &&
                    BankFormExpiresAtUtc is { } formExpiry &&
                    businessTimeUtc.ToUniversalTime() >= Min(formExpiry, PaymentExpiresAtUtc))
                {
                    Status = PspPaymentStatus.Expired;
                }

                return true;

            default:
                throw new ArgumentOutOfRangeException(nameof(bankStatus), bankStatus, "Nepoznat status bankarske transakcije.");
        }

        LastBankPaymentStatus = bankStatus;
        return true;
    }

    private bool MarkBankInitializationIssue(PspBankInitializationStatus status)
    {
        if (BankInitializationStatus == PspBankInitializationStatus.Initialized)
        {
            return false;
        }

        if (BankInitializationStatus == PspBankInitializationStatus.Rejected &&
            status != PspBankInitializationStatus.Rejected)
        {
            return false;
        }

        BankInitializationStatus = status;
        return true;
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;

    private static void ValidateHash(string value, string parameterName)
    {
        if (value is null || value.Length != 64 || value.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new ArgumentException("Vrednost mora biti SHA-256 heksadecimalni hash.", parameterName);
        }
    }

    private static string ValidateConfiguredUrl(string value, string parameterName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException("URL mora biti apsolutni HTTPS URL bez kredencijala i fragmenta.",
                parameterName);
        }

        return uri.AbsoluteUri;
    }
}
