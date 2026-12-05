namespace Bank.API.Application.Models;

public sealed record BankCardFormData(
    string PanDigits,
    string SecurityCode,
    string NormalizedCardHolderName,
    int ExpiryMonth,
    int ExpiryYear);
