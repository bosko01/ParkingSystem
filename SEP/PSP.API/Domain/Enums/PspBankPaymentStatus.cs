namespace PSP.API.Domain.Enums;

/// <summary>Wire-compatible Bank.API status values, kept separate from the PSP payment status.</summary>
public enum PspBankPaymentStatus
{
    Reserved = 1,
    Declined = 2,
    AwaitingCardEntry = 3
}
