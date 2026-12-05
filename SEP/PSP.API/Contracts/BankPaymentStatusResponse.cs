namespace PSP.API.Contracts;

/// <summary>Wire response from the authenticated Bank.API status endpoint.</summary>
public sealed record BankPaymentStatusResponse(
    Guid PaymentId,
    Guid PspTransactionId,
    long AmountMinor,
    string Currency,
    int Status,
    int? DeclineReason,
    string? GlobalTransactionId,
    DateTimeOffset? ProcessedAtUtc,
    DateTimeOffset? AcquirerTimestampUtc);
