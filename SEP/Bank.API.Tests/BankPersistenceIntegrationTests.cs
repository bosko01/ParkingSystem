using System.Data.Common;
using System.Security.Cryptography;
using Bank.API.Application.Models;
using Bank.API.Application.Services;
using Bank.API.Domain.Entities;
using Bank.API.Domain.Enums;
using Bank.API.Infrastructure.Persistence;
using Bank.API.Security;
using Bank.API.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace Bank.API.Tests;

[Collection(BankSqlServerCollection.Name)]
public sealed class BankPersistenceIntegrationTests(BankSqlServerFixture fixture)
{
    private static readonly DateTimeOffset ProcessingTimeUtc =
        new(2030, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [BankSqlServerFact]
    public async Task InitializeAsync_ValidRequestAndReplay_ReturnOneAwaitingPaymentAndSameUrl()
    {
        var scenario = await CreateScenarioAsync(100_000);

        await using var dbContext = fixture.CreateDbContext();
        var replay = await CreateService(dbContext, scenario.Options).InitializeAsync(
            scenario.Request, ProcessingTimeUtc);

        Assert.Equal(BankPaymentStatus.AwaitingCardEntry, scenario.Initialization.Payment.Status);
        Assert.True(replay.IsReplay);
        Assert.Equal(scenario.Initialization.Payment.Id, replay.Payment.Id);
        Assert.Equal(scenario.Initialization.PaymentUrl, replay.PaymentUrl);
        Assert.NotEqual(scenario.Request.PspTransactionId, replay.Payment.Id);
        Assert.Equal(30_000, replay.Payment.AmountMinor);
        Assert.Equal("RSD", replay.Payment.Currency);

        await using var verify = fixture.CreateDbContext();
        Assert.Equal(1, await verify.BankPayments.CountAsync(
            item => item.PspTransactionId == scenario.Request.PspTransactionId));
    }

    [BankSqlServerFact]
    public async Task InitializeAsync_SamePspIdWithChangedAmountCurrencyOrExpiry_Conflicts()
    {
        var scenario = await CreateScenarioAsync(100_000);
        await using var dbContext = fixture.CreateDbContext();
        var service = CreateService(dbContext, scenario.Options);

        await Assert.ThrowsAsync<BankPaymentRequestConflictException>(() =>
            service.InitializeAsync(scenario.Request with { AmountMinor = scenario.Request.AmountMinor + 1 },
                ProcessingTimeUtc));
        await Assert.ThrowsAsync<BankPaymentRequestConflictException>(() =>
            service.InitializeAsync(scenario.Request with { Currency = "EUR" }, ProcessingTimeUtc));
        await Assert.ThrowsAsync<BankPaymentRequestConflictException>(() =>
            service.InitializeAsync(scenario.Request with { PaymentExpiresAtUtc = scenario.Request.PaymentExpiresAtUtc.AddMinutes(1) },
                ProcessingTimeUtc));
        await Assert.ThrowsAsync<BankPaymentRequestConflictException>(() =>
            service.InitializeAsync(scenario.Request with { Stan = "654321" }, ProcessingTimeUtc));
        await Assert.ThrowsAsync<BankPaymentRequestConflictException>(() =>
            service.InitializeAsync(scenario.Request with { PspTimestamp = scenario.Request.PspTimestamp.AddSeconds(1) },
                ProcessingTimeUtc));
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_ValidCard_ReservesFundsAndReplayDoesNotReserveAgain()
    {
        var scenario = await CreateScenarioAsync(100_000, amountMinor: 30_000);

        var first = await CompleteAsync(scenario);
        var repeated = await CompleteAsync(scenario);

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == scenario.AccountId);
        var payment = await verify.BankPayments.SingleAsync(item => item.Id == scenario.Initialization.Payment.Id);

        Assert.False(first.IsReplay);
        Assert.True(repeated.IsReplay);
        Assert.Equal(first.Payment.Id, repeated.Payment.Id);
        Assert.Equal(BankPaymentStatus.Reserved, payment.Status);
        Assert.NotNull(payment.GlobalTransactionId);
        Assert.NotNull(payment.AcquirerTimestampUtc);
        Assert.NotEqual(payment.Id, payment.GlobalTransactionId);
        Assert.NotEqual(payment.PspTransactionId, payment.GlobalTransactionId);
        Assert.Equal(70_000, account.AvailableBalanceMinor);
        Assert.Equal(30_000, account.ReservedBalanceMinor);
        Assert.Equal(8, account.RowVersion.Length);
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_InsufficientFunds_DeclinesWithoutChangingBalances()
    {
        var scenario = await CreateScenarioAsync(29_999, amountMinor: 30_000);
        var result = await CompleteAsync(scenario);

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == scenario.AccountId);
        var payment = await verify.BankPayments.SingleAsync(item => item.Id == scenario.Initialization.Payment.Id);

        Assert.Equal(BankPaymentStatus.Declined, result.Payment.Status);
        Assert.Equal(BankPaymentDeclineReason.InsufficientFunds, payment.DeclineReason);
        Assert.NotNull(payment.GlobalTransactionId);
        Assert.Null(payment.AcquirerTimestampUtc);
        Assert.NotNull(payment.ProcessedAtUtc);
        Assert.Equal(29_999, account.AvailableBalanceMinor);
        Assert.Equal(0, account.ReservedBalanceMinor);
    }

    [BankSqlServerTheory]
    [InlineData(BankCardStatus.Blocked, 12, 2099, BankPaymentDeclineReason.CardInactive)]
    [InlineData(BankCardStatus.Active, 5, 2030, BankPaymentDeclineReason.CardExpired)]
    public async Task CompleteCardEntryAsync_InactiveOrExpiredCard_IsDeclined(
        BankCardStatus status,
        int expiryMonth,
        int expiryYear,
        BankPaymentDeclineReason expectedReason)
    {
        var scenario = await CreateScenarioAsync(
            100_000, cardStatus: status, expiryMonth: expiryMonth, expiryYear: expiryYear);

        var result = await CompleteAsync(scenario);

        Assert.Equal(BankPaymentStatus.Declined, result.Payment.Status);
        Assert.Equal(expectedReason, result.Payment.DeclineReason);
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_UnknownLuhnValidCard_IsDeclined()
    {
        var scenario = await CreateScenarioAsync(100_000);
        var unknownPan = CreateSyntheticPan();

        var result = await CompleteAsync(scenario, pan: unknownPan);

        Assert.Equal(BankPaymentStatus.Declined, result.Payment.Status);
        Assert.Equal(BankPaymentDeclineReason.InvalidCard, result.Payment.DeclineReason);
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_BadSecurityCodeConsumesAttemptAndCannotRetry()
    {
        var scenario = await CreateScenarioAsync(100_000);
        var first = await CompleteAsync(scenario, securityCode: "124");
        var repeatedWithCorrectCode = await CompleteAsync(scenario, securityCode: "123");

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == scenario.AccountId);

        Assert.False(first.IsReplay);
        Assert.True(repeatedWithCorrectCode.IsReplay);
        Assert.Equal(BankPaymentStatus.Declined, repeatedWithCorrectCode.Payment.Status);
        Assert.Equal(BankPaymentDeclineReason.SecurityCodeMismatch, repeatedWithCorrectCode.Payment.DeclineReason);
        Assert.Equal(100_000, account.AvailableBalanceMinor);
        Assert.Equal(0, account.ReservedBalanceMinor);
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_ExpiredForm_DoesNotReserveFundsOrConsumePayment()
    {
        var scenario = await CreateScenarioAsync(
            100_000,
            paymentExpiresAtUtc: ProcessingTimeUtc.AddMinutes(2));
        await using (var dbContext = fixture.CreateDbContext())
        {
            var laterClock = new FrozenTimeProvider(ProcessingTimeUtc.AddMinutes(3));
            var service = CreateService(dbContext, scenario.Options, laterClock);
            await Assert.ThrowsAsync<BankPaymentFormExpiredException>(() =>
                service.CompleteCardEntryAsync(
                    scenario.Initialization.Payment.Id,
                    GetFormToken(scenario.Initialization.PaymentUrl),
                    ValidSubmission(scenario)));
        }

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == scenario.AccountId);
        var payment = await verify.BankPayments.SingleAsync(item => item.Id == scenario.Initialization.Payment.Id);
        Assert.Equal(BankPaymentStatus.AwaitingCardEntry, payment.Status);
        Assert.Equal(100_000, account.AvailableBalanceMinor);
        Assert.Equal(0, account.ReservedBalanceMinor);
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_FormExpiresDuringProcessing_DoesNotReserveFundsOrConsumePayment()
    {
        var expiration = ProcessingTimeUtc.AddMinutes(1);
        var scenario = await CreateScenarioAsync(100_000, paymentExpiresAtUtc: expiration);
        var advancingClock = new AdvancingTimeProvider(ProcessingTimeUtc, expiration);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var service = CreateService(dbContext, scenario.Options, advancingClock);
            await Assert.ThrowsAsync<BankPaymentFormExpiredException>(() =>
                service.CompleteCardEntryAsync(
                    scenario.Initialization.Payment.Id,
                    GetFormToken(scenario.Initialization.PaymentUrl),
                    ValidSubmission(scenario)));
        }

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == scenario.AccountId);
        var payment = await verify.BankPayments.SingleAsync(item => item.Id == scenario.Initialization.Payment.Id);
        Assert.Equal(BankPaymentStatus.AwaitingCardEntry, payment.Status);
        Assert.Equal(100_000, account.AvailableBalanceMinor);
        Assert.Equal(0, account.ReservedBalanceMinor);
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_ConcurrentSubmissionsForSamePayment_ReserveOnlyOnce()
    {
        var scenario = await CreateScenarioAsync(100_000, amountMinor: 30_000);
        var barrier = new AccountReadBarrierInterceptor(expectedReaders: 2);

        var firstTask = CompleteWithNewContextAsync(scenario, barrier);
        var secondTask = CompleteWithNewContextAsync(scenario, barrier);
        var results = await Task.WhenAll(firstTask, secondTask);

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == scenario.AccountId);
        var paymentCount = await verify.BankPayments.CountAsync(
            item => item.Id == scenario.Initialization.Payment.Id);

        Assert.Single(results, item => !item.IsReplay);
        Assert.Single(results, item => item.IsReplay);
        Assert.Equal(1, paymentCount);
        Assert.Equal(70_000, account.AvailableBalanceMinor);
        Assert.Equal(30_000, account.ReservedBalanceMinor);
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_ConcurrentDifferentPaymentsCannotReserveSameFundsTwice()
    {
        var first = await CreateScenarioAsync(30_000, amountMinor: 30_000);
        var second = await InitializeAnotherPaymentAsync(first, 30_000);
        var barrier = new AccountReadBarrierInterceptor(expectedReaders: 2);

        var firstTask = CompleteWithNewContextAsync(first, barrier);
        var secondTask = CompleteWithNewContextAsync(second, barrier);
        var results = await Task.WhenAll(firstTask, secondTask);

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == first.AccountId);

        Assert.Single(results, item => item.Payment.Status == BankPaymentStatus.Reserved);
        Assert.Single(results, item => item.Payment.Status == BankPaymentStatus.Declined);
        Assert.Equal(0, account.AvailableBalanceMinor);
        Assert.Equal(30_000, account.ReservedBalanceMinor);
    }

    [BankSqlServerFact]
    public async Task CompleteCardEntryAsync_FailureAfterAccountUpdate_RollsBackBalanceAndPayment()
    {
        var scenario = await CreateScenarioAsync(100_000, amountMinor: 30_000);
        var interceptor = new FailAfterAccountUpdateInterceptor();

        await using (var dbContext = fixture.CreateDbContext(interceptor))
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                CreateService(dbContext, scenario.Options).CompleteCardEntryAsync(
                    scenario.Initialization.Payment.Id,
                    GetFormToken(scenario.Initialization.PaymentUrl),
                    ValidSubmission(scenario)));
        }

        await using var verify = fixture.CreateDbContext();
        var account = await verify.BankAccounts.SingleAsync(item => item.Id == scenario.AccountId);
        var payment = await verify.BankPayments.SingleAsync(item => item.Id == scenario.Initialization.Payment.Id);
        Assert.True(interceptor.Injected);
        Assert.Equal(100_000, account.AvailableBalanceMinor);
        Assert.Equal(0, account.ReservedBalanceMinor);
        Assert.Equal(BankPaymentStatus.AwaitingCardEntry, payment.Status);
        Assert.Null(payment.GlobalTransactionId);
    }

    private async Task<Scenario> CreateScenarioAsync(
        long availableBalanceMinor,
        BankCardStatus cardStatus = BankCardStatus.Active,
        int expiryMonth = 12,
        int expiryYear = 2099,
        long amountMinor = 30_000,
        DateTimeOffset? paymentExpiresAtUtc = null)
    {
        var options = CreateOptions();
        var security = new BankPaymentSecurityService(Options.Create(options));
        var pan = CreateSyntheticPan();
        var account = BankAccount.Create(Guid.NewGuid(), availableBalanceMinor, "RSD");
        var card = BankCard.Create(
            Guid.NewGuid(),
            account.Id,
            Guid.NewGuid(),
            cardStatus,
            expiryMonth,
            expiryYear,
            security.CreatePanFingerprint(pan),
            security.CreateCardholderFingerprint("TEST USER"));

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.BankAccounts.Add(account);
            dbContext.BankCards.Add(card);
            await dbContext.SaveChangesAsync();
        }

        var request = CreateInitializationRequest(
            Guid.NewGuid(), amountMinor, paymentExpiresAtUtc ?? ProcessingTimeUtc.AddMinutes(30));
        BankPaymentInitializationResult initialization;
        await using (var dbContext = fixture.CreateDbContext())
        {
            initialization = await CreateService(dbContext, options).InitializeAsync(request, ProcessingTimeUtc);
        }

        return new Scenario(account.Id, card.Id, pan, request, initialization, options);
    }

    private async Task<Scenario> InitializeAnotherPaymentAsync(Scenario existing, long amountMinor)
    {
        var request = CreateInitializationRequest(
            Guid.NewGuid(), amountMinor, ProcessingTimeUtc.AddMinutes(30));
        BankPaymentInitializationResult initialization;
        await using (var dbContext = fixture.CreateDbContext())
        {
            initialization = await CreateService(dbContext, existing.Options).InitializeAsync(request, ProcessingTimeUtc);
        }

        return existing with { Request = request, Initialization = initialization };
    }

    private async Task<BankPaymentProcessingResult> CompleteAsync(
        Scenario scenario,
        string? pan = null,
        string securityCode = "123",
        string cardHolderName = "TEST USER",
        string expiry = "12/99")
    {
        await using var dbContext = fixture.CreateDbContext();
        return await CreateService(dbContext, scenario.Options).CompleteCardEntryAsync(
            scenario.Initialization.Payment.Id,
            GetFormToken(scenario.Initialization.PaymentUrl),
            new BankCardFormSubmission(pan ?? scenario.Pan, securityCode, cardHolderName, expiry));
    }

    private async Task<BankPaymentProcessingResult> CompleteWithNewContextAsync(
        Scenario scenario,
        IInterceptor interceptor)
    {
        await using var dbContext = fixture.CreateDbContext(interceptor);
        return await CreateService(dbContext, scenario.Options).CompleteCardEntryAsync(
            scenario.Initialization.Payment.Id,
            GetFormToken(scenario.Initialization.PaymentUrl),
            ValidSubmission(scenario));
    }

    private static BankPaymentProcessingService CreateService(
        BankDbContext dbContext,
        BankPaymentOptions options,
        TimeProvider? timeProvider = null)
    {
        var paymentOptions = Options.Create(options);
        return new BankPaymentProcessingService(
            dbContext,
            paymentOptions,
            new BankPaymentSecurityService(paymentOptions),
            new DevelopmentSyntheticSecurityCodeVerifier(isDevelopment: true),
            timeProvider ?? new FrozenTimeProvider(ProcessingTimeUtc));
    }

    private static BankPaymentInitializationRequest CreateInitializationRequest(
        Guid pspTransactionId,
        long amountMinor,
        DateTimeOffset paymentExpiresAtUtc) =>
        new("SEP_BANK_MERCHANT", pspTransactionId, "123456", ProcessingTimeUtc,
            amountMinor, "RSD", paymentExpiresAtUtc);

    private static BankPaymentOptions CreateOptions() => new()
    {
        MerchantId = "SEP_BANK_MERCHANT",
        PublicBaseUrl = "https://localhost:7212",
        CheckoutTokenKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        PanFingerprintKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    };

    private static BankCardFormSubmission ValidSubmission(Scenario scenario) =>
        new(scenario.Pan, "123", "TEST USER", "12/99");

    private static string GetFormToken(string paymentUrl) =>
        new Uri(paymentUrl).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1];

    private static string CreateSyntheticPan()
    {
        var body = $"999999{RandomNumberGenerator.GetInt32(0, 1_000_000_000):D9}";
        for (var checkDigit = 0; checkDigit <= 9; checkDigit++)
        {
            var candidate = body + checkDigit;
            if (BankCardFormValidator.PassesLuhn(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Nije moguće generisati sintetički testni PAN.");
    }

    private sealed record Scenario(
        Guid AccountId,
        Guid CardId,
        string Pan,
        BankPaymentInitializationRequest Request,
        BankPaymentInitializationResult Initialization,
        BankPaymentOptions Options);

    private sealed class FrozenTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class AdvancingTimeProvider(DateTimeOffset firstUtcNow, DateTimeOffset nextUtcNow) : TimeProvider
    {
        private int _calls;

        public override DateTimeOffset GetUtcNow() =>
            Interlocked.Increment(ref _calls) == 1 ? firstUtcNow : nextUtcNow;
    }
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
