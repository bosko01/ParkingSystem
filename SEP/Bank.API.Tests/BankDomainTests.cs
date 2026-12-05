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
    public void BankPayment_CreateAwaitingCardEntry_StoresLockedInitializationAndIndependentIds()
    {
        var created = new DateTimeOffset(2030, 6, 15, 12, 0, 0, TimeSpan.Zero);
        var pspId = Guid.NewGuid();
        var payment = CreateAwaitingPayment(pspId, created);

        Assert.NotEqual(Guid.Empty, payment.Id);
        Assert.NotEqual(payment.Id, payment.PspTransactionId);
        Assert.Equal(BankPaymentStatus.AwaitingCardEntry, payment.Status);
        Assert.Equal(30_000, payment.AmountMinor);
        Assert.Equal("RSD", payment.Currency);
        Assert.Null(payment.GlobalTransactionId);
        Assert.Null(payment.ProcessedAtUtc);
        Assert.Equal(created, payment.CreatedAtUtc);
        Assert.Equal(created.AddMinutes(10), payment.FormExpiresAtUtc);
    }

    [Fact]
    public void BankPayment_MarkReserved_RequiresAwaitingStateAndDistinctGlobalId()
    {
        var payment = CreateAwaitingPayment(Guid.NewGuid(), DateTimeOffset.UtcNow);
        var processedAt = DateTimeOffset.UtcNow.AddSeconds(1);

        payment.MarkReserved(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), processedAt);

        Assert.Equal(BankPaymentStatus.Reserved, payment.Status);
        Assert.Equal(processedAt, payment.AcquirerTimestampUtc);
        Assert.Equal(payment.AcquirerTimestampUtc, payment.ProcessedAtUtc);
        Assert.Throws<InvalidOperationException>(() =>
            payment.MarkDeclined(BankPaymentDeclineReason.InvalidCard, Guid.NewGuid(), processedAt));
    }

    [Fact]
    public void BankPayment_MarkDeclined_RequiresAwaitingStateAndValidReason()
    {
        var payment = CreateAwaitingPayment(Guid.NewGuid(), DateTimeOffset.UtcNow);
        var timestamp = DateTimeOffset.UtcNow;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            payment.MarkDeclined((BankPaymentDeclineReason)99, Guid.NewGuid(), timestamp));

        payment.MarkDeclined(BankPaymentDeclineReason.InvalidCard, Guid.NewGuid(), timestamp);

        Assert.Equal(BankPaymentStatus.Declined, payment.Status);
        Assert.Equal(BankPaymentDeclineReason.InvalidCard, payment.DeclineReason);
        Assert.Null(payment.AcquirerTimestampUtc);
        Assert.Equal(timestamp, payment.ProcessedAtUtc);
        Assert.NotEqual(payment.Id, payment.GlobalTransactionId);
        Assert.NotEqual(payment.PspTransactionId, payment.GlobalTransactionId);
        Assert.Throws<InvalidOperationException>(() =>
            payment.MarkReserved(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), timestamp));
    }

    [Fact]
    public void BankPayment_CreateAwaitingCardEntry_RejectsInvalidValuesAndFormExpiry()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateAwaitingPayment(Guid.NewGuid(), now, amount: 0));
        Assert.Throws<ArgumentException>(() => CreateAwaitingPayment(Guid.NewGuid(), now, merchantId: "bad|merchant"));
        Assert.Throws<ArgumentException>(() => CreateAwaitingPayment(Guid.NewGuid(), now, formExpiresAtUtc: now));
    }

    private static BankPayment CreateAwaitingPayment(
        Guid pspId,
        DateTimeOffset created,
        long amount = 30_000,
        string merchantId = "SEP_BANK_MERCHANT",
        DateTimeOffset? formExpiresAtUtc = null) =>
        BankPayment.CreateAwaitingCardEntry(
            merchantId,
            pspId,
            "123456",
            created,
            amount,
            "RSD",
            created,
            created.AddMinutes(15),
            formExpiresAtUtc ?? created.AddMinutes(10),
            new string('A', 64),
            new string('B', 64));
}
