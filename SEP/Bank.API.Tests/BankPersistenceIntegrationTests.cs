using System.Data.Common;
using Bank.API.Application.Models;
using Bank.API.Application.Services;
using Bank.API.Domain.Entities;
using Bank.API.Domain.Enums;
using Bank.API.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bank.API.Tests;

[Collection(BankSqlServerCollection.Name)]
public sealed class BankPersistenceIntegrationTests(BankSqlServerFixture fixture)
{
    private static readonly DateTimeOffset ProcessingTimeUtc =
        new(2030, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [BankSqlServerFact]
    public async Task ProcessAsync_ValidCard_ReservesFundsAndPersistsPayment()
    {
        var setup = await CreateAccountAndCardAsync(10_000);
        var request = CreateRequest(setup.CardToken, 3_500);

        BankPaymentProcessingResult result;
        await using (var dbContext = fixture.CreateDbContext())
        {
            result = await new BankPaymentProcessingService(dbContext)
                .ProcessAsync(request, ProcessingTimeUtc);
        }

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == setup.AccountId);
        var payment = await verify.BankPayments.SingleAsync(item => item.Id == result.Payment.Id);

        Assert.Equal(BankPaymentStatus.Reserved, payment.Status);
        Assert.Equal(6_500, account.AvailableBalanceMinor);
        Assert.Equal(3_500, account.ReservedBalanceMinor);
        Assert.Equal(8, account.RowVersion.Length);
    }

    [BankSqlServerFact]
    public async Task ProcessAsync_InsufficientFunds_DeclinesWithoutChangingBalances()
    {
        var setup = await CreateAccountAndCardAsync(500);
        var result = await ProcessAsync(CreateRequest(setup.CardToken, 501));

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == setup.AccountId);

        Assert.Equal(BankPaymentStatus.Declined, result.Payment.Status);
        Assert.Equal(BankPaymentDeclineReason.InsufficientFunds, result.Payment.DeclineReason);
        Assert.Equal(500, account.AvailableBalanceMinor);
        Assert.Equal(0, account.ReservedBalanceMinor);
    }

    [BankSqlServerFact]
    public async Task ProcessAsync_InactiveCard_IsDeclined()
    {
        var setup = await CreateAccountAndCardAsync(
            5_000, BankCardStatus.Blocked, expiryMonth: 12, expiryYear: 2099);

        var result = await ProcessAsync(CreateRequest(setup.CardToken, 500));

        Assert.Equal(BankPaymentStatus.Declined, result.Payment.Status);
        Assert.Equal(BankPaymentDeclineReason.CardInactive, result.Payment.DeclineReason);
    }

    [BankSqlServerFact]
    public async Task ProcessAsync_ExpiredCard_IsDeclined()
    {
        var setup = await CreateAccountAndCardAsync(
            5_000, BankCardStatus.Active, expiryMonth: 5, expiryYear: 2030);

        var result = await ProcessAsync(CreateRequest(setup.CardToken, 500));

        Assert.Equal(BankPaymentStatus.Declined, result.Payment.Status);
        Assert.Equal(BankPaymentDeclineReason.CardExpired, result.Payment.DeclineReason);
    }

    [BankSqlServerFact]
    public async Task ProcessAsync_UnknownSyntheticCardToken_IsDeclined()
    {
        var result = await ProcessAsync(CreateRequest(Guid.NewGuid(), 500));

        Assert.Equal(BankPaymentStatus.Declined, result.Payment.Status);
        Assert.Equal(BankPaymentDeclineReason.InvalidCard, result.Payment.DeclineReason);
        Assert.Null(result.Payment.BankCardId);
        Assert.Null(result.Payment.BankAccountId);
    }

    [BankSqlServerFact]
    public async Task ProcessAsync_RepeatedSameRequest_ReturnsOnePaymentAndReservesOnce()
    {
        var setup = await CreateAccountAndCardAsync(5_000);
        var request = CreateRequest(setup.CardToken, 2_000);

        var first = await ProcessAsync(request);
        var repeated = await ProcessAsync(request);

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == setup.AccountId);
        var paymentCount = await verify.BankPayments.CountAsync(
            item => item.PspTransactionId == request.PspTransactionId);

        Assert.False(first.IsReplay);
        Assert.True(repeated.IsReplay);
        Assert.Equal(first.Payment.Id, repeated.Payment.Id);
        Assert.Equal(3_000, account.AvailableBalanceMinor);
        Assert.Equal(2_000, account.ReservedBalanceMinor);
        Assert.Equal(1, paymentCount);
    }

    [BankSqlServerFact]
    public async Task ProcessAsync_SameTransactionIdWithDifferentRequest_IsRejected()
    {
        var setup = await CreateAccountAndCardAsync(5_000);
        var request = CreateRequest(setup.CardToken, 1_000);
        await ProcessAsync(request);

        var conflictingRequest = request with { AmountMinor = 1_001 };
        await using var dbContext = fixture.CreateDbContext();

        await Assert.ThrowsAsync<BankPaymentRequestConflictException>(() =>
            new BankPaymentProcessingService(dbContext)
                .ProcessAsync(conflictingRequest, ProcessingTimeUtc));
    }

    [BankSqlServerFact]
    public async Task ProcessAsync_ConcurrentPaymentsCannotReserveTheSameFundsTwice()
    {
        var setup = await CreateAccountAndCardAsync(7_500);
        var barrier = new AccountReadBarrierInterceptor(expectedReaders: 2);
        var firstRequest = CreateRequest(setup.CardToken, 7_500);
        var secondRequest = CreateRequest(setup.CardToken, 7_500);

        var firstTask = ProcessWithNewContextAsync(firstRequest, barrier);
        var secondTask = ProcessWithNewContextAsync(secondRequest, barrier);
        var results = await Task.WhenAll(firstTask, secondTask);

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == setup.AccountId);

        Assert.Single(results, item => item.Payment.Status == BankPaymentStatus.Reserved);
        Assert.Single(results, item => item.Payment.Status == BankPaymentStatus.Declined);
        Assert.Equal(0, account.AvailableBalanceMinor);
        Assert.Equal(7_500, account.ReservedBalanceMinor);
    }

    [BankSqlServerFact]
    public async Task ProcessAsync_FailureAfterAccountUpdate_RollsBackAccountAndPayment()
    {
        var setup = await CreateAccountAndCardAsync(5_000);
        var request = CreateRequest(setup.CardToken, 2_000);
        var interceptor = new FailAfterAccountUpdateInterceptor();

        await using (var dbContext = fixture.CreateDbContext(interceptor))
        {
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                new BankPaymentProcessingService(dbContext)
                    .ProcessAsync(request, ProcessingTimeUtc));
        }

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == setup.AccountId);
        var paymentExists = await verify.BankPayments.AnyAsync(
            item => item.PspTransactionId == request.PspTransactionId);

        Assert.True(interceptor.Injected);
        Assert.Equal(5_000, account.AvailableBalanceMinor);
        Assert.Equal(0, account.ReservedBalanceMinor);
        Assert.False(paymentExists);
    }

    private async Task<BankPaymentProcessingResult> ProcessAsync(BankPaymentRequest request)
    {
        await using var dbContext = fixture.CreateDbContext();
        return await new BankPaymentProcessingService(dbContext)
            .ProcessAsync(request, ProcessingTimeUtc);
    }

    private async Task<BankPaymentProcessingResult> ProcessWithNewContextAsync(
        BankPaymentRequest request,
        IInterceptor interceptor)
    {
        await using var dbContext = fixture.CreateDbContext(interceptor);
        return await new BankPaymentProcessingService(dbContext)
            .ProcessAsync(request, ProcessingTimeUtc);
    }

    private async Task<(Guid AccountId, Guid CardToken)> CreateAccountAndCardAsync(
        long availableBalanceMinor,
        BankCardStatus cardStatus = BankCardStatus.Active,
        int expiryMonth = 12,
        int expiryYear = 2099)
    {
        var account = BankAccount.Create(Guid.NewGuid(), availableBalanceMinor, "RSD");
        var cardToken = Guid.NewGuid();
        var card = BankCard.Create(
            Guid.NewGuid(), account.Id, cardToken, cardStatus, expiryMonth, expiryYear);

        await using var dbContext = fixture.CreateDbContext();
        dbContext.BankAccounts.Add(account);
        dbContext.BankCards.Add(card);
        await dbContext.SaveChangesAsync();

        return (account.Id, cardToken);
    }

    private static BankPaymentRequest CreateRequest(Guid cardToken, long amountMinor) =>
        new(Guid.NewGuid(), cardToken, amountMinor, "RSD");
}

internal sealed class AccountReadBarrierInterceptor(int expectedReaders) : DbCommandInterceptor
{
    private readonly TaskCompletionSource _bothReaders =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _readerCount;

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("FROM [bank].[BankAccounts]", StringComparison.OrdinalIgnoreCase))
        {
            if (Interlocked.Increment(ref _readerCount) >= expectedReaders)
            {
                _bothReaders.TrySetResult();
            }

            await _bothReaders.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
        }

        return await base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }
}

internal sealed class FailAfterAccountUpdateInterceptor : DbCommandInterceptor
{
    private int _injected;

    public bool Injected => Volatile.Read(ref _injected) == 1;

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        ThrowAfterAccountUpdate(command);
        return base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (IsAccountUpdate(command) && Interlocked.Exchange(ref _injected, 1) == 0)
        {
            await result.DisposeAsync();
            throw new InvalidOperationException("Injected failure after account update.");
        }

        return await base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }

    private void ThrowAfterAccountUpdate(DbCommand command)
    {
        if (IsAccountUpdate(command) && Interlocked.Exchange(ref _injected, 1) == 0)
        {
            throw new InvalidOperationException("Injected failure after account update.");
        }
    }

    private static bool IsAccountUpdate(DbCommand command) =>
        command.CommandText.Contains("UPDATE [bank].[BankAccounts]", StringComparison.OrdinalIgnoreCase);
}
