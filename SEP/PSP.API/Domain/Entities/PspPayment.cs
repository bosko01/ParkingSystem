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

    // Reserved for the later bank initialization block; this block never populates them.
    public Guid? BankPaymentId { get; private set; }
    public string? BankPaymentUrl { get; private set; }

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
        if (Status == PspPaymentStatus.Expired)
        {
            return false;
        }

        if (Status != PspPaymentStatus.Pending)
        {
            throw new InvalidOperationException($"Transakcija u stanju {Status} ne može isteći.");
        }

        if (businessTimeUtc.ToUniversalTime() < PaymentExpiresAtUtc)
        {
            return false;
        }

        Status = PspPaymentStatus.Expired;
        return true;
    }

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
