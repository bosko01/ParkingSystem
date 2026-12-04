namespace PSP.API.Contracts;

public sealed record PspTransactionInitializationRequest(
    Guid MerchantId,
    string MerchantOrderId,
    long AmountMinor,
    string Currency,
    DateTimeOffset MerchantTimestamp,
    DateTimeOffset PaymentExpiresAtUtc);
