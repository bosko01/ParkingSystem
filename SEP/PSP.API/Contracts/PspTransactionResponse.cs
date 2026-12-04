namespace PSP.API.Contracts;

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
