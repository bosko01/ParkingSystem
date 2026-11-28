namespace Bank.API.Application.Services;

public sealed class BankPaymentRequestConflictException(string message) : Exception(message);
