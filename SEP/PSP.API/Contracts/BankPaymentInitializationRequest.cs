namespace PSP.API.Contracts;

/// <summary>Stable, PSP-owned fields sent to Bank.API. Never populated from browser form values.</summary>
public sealed record BankPaymentInitializationRequest(
    string BankMerchantId,
    Guid PspTransactionId,
    string Stan,
    DateTimeOffset PspTimestamp,
    long AmountMinor,
    string Currency,
    DateTimeOffset PaymentExpiresAtUtc);
