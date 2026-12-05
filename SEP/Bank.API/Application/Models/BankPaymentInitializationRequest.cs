namespace Bank.API.Application.Models;

/// <summary>Fields supplied by an authenticated PSP when creating one bank form.</summary>
public sealed record BankPaymentInitializationRequest(
    string BankMerchantId,
    Guid PspTransactionId,
    string Stan,
    DateTimeOffset PspTimestamp,
    long AmountMinor,
    string Currency,
    DateTimeOffset PaymentExpiresAtUtc);
