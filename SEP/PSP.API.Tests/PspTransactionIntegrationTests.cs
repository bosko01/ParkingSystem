using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PSP.API.Contracts;
using PSP.API.Domain.Entities;
using PSP.API.Domain.Enums;

namespace PSP.API.Tests;

[Collection(PspSqlServerCollection.Name)]
public sealed class PspTransactionIntegrationTests(PspSqlServerFixture fixture) : IAsyncLifetime
{
    private readonly PspApiFactory _factory = new(fixture.ConnectionString);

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
        Assert.Contains("trenutno nije dostupan", html);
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

    private static PspTransactionInitializationRequest CreateRequest(
        Guid? merchantId = null,
        long amountMinor = 30_000,
        string currency = "RSD")
    {
        var now = DateTimeOffset.UtcNow;
        return new PspTransactionInitializationRequest(
            merchantId ?? Merchant.DevelopmentParkingMerchantId,
            $"parking-order-{Guid.NewGuid():N}",
            amountMinor,
            currency,
            now,
            now.AddMinutes(5));
    }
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
