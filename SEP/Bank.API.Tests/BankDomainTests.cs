using Bank.API.Domain.Entities;
using Bank.API.Domain.Enums;

namespace Bank.API.Tests;

public sealed class BankDomainTests
{
    [Fact]
    public void BankAccount_ReserveFunds_MovesAmountFromAvailableToReserved()
    {
        var account = BankAccount.Create(Guid.NewGuid(), 10_000, "RSD");

        account.ReserveFunds(3_500);

        Assert.Equal(6_500, account.AvailableBalanceMinor);
        Assert.Equal(3_500, account.ReservedBalanceMinor);
    }

    [Fact]
    public void BankAccount_ReserveFunds_RejectsInsufficientFundsWithoutChangingBalance()
    {
        var account = BankAccount.Create(Guid.NewGuid(), 1_000, "RSD");

        Assert.Throws<InvalidOperationException>(() => account.ReserveFunds(1_001));

        Assert.Equal(1_000, account.AvailableBalanceMinor);
        Assert.Equal(0, account.ReservedBalanceMinor);
    }

    [Fact]
    public void BankAccount_Create_RejectsInvalidIdentifiersAmountsAndCurrency()
    {
        Assert.Throws<ArgumentException>(() => BankAccount.Create(Guid.Empty, 100, "RSD"));
        Assert.Throws<ArgumentOutOfRangeException>(() => BankAccount.Create(Guid.NewGuid(), -1, "RSD"));
        Assert.Throws<ArgumentException>(() => BankAccount.Create(Guid.NewGuid(), 100, "rsd"));
    }

    [Fact]
    public void BankCard_IsUsableAt_ExpiresAfterItsExpiryMonth()
    {
        var card = BankCard.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), BankCardStatus.Active, 6, 2030);

        Assert.True(card.IsUsableAt(new DateTimeOffset(2030, 6, 30, 23, 59, 0, TimeSpan.Zero)));
        Assert.False(card.IsUsableAt(new DateTimeOffset(2030, 7, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void BankCard_BlockAndCancel_OnlyMoveTowardLessPermissiveStates()
    {
        var card = BankCard.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), BankCardStatus.Active, 12, 2099);

        card.Block();
        card.Block();
        Assert.Equal(BankCardStatus.Blocked, card.Status);

        card.Cancel();
        card.Cancel();
        Assert.Equal(BankCardStatus.Cancelled, card.Status);
        Assert.Throws<InvalidOperationException>(() => card.Block());
    }

    [Fact]
    public void BankPayment_CreateReserved_StoresAttemptWithoutSensitiveCardData()
    {
        var now = DateTimeOffset.UtcNow;
        var payment = BankPayment.CreateReserved(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1_000, "RSD",
            new string('A', 64), now);

        Assert.NotEqual(Guid.Empty, payment.Id);
        Assert.Equal(BankPaymentStatus.Reserved, payment.Status);
        Assert.Null(payment.DeclineReason);
        Assert.Equal(now, payment.CreatedAtUtc);
        Assert.Equal(now, payment.ProcessedAtUtc);
    }

    [Fact]
    public void BankPayment_CreateDeclined_RequiresADeclineReason()
    {
        Assert.Throws<ArgumentException>(() => BankPayment.CreateDeclined(
            Guid.NewGuid(), null, null, 1_000, "RSD", (BankPaymentDeclineReason)99,
            new string('B', 64), DateTimeOffset.UtcNow));
    }
}
