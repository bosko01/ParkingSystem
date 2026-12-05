using Bank.API.Domain.Entities;

namespace Bank.API.Application.Models;

public sealed record BankPaymentInitializationResult(
    BankPayment Payment,
    string PaymentUrl,
    bool IsReplay);
