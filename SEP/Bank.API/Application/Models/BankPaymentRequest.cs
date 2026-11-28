namespace Bank.API.Application.Models;

/// <summary>
/// A single PSP payment attempt. A retry of this same attempt must reuse
/// PspTransactionId and identical fields; a new attempt needs a new ID.
/// CardToken is an opaque synthetic test token, not a card number.
/// </summary>
public sealed record BankPaymentRequest(
    Guid PspTransactionId,
    Guid CardToken,
    long AmountMinor,
    string Currency);
