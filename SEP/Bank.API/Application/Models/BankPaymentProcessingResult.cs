using Bank.API.Domain.Entities;

namespace Bank.API.Application.Models;

public sealed record BankPaymentProcessingResult(BankPayment Payment, bool IsReplay);
