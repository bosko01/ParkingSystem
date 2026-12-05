namespace Parking.API.Contracts;

// Wire-compatible copies of PSP.API contracts. Parking.API deliberately does not
// reference PSP.API as a project; keep these JSON field names and types aligned.
public sealed record PspTransactionInitializationRequest(
    Guid MerchantId,
    string MerchantOrderId,
    long AmountMinor,
    string Currency,
    DateTimeOffset MerchantTimestamp,
    DateTimeOffset PaymentExpiresAtUtc);

public sealed record PspTransactionResponse(
    Guid PspTransactionId,
    Guid MerchantId,
    string MerchantOrderId,
    long AmountMinor,
    string Currency,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset PaymentExpiresAtUtc,
    string? CheckoutUrl,
    bool IsReplay);
