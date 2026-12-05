namespace PSP.API.Contracts;

public sealed record BankPaymentInitializationResponse(
    Guid PaymentId,
    Guid PspTransactionId,
    long AmountMinor,
    string Currency,
    int Status,
    DateTimeOffset PaymentExpiresAtUtc,
    DateTimeOffset FormExpiresAtUtc,
    string PaymentUrl,
    bool IsReplay);
