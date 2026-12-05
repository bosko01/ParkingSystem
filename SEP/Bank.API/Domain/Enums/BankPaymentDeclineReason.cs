namespace Bank.API.Domain.Enums;

public enum BankPaymentDeclineReason
{
    InvalidCard = 1,
    CardInactive = 2,
    CardExpired = 3,
    InsufficientFunds = 4,
    CurrencyMismatch = 5,
    CardholderMismatch = 6,
    SecurityCodeMismatch = 7
}
