namespace Bank.API.Application.Models;

/// <summary>
/// Sensitive request-only form values. This object must never be logged or persisted.
/// </summary>
public sealed record BankCardFormSubmission(
    string Pan,
    string SecurityCode,
    string CardHolderName,
    string Expiry);
