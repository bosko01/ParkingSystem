using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PSP.API.Contracts;
using PSP.API.Domain.Entities;
using PSP.API.Domain.Enums;

namespace PSP.API.Tests;

[Collection(PspSqlServerCollection.Name)]
public sealed class PspTransactionIntegrationTests(PspSqlServerFixture fixture) : IAsyncLifetime
{
    private PspApiFactory _factory = new(fixture.ConnectionString);

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _factory.DisposeAsync().AsTask();

    [PspSqlServerFact]
    public async Task Initialize_ValidRequest_PersistsPendingTransactionAndCheckoutUrl()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var request = CreateRequest();

        using var response = await client.PostAsJsonAsync("/api/psp/transactions", request);
        var result = await response.Content.ReadFromJsonAsync<PspTransactionResponse>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(result);
        Assert.NotEqual(Guid.Empty, result.PspTransactionId);
        Assert.Equal(Merchant.DevelopmentParkingMerchantId, result.MerchantId);
        Assert.Equal(request.MerchantOrderId, result.MerchantOrderId);
        Assert.Equal(30_000, result.AmountMinor);
        Assert.Equal("RSD", result.Currency);
        Assert.Equal("Pending", result.Status);
        Assert.False(result.IsReplay);
        Assert.StartsWith("https://localhost:7186/checkout/", result.CheckoutUrl);
        Assert.True(result.PaymentExpiresAtUtc <= request.PaymentExpiresAtUtc);
        Assert.True(result.PaymentExpiresAtUtc <= DateTimeOffset.UtcNow.AddMinutes(10));

        using var statusResponse = await client.GetAsync($"/api/psp/transactions/{result.PspTransactionId:D}");
        var status = await statusResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        Assert.Equal("Pending", status?.Status);
    }

    [PspSqlServerFact]
    public async Task Initialize_MissingOrInvalidApiKey_IsUnauthorized()
    {
        using var missingKeyClient = _factory.CreateMerchantClient();
        using var missingResponse = await missingKeyClient.PostAsJsonAsync(
            "/api/psp/transactions", CreateRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, missingResponse.StatusCode);

        using var invalidKeyClient = _factory.CreateMerchantClient("invalid-test-key");
        using var invalidResponse = await invalidKeyClient.PostAsJsonAsync(
            "/api/psp/transactions", CreateRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, invalidResponse.StatusCode);
    }

    [PspSqlServerFact]
    public async Task Initialize_BodyMerchantDiffersFromAuthenticatedMerchant_IsForbidden()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);

        using var response = await client.PostAsJsonAsync(
            "/api/psp/transactions", CreateRequest(merchantId: Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [PspSqlServerFact]
    public async Task Initialize_UnknownMerchant_IsForbidden()
    {
        using var client = _factory.CreateMerchantClient(_factory.UnknownMerchantApiKey);

        using var response = await client.PostAsJsonAsync(
            "/api/psp/transactions", CreateRequest(merchantId: PspTestData.UnknownMerchantId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [PspSqlServerFact]
    public async Task Initialize_InactiveMerchant_IsForbidden()
    {
        using var client = _factory.CreateMerchantClient(_factory.InactiveMerchantApiKey);

        using var response = await client.PostAsJsonAsync(
            "/api/psp/transactions", CreateRequest(merchantId: PspTestData.InactiveMerchantId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [PspSqlServerFact]
    public async Task Initialize_IdenticalRequestReplaysAndChangedAmountConflicts()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var request = CreateRequest();

        using var firstResponse = await client.PostAsJsonAsync("/api/psp/transactions", request);
        var first = await firstResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        using var replayResponse = await client.PostAsJsonAsync("/api/psp/transactions", request);
        var replay = await replayResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        using var conflictResponse = await client.PostAsJsonAsync(
            "/api/psp/transactions", request with { AmountMinor = request.AmountMinor + 1 });

        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
        Assert.Equal(first?.PspTransactionId, replay?.PspTransactionId);
        Assert.Equal(first?.CheckoutUrl, replay?.CheckoutUrl);
        Assert.True(replay?.IsReplay);
        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);

        await using var verify = fixture.CreateDbContext();
        Assert.Equal(1, await verify.PspPayments.CountAsync(payment =>
            payment.MerchantId == Merchant.DevelopmentParkingMerchantId &&
            payment.MerchantOrderId == request.MerchantOrderId));
    }

    [PspSqlServerFact]
    public async Task Initialize_ConcurrentIdenticalRequests_CreateOneTransaction()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var request = CreateRequest();

        async Task<(HttpStatusCode Code, Guid TransactionId)> SendAsync()
        {
            using var response = await client.PostAsJsonAsync("/api/psp/transactions", request);
            var result = await response.Content.ReadFromJsonAsync<PspTransactionResponse>();
            Assert.NotNull(result);
            return (response.StatusCode, result.PspTransactionId);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => SendAsync()));

        Assert.Single(results, item => item.Code == HttpStatusCode.Created);
        Assert.Equal(7, results.Count(item => item.Code == HttpStatusCode.OK));
        Assert.Single(results.Select(item => item.TransactionId).Distinct());

        await using var verify = fixture.CreateDbContext();
        Assert.Equal(1, await verify.PspPayments.CountAsync(payment =>
            payment.MerchantId == Merchant.DevelopmentParkingMerchantId &&
            payment.MerchantOrderId == request.MerchantOrderId));
    }

    [PspSqlServerTheory]
    [InlineData(0, "RSD", 5)]
    [InlineData(30_000, "rsd", 5)]
    [InlineData(30_000, "RSD", -1)]
    public async Task Initialize_InvalidAmountCurrencyOrExpiry_IsBadRequest(
        long amountMinor,
        string currency,
        int expiryOffsetMinutes)
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var request = CreateRequest() with
        {
            AmountMinor = amountMinor,
            Currency = currency,
            PaymentExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(expiryOffsetMinutes)
        };

        using var response = await client.PostAsJsonAsync("/api/psp/transactions", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PspSqlServerFact]
    public async Task GetStatus_AfterExpiry_PersistsExpiredStatus()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var request = CreateRequest() with { PaymentExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(2) };
        using var createResponse = await client.PostAsJsonAsync("/api/psp/transactions", request);
        var created = await createResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(created);

        await Task.Delay(TimeSpan.FromSeconds(2.2));
        using var statusResponse = await client.GetAsync($"/api/psp/transactions/{created.PspTransactionId:D}");
        var result = await statusResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();

        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        Assert.Equal("Expired", result?.Status);
        await using var verify = fixture.CreateDbContext();
        var stored = await verify.PspPayments.SingleAsync(payment =>
            payment.PspTransactionId == created.PspTransactionId);
        Assert.Equal(PspPaymentStatus.Expired, stored.Status);
    }

    [PspSqlServerFact]
    public async Task GetStatus_OtherMerchantCannotReadTransaction()
    {
        using var secondMerchantClient = _factory.CreateMerchantClient(_factory.SecondMerchantApiKey);
        var request = CreateRequest(PspTestData.SecondMerchantId);
        using var createResponse = await secondMerchantClient.PostAsJsonAsync("/api/psp/transactions", request);
        var created = await createResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(created);

        using var parkingClient = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        using var statusResponse = await parkingClient.GetAsync(
            $"/api/psp/transactions/{created.PspTransactionId:D}");

        Assert.Equal(HttpStatusCode.NotFound, statusResponse.StatusCode);
    }

    [PspSqlServerFact]
    public async Task Checkout_ValidTokenIsPrivateAndOnlyHashIsStored_UnknownTokenIsNotFound()
    {
        using var merchantClient = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var request = CreateRequest();
        using var createResponse = await merchantClient.PostAsJsonAsync("/api/psp/transactions", request);
        var created = await createResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        Assert.NotNull(created?.CheckoutUrl);
        var token = new Uri(created.CheckoutUrl).Segments[^1].TrimEnd('/');

        using var checkoutResponse = await merchantClient.GetAsync($"/checkout/{token}");
        var html = await checkoutResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, checkoutResponse.StatusCode);
        Assert.Contains("ParkingSystem Development", html);
        Assert.Contains("300.00 RSD", html);
        Assert.Contains("platna kartica", html);
        Assert.Contains("nastavite na bezbednoj bankarskoj formi", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PAYMENT_URL", html);
        Assert.True(checkoutResponse.Headers.CacheControl?.NoStore);
        Assert.True(checkoutResponse.Headers.TryGetValues("Content-Security-Policy", out _));

        await using var verify = fixture.CreateDbContext();
        var stored = await verify.PspPayments.SingleAsync(payment =>
            payment.PspTransactionId == created.PspTransactionId);
        Assert.NotEqual(token, stored.CheckoutTokenHash);
        Assert.Equal(64, stored.CheckoutTokenHash.Length);

        using var unknownTokenResponse = await merchantClient.GetAsync("/checkout/AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
        Assert.Equal(HttpStatusCode.NotFound, unknownTokenResponse.StatusCode);
    }

    [PspSqlServerFact]
    public async Task Checkout_PostInitializesBankFromStoredValuesAndRedirectsToBankForm()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());

        using var response = await PostCheckoutAsync(client, checkout, amountMinor: "1", currency: "USD");

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("https", response.Headers.Location?.Scheme);
        Assert.Equal("bank.example", response.Headers.Location?.Host);
        Assert.StartsWith("/bank/checkout/", response.Headers.Location?.AbsolutePath);
        var bankRequest = Assert.Single(_factory.Bank.InitializationRequests);
        Assert.Equal(checkout.PspTransactionId, bankRequest.PspTransactionId);
        Assert.Equal(30_000, bankRequest.AmountMinor);
        Assert.Equal("RSD", bankRequest.Currency);
        Assert.Equal("PSP-TEST-ACQUIRER", bankRequest.BankMerchantId);
        Assert.Matches("^[0-9]{6}$", bankRequest.Stan);
        Assert.True(bankRequest.PspTimestamp != default);
        Assert.Equal(checkout.PaymentExpiresAtUtc, bankRequest.PaymentExpiresAtUtc);

        await using var verify = fixture.CreateDbContext();
        var stored = await verify.PspPayments.SingleAsync(payment =>
            payment.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(PspBankInitializationStatus.Initialized, stored.BankInitializationStatus);
        Assert.Equal(bankRequest.Stan, stored.BankStan);
        Assert.Equal(bankRequest.PspTimestamp, stored.BankPspTimestampUtc);
        Assert.Equal(response.Headers.Location?.Segments[3], stored.BankPaymentId?.ToString("D") + "/");
        Assert.Null(stored.BankPaymentUrl);
    }

    [PspSqlServerFact]
    public async Task Checkout_IdenticalPost_ReusesSameBankPaymentAndStableRequest()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());

        using var firstResponse = await PostCheckoutAsync(client, checkout);
        using var secondResponse = await PostCheckoutAsync(client, checkout);

        Assert.Equal(HttpStatusCode.Found, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Found, secondResponse.StatusCode);
        Assert.Equal(firstResponse.Headers.Location, secondResponse.Headers.Location);
        Assert.Equal(2, _factory.Bank.InitializationCalls);
        Assert.Equal(1, _factory.Bank.PaymentCount);
        var requests = _factory.Bank.InitializationRequests;
        Assert.Equal(requests[0], requests[1]);
    }

    [PspSqlServerFact]
    public async Task Checkout_ParallelPosts_UseOnePspAndOneBankTransaction()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => PostCheckoutAsync(client, checkout)));

        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Found, response.StatusCode));
            Assert.Equal(1, _factory.Bank.PaymentCount);
            Assert.All(_factory.Bank.InitializationRequests,
                request => Assert.Equal(_factory.Bank.InitializationRequests[0], request));
            await using var verify = fixture.CreateDbContext();
            Assert.Equal(1, await verify.PspPayments.CountAsync(payment =>
                payment.PspTransactionId == checkout.PspTransactionId));
            Assert.Equal(PspBankInitializationStatus.Initialized,
                (await verify.PspPayments.SingleAsync(payment =>
                    payment.PspTransactionId == checkout.PspTransactionId)).BankInitializationStatus);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [PspSqlServerFact]
    public async Task Checkout_ExpiredPayment_DoesNotInitializeBank()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(
            client,
            CreateRequest() with { PaymentExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(1) });
        await Task.Delay(TimeSpan.FromSeconds(1.2));

        using var response = await client.GetAsync($"/checkout/{checkout.CheckoutToken}");

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Equal(0, _factory.Bank.InitializationCalls);
        await using var verify = fixture.CreateDbContext();
        var payment = await verify.PspPayments.SingleAsync(item => item.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(PspPaymentStatus.Expired, payment.Status);
    }

    [PspSqlServerFact]
    public async Task Checkout_TemporaryBankUnavailable_CanRetrySameRequest()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());
        _factory.Bank.MakeNextInitializationTemporarilyUnavailable();

        using var unavailable = await PostCheckoutAsync(client, checkout);
        using var replay = await PostCheckoutAsync(client, checkout);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal(HttpStatusCode.Found, replay.StatusCode);
        Assert.Equal(1, _factory.Bank.PaymentCount);
        Assert.Equal(2, _factory.Bank.InitializationRequests.Count);
        Assert.Equal(_factory.Bank.InitializationRequests[0], _factory.Bank.InitializationRequests[1]);
        await using var verify = fixture.CreateDbContext();
        var payment = await verify.PspPayments.SingleAsync(item => item.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(PspBankInitializationStatus.Initialized, payment.BankInitializationStatus);
    }

    [PspSqlServerFact]
    public async Task Checkout_BankCommitsButResponseTimesOut_ReplayFindsSamePayment()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());
        _factory.Bank.TimeoutAfterFirstCreatedResponse = true;

        using var first = await PostCheckoutAsync(client, checkout);
        await using (var verifyFirst = fixture.CreateDbContext())
        {
            var pending = await verifyFirst.PspPayments.SingleAsync(item => item.PspTransactionId == checkout.PspTransactionId);
            Assert.Equal(PspBankInitializationStatus.Unknown, pending.BankInitializationStatus);
            Assert.Null(pending.BankPaymentId);
        }

        using var retry = await PostCheckoutAsync(client, checkout);

        Assert.Equal(HttpStatusCode.GatewayTimeout, first.StatusCode);
        Assert.Equal(HttpStatusCode.Found, retry.StatusCode);
        Assert.Equal(1, _factory.Bank.PaymentCount);
        Assert.Equal(2, _factory.Bank.InitializationCalls);
        Assert.Equal(_factory.Bank.InitializationRequests[0], _factory.Bank.InitializationRequests[1]);
        await using var verify = fixture.CreateDbContext();
        var reconciled = await verify.PspPayments.SingleAsync(item => item.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(PspBankInitializationStatus.Initialized, reconciled.BankInitializationStatus);
        Assert.NotNull(reconciled.BankPaymentId);
    }

    [PspSqlServerFact]
    public async Task Checkout_UnknownOutcomeRecoversAfterPspRestartWithoutDuplicatePayment()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());
        _factory.Bank.TimeoutAfterFirstCreatedResponse = true;

        using var lostResponse = await PostCheckoutAsync(client, checkout);
        Assert.Equal(HttpStatusCode.GatewayTimeout, lostResponse.StatusCode);
        Assert.Equal(1, _factory.Bank.PaymentCount);
        var sharedBank = _factory.Bank;
        client.Dispose();
        await _factory.DisposeAsync();

        _factory = new PspApiFactory(fixture.ConnectionString, sharedBank);
        using var restartedClient = _factory.CreateMerchantClient();
        using var checkoutPage = await restartedClient.GetAsync($"/checkout/{checkout.CheckoutToken}");
        var checkoutHtml = await checkoutPage.Content.ReadAsStringAsync();
        var tokenMatch = Regex.Match(checkoutHtml,
            "name=\\\"__RequestVerificationToken\\\" value=\\\"([^\\\"]+)\\\"",
            RegexOptions.CultureInvariant);
        Assert.Equal(HttpStatusCode.OK, checkoutPage.StatusCode);
        Assert.True(tokenMatch.Success, "Restarted PSP checkout must issue a fresh antiforgery token.");

        using var recovered = await PostCheckoutAsync(
            restartedClient,
            checkout with { AntiforgeryToken = tokenMatch.Groups[1].Value });

        Assert.Equal(HttpStatusCode.Found, recovered.StatusCode);
        Assert.Equal(1, _factory.Bank.PaymentCount);
        Assert.Equal(2, _factory.Bank.InitializationCalls);
        Assert.Equal(_factory.Bank.InitializationRequests[0], _factory.Bank.InitializationRequests[1]);
        await using var verify = fixture.CreateDbContext();
        var reconciled = await verify.PspPayments.SingleAsync(
            item => item.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(PspBankInitializationStatus.Initialized, reconciled.BankInitializationStatus);
        Assert.NotNull(reconciled.BankPaymentId);
        Assert.Equal(reconciled.BankPaymentId.Value.ToString("D"), recovered.Headers.Location?.Segments[3].TrimEnd('/'));
    }

    [PspSqlServerFact]
    public async Task Checkout_BankRedirectIsUnknownAndDoesNotCreateAnotherPayment()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());
        _factory.Bank.RedirectNextInitialization();

        using var response = await PostCheckoutAsync(client, checkout);

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Equal(0, _factory.Bank.PaymentCount);
        await using var verify = fixture.CreateDbContext();
        var payment = await verify.PspPayments.SingleAsync(item => item.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(PspBankInitializationStatus.Unknown, payment.BankInitializationStatus);
        Assert.Null(payment.BankPaymentId);
    }

    [PspSqlServerFact]
    public async Task Checkout_ChangedBankRequestContent_ConflictsWithoutCreatingAnotherBankPayment()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());
        using var first = await PostCheckoutAsync(client, checkout);
        Assert.Equal(HttpStatusCode.Found, first.StatusCode);

        await using (var mutate = fixture.CreateDbContext())
        {
            await mutate.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE psp.PspPayments SET BankStan = '999999' WHERE PspTransactionId = {checkout.PspTransactionId}");
        }

        using var conflict = await PostCheckoutAsync(client, checkout);

        Assert.Equal(HttpStatusCode.GatewayTimeout, conflict.StatusCode);
        Assert.Equal(1, _factory.Bank.PaymentCount);
        Assert.NotEqual(_factory.Bank.InitializationRequests[0], _factory.Bank.InitializationRequests[1]);
        Assert.Equal(_factory.Bank.InitializationRequests[0].PspTransactionId,
            _factory.Bank.InitializationRequests[1].PspTransactionId);
    }

    [PspSqlServerFact]
    public async Task Checkout_PostWithoutAntiforgeryToken_IsRejected()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());

        using var response = await client.PostAsync($"/checkout/{checkout.CheckoutToken}",
            new FormUrlEncodedContent([new KeyValuePair<string, string>("amountMinor", "1")]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, _factory.Bank.InitializationCalls);
    }

    [PspSqlServerFact]
    public async Task GetStatus_AuthenticatedBankReservation_IsPersistedAsReserved()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());
        using var init = await PostCheckoutAsync(client, checkout);
        Assert.Equal(HttpStatusCode.Found, init.StatusCode);
        var bankPaymentId = await GetBankPaymentIdAsync(checkout.PspTransactionId);
        var globalTransactionId = Guid.NewGuid();
        var acquirerTimestamp = DateTimeOffset.UtcNow;
        _factory.Bank.SetPaymentStatus(bankPaymentId, 1, globalTransactionId.ToString("D"), acquirerTimestamp);

        using var statusResponse = await client.GetAsync($"/api/psp/transactions/{checkout.PspTransactionId:D}");
        var status = await statusResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();

        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        Assert.Equal("Reserved", status?.Status);
        await using var verify = fixture.CreateDbContext();
        var stored = await verify.PspPayments.SingleAsync(item => item.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(PspPaymentStatus.Reserved, stored.Status);
        Assert.Equal(globalTransactionId, stored.GlobalTransactionId);
        Assert.Equal(acquirerTimestamp, stored.AcquirerTimestampUtc);
    }

    [PspSqlServerTheory]
    [InlineData(1, "Reserved")]
    [InlineData(2, "Declined")]
    public async Task GetStatus_FinalBankStatusRemainsTerminalAcrossReadsAndMerchantReplay(
        int bankStatus,
        string expectedPspStatus)
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var request = CreateRequest();
        var checkout = await CreateCheckoutAsync(client, request);
        using var initialization = await PostCheckoutAsync(client, checkout);
        Assert.Equal(HttpStatusCode.Found, initialization.StatusCode);
        var bankPaymentId = await GetBankPaymentIdAsync(checkout.PspTransactionId);
        _factory.Bank.SetPaymentStatus(
            bankPaymentId,
            bankStatus,
            Guid.NewGuid().ToString("D"),
            bankStatus == 1 ? DateTimeOffset.UtcNow : null);

        using var firstStatusResponse = await client.GetAsync(
            $"/api/psp/transactions/{checkout.PspTransactionId:D}");
        var firstStatus = await firstStatusResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        Assert.Equal(HttpStatusCode.OK, firstStatusResponse.StatusCode);
        Assert.Equal(expectedPspStatus, firstStatus?.Status);

        // A delayed/stale bank response must not move a final PSP result back to pending.
        _factory.Bank.SetPaymentStatus(bankPaymentId, 3);
        using var repeatedStatusResponse = await client.GetAsync(
            $"/api/psp/transactions/{checkout.PspTransactionId:D}");
        var repeatedStatus = await repeatedStatusResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        Assert.Equal(HttpStatusCode.OK, repeatedStatusResponse.StatusCode);
        Assert.Equal(expectedPspStatus, repeatedStatus?.Status);

        using var merchantReplay = await client.PostAsJsonAsync("/api/psp/transactions", request);
        var replay = await merchantReplay.Content.ReadFromJsonAsync<PspTransactionResponse>();
        Assert.Equal(HttpStatusCode.OK, merchantReplay.StatusCode);
        Assert.True(replay?.IsReplay);
        Assert.Equal(expectedPspStatus, replay?.Status);
        await using var verify = fixture.CreateDbContext();
        var stored = await verify.PspPayments.SingleAsync(
            item => item.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(expectedPspStatus, stored.Status.ToString());
    }

    [PspSqlServerFact]
    public async Task GetStatus_ReservedWithMissingDefaultOrLateAcquirerTimestampIsRejected()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());
        using var initialization = await PostCheckoutAsync(client, checkout);
        var bankPaymentId = await GetBankPaymentIdAsync(checkout.PspTransactionId);
        var globalTransactionId = Guid.NewGuid().ToString("D");

        foreach (var timestamp in new DateTimeOffset?[]
                 {
                     DateTimeOffset.MinValue,
                     checkout.PaymentExpiresAtUtc,
                     null
                 })
        {
            _factory.Bank.SetPaymentStatus(bankPaymentId, 1, globalTransactionId, timestamp);
            using var response = await client.GetAsync(
                $"/api/psp/transactions/{checkout.PspTransactionId:D}");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            await using var verify = fixture.CreateDbContext();
            var stored = await verify.PspPayments.SingleAsync(
                item => item.PspTransactionId == checkout.PspTransactionId);
            Assert.Equal(PspPaymentStatus.Pending, stored.Status);
            Assert.Null(stored.AcquirerTimestampUtc);
        }
    }

    [PspSqlServerFact]
    public async Task GetStatus_LegacyMarkerIsNotAcceptedAsGlobalTransactionId()
    {
        using var client = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(client, CreateRequest());
        using var init = await PostCheckoutAsync(client, checkout);
        var bankPaymentId = await GetBankPaymentIdAsync(checkout.PspTransactionId);
        _factory.Bank.SetPaymentStatus(bankPaymentId, 1, Guid.NewGuid().ToString("D"), DateTimeOffset.UtcNow);
        _factory.Bank.ReturnLegacyTransactionId = true;

        using var statusResponse = await client.GetAsync($"/api/psp/transactions/{checkout.PspTransactionId:D}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, statusResponse.StatusCode);
        await using var verify = fixture.CreateDbContext();
        var stored = await verify.PspPayments.SingleAsync(item => item.PspTransactionId == checkout.PspTransactionId);
        Assert.Equal(PspPaymentStatus.Pending, stored.Status);
        Assert.Null(stored.GlobalTransactionId);
    }

    [PspSqlServerFact]
    public async Task GetStatus_UnauthenticatedCaller_IsRejected()
    {
        using var authorizedClient = _factory.CreateMerchantClient(_factory.ParkingApiKey);
        var checkout = await CreateCheckoutAsync(authorizedClient, CreateRequest());
        using var anonymousClient = _factory.CreateMerchantClient();

        using var response = await anonymousClient.GetAsync(
            $"/api/psp/transactions/{checkout.PspTransactionId:D}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _factory.Bank.InitializationCalls);
    }

    private static PspTransactionInitializationRequest CreateRequest(
        Guid? merchantId = null,
        long amountMinor = 30_000,
        string currency = "RSD",
        DateTimeOffset? paymentExpiresAtUtc = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new PspTransactionInitializationRequest(
            merchantId ?? Merchant.DevelopmentParkingMerchantId,
            $"parking-order-{Guid.NewGuid():N}",
            amountMinor,
            currency,
            now,
            paymentExpiresAtUtc ?? now.AddMinutes(5));
    }

    private async Task<CheckoutData> CreateCheckoutAsync(
        HttpClient client,
        PspTransactionInitializationRequest request)
    {
        using var createResponse = await client.PostAsJsonAsync("/api/psp/transactions", request);
        var created = await createResponse.Content.ReadFromJsonAsync<PspTransactionResponse>();
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(created?.CheckoutUrl);
        var token = new Uri(created.CheckoutUrl).Segments[^1].TrimEnd('/');
        using var checkoutPage = await client.GetAsync($"/checkout/{token}");
        var html = await checkoutPage.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, checkoutPage.StatusCode);
        var tokenMatch = Regex.Match(html,
            "name=\\\"__RequestVerificationToken\\\" value=\\\"([^\\\"]+)\\\"",
            RegexOptions.CultureInvariant);
        Assert.True(tokenMatch.Success, "PSP checkout must include an antiforgery request token.");
        return new CheckoutData(created.PspTransactionId, token, tokenMatch.Groups[1].Value, created.PaymentExpiresAtUtc);
    }

    private static Task<HttpResponseMessage> PostCheckoutAsync(
        HttpClient client,
        CheckoutData checkout,
        string? amountMinor = null,
        string? currency = null) => client.PostAsync(
        $"/checkout/{checkout.CheckoutToken}",
        new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = checkout.AntiforgeryToken,
            ["amountMinor"] = amountMinor ?? "30000",
            ["currency"] = currency ?? "RSD",
            ["stan"] = "000000",
            ["bankMerchantId"] = "BROWSER-CONTROLLED"
        }));

    private async Task<Guid> GetBankPaymentIdAsync(Guid pspTransactionId)
    {
        await using var verify = fixture.CreateDbContext();
        var payment = await verify.PspPayments.SingleAsync(item => item.PspTransactionId == pspTransactionId);
        Assert.NotNull(payment.BankPaymentId);
        return payment.BankPaymentId.Value;
    }

    private sealed record CheckoutData(
        Guid PspTransactionId,
        string CheckoutToken,
        string AntiforgeryToken,
        DateTimeOffset PaymentExpiresAtUtc);
}

public sealed class PspSqlServerTheoryAttribute : TheoryAttribute
{
    public PspSqlServerTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PspSqlServerFactAttribute.ConnectionStringVariable)))
        {
            Skip = $"Set {PspSqlServerFactAttribute.ConnectionStringVariable} to the isolated SEP_PSP_Test database.";
        }
    }
}
