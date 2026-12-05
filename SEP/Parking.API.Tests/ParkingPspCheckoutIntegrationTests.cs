using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Parking.API.Application.Models;
using Parking.API.Application.Services;
using Parking.API.Contracts;
using Parking.API.Domain.Entities;
using Parking.API.Domain.Enums;
using Parking.API.Infrastructure.Persistence;
using Parking.API.Security;

namespace Parking.API.Tests;

[Collection(ParkingSqlServerCollection.Name)]
public sealed class ParkingPspCheckoutIntegrationTests(ParkingSqlServerFixture fixture)
{
    private static readonly Guid TestMerchantId = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    private const string TestApiKey = "synthetic-parking-merchant-api-key-for-tests";

    [Fact]
    public async Task Checkout_WithoutAuthentication_ReturnsUnauthorized()
    {
        var state = new FakePspState();
        using var factory = new ParkingCheckoutTestFactory(
            fixture.ConnectionString ?? "Server=localhost;Database=ParkingCheckoutUnauthenticatedTests;Integrated Security=True;TrustServerCertificate=True",
            state,
            TestMerchantId);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.PostAsync($"/api/parking/orders/{Guid.NewGuid():D}/checkout", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(state.Requests);
    }

    [SqlServerFact]
    public async Task Checkout_OwnedOrderSendsLockedRequestAndDoesNotCreateSession()
    {
        var (userId, orderId) = await CreateOrderAsync();
        var state = new FakePspState();
        using var factory = CreateFactory(state);
        using var client = CreateAuthenticatedClient(factory, userId);

        using var response = await StartCheckoutAsync(client, orderId);
        var body = await response.Content.ReadFromJsonAsync<ParkingCheckoutResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(body);
        Assert.Equal(orderId, body.ParkingOrderId);
        Assert.Equal("Pending", body.PspStatus);
        Assert.NotNull(body.CheckoutUrl);
        Assert.StartsWith("https://localhost:7186/checkout/", body.CheckoutUrl, StringComparison.Ordinal);

        var request = Assert.Single(state.Requests);
        Assert.Equal(TestMerchantId, request.MerchantId);
        Assert.Equal(orderId.ToString("N"), request.MerchantOrderId);
        Assert.Equal(30_000, request.AmountMinor);
        Assert.Equal("RSD", request.Currency);
        Assert.Equal(orderId, body.ParkingOrderId);

        await using var dbContext = fixture.CreateContext();
        var savedOrder = await dbContext.ParkingOrders.SingleAsync(order => order.Id == orderId);
        Assert.Equal(ParkingOrderStatus.PendingPayment, savedOrder.Status);
        Assert.Equal(PspInitializationStatus.Initialized, savedOrder.PspInitializationState);
        Assert.Equal(body.PspTransactionId, savedOrder.PspTransactionId);
        Assert.Equal(request.MerchantTimestamp.ToUniversalTime(), savedOrder.PspMerchantTimestampUtc);
        Assert.Equal(request.PaymentExpiresAtUtc, savedOrder.PaymentExpiresAtUtc);
        Assert.False(await dbContext.ParkingSessions.AnyAsync(session => session.InitialOrderId == orderId));
    }

    [SqlServerFact]
    public async Task Checkout_IgnoresBrowserAmountCurrencyAndMerchantFields()
    {
        var (userId, orderId) = await CreateOrderAsync();
        var state = new FakePspState();
        using var factory = CreateFactory(state);
        using var client = CreateAuthenticatedClient(factory, userId);
        using var untrustedBody = JsonContent.Create(new
        {
            amountMinor = 1,
            currency = "USD",
            merchantId = Guid.NewGuid(),
            merchantTimestamp = DateTimeOffset.UtcNow.AddYears(1),
            paymentExpiresAtUtc = DateTimeOffset.UtcNow.AddYears(1)
        });

        using var response = await StartCheckoutAsync(client, orderId, untrustedBody);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var pspRequest = Assert.Single(state.Requests);
        Assert.Equal(TestMerchantId, pspRequest.MerchantId);
        Assert.Equal(30_000, pspRequest.AmountMinor);
        Assert.Equal("RSD", pspRequest.Currency);
        Assert.Equal(orderId.ToString("N"), pspRequest.MerchantOrderId);
        Assert.NotEqual(DateTimeOffset.UtcNow.AddYears(1), pspRequest.MerchantTimestamp);
    }

    [SqlServerFact]
    public async Task Checkout_OtherUsersOrderReturnsNotFoundWithoutCallingPsp()
    {
        var (_, orderId) = await CreateOrderAsync();
        var state = new FakePspState();
        using var factory = CreateFactory(state);
        using var client = CreateAuthenticatedClient(factory, Guid.NewGuid());

        using var response = await StartCheckoutAsync(client, orderId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(state.Requests);
    }

    [SqlServerFact]
    public async Task Checkout_ExpiredOrNonPendingOrderDoesNotCallPsp()
    {
        var (_, expiredOrderId) = await CreateOrderAsync(expired: true);
        var (_, failedOrderId) = await CreateOrderAsync(status: ParkingOrderStatus.Failed);
        var state = new FakePspState();
        using var factory = CreateFactory(state);
        using var expiredClient = CreateAuthenticatedClient(factory, await GetUserIdAsync(expiredOrderId));
        using var failedClient = CreateAuthenticatedClient(factory, await GetUserIdAsync(failedOrderId));
        using var expiredResponse = await StartCheckoutAsync(expiredClient, expiredOrderId);
        using var failedResponse = await StartCheckoutAsync(failedClient, failedOrderId);

        Assert.Equal(HttpStatusCode.Gone, expiredResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, failedResponse.StatusCode);
        Assert.Empty(state.Requests);
    }

    [SqlServerFact]
    public async Task Checkout_RepeatedRequestUsesSamePspTransactionAndTimestamp()
    {
        var (userId, orderId) = await CreateOrderAsync();
        var state = new FakePspState();
        using var factory = CreateFactory(state);
        using var client = CreateAuthenticatedClient(factory, userId);

        using var firstResponse = await StartCheckoutAsync(client, orderId);
        using var secondResponse = await StartCheckoutAsync(client, orderId);
        var first = await firstResponse.Content.ReadFromJsonAsync<ParkingCheckoutResponse>();
        var second = await secondResponse.Content.ReadFromJsonAsync<ParkingCheckoutResponse>();

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.PspTransactionId, second.PspTransactionId);
        Assert.Equal(first.CheckoutUrl, second.CheckoutUrl);
        Assert.False(first.IsReplay);
        Assert.True(second.IsReplay);
        Assert.Equal(2, state.Requests.Count);
        Assert.Equal(state.Requests.First(), state.Requests.Last());
        Assert.Single(state.StoredTransactions);
    }

    [SqlServerFact]
    public async Task Checkout_ConcurrentRequestsCreateOnePspTransaction()
    {
        var (userId, orderId) = await CreateOrderAsync();
        var state = new FakePspState { ResponseDelayMilliseconds = 100 };
        using var factory = CreateFactory(state);
        using var client = CreateAuthenticatedClient(factory, userId);

        var responses = await Task.WhenAll(
            StartCheckoutAsync(client, orderId),
            StartCheckoutAsync(client, orderId));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
            var bodies = await Task.WhenAll(
                responses[0].Content.ReadFromJsonAsync<ParkingCheckoutResponse>(),
                responses[1].Content.ReadFromJsonAsync<ParkingCheckoutResponse>());
            Assert.NotNull(bodies[0]);
            Assert.NotNull(bodies[1]);
            Assert.Equal(bodies[0]!.PspTransactionId, bodies[1]!.PspTransactionId);
            Assert.Equal(state.Requests.First(), state.Requests.Last());
            Assert.Single(state.StoredTransactions);

            await using var dbContext = fixture.CreateContext();
            Assert.Equal(PspInitializationStatus.Initialized,
                (await dbContext.ParkingOrders.SingleAsync(order => order.Id == orderId)).PspInitializationState);
            Assert.False(await dbContext.ParkingSessions.AnyAsync(session => session.InitialOrderId == orderId));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [SqlServerFact]
    public async Task Checkout_TimeoutAfterPspCommitRecoversAfterParkingRestart()
    {
        var (userId, orderId) = await CreateOrderAsync();
        var state = new FakePspState { TimeoutAfterFirstCommit = true };
        Guid pspTransactionId;
        DateTimeOffset merchantTimestamp;

        using (var firstFactory = CreateFactory(state))
        using (var firstClient = CreateAuthenticatedClient(firstFactory, userId))
        using (var firstResponse = await StartCheckoutAsync(firstClient, orderId))
        {
            Assert.Equal(HttpStatusCode.GatewayTimeout, firstResponse.StatusCode);
            await using var dbContext = fixture.CreateContext();
            var savedOrder = await dbContext.ParkingOrders.SingleAsync(order => order.Id == orderId);
            Assert.Equal(PspInitializationStatus.Unknown, savedOrder.PspInitializationState);
            Assert.NotNull(savedOrder.PspMerchantTimestampUtc);
            Assert.Null(savedOrder.PspTransactionId);
            merchantTimestamp = savedOrder.PspMerchantTimestampUtc!.Value;
        }

        var changedMerchantId = Guid.Parse("a2000000-0000-4000-8000-000000000002");
        using (var restartedFactory = CreateFactory(state, changedMerchantId))
        using (var restartedClient = CreateAuthenticatedClient(restartedFactory, userId))
        using (var retryResponse = await StartCheckoutAsync(restartedClient, orderId))
        {
            Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
            var result = await retryResponse.Content.ReadFromJsonAsync<ParkingCheckoutResponse>();
            Assert.NotNull(result);
            pspTransactionId = result.PspTransactionId;
        }

        Assert.Equal(2, state.Requests.Count);
        Assert.Equal(state.Requests.First(), state.Requests.Last());
        Assert.Equal(merchantTimestamp, state.Requests.First().MerchantTimestamp.ToUniversalTime());
        Assert.Single(state.StoredTransactions);

        await using var verificationContext = fixture.CreateContext();
        var recoveredOrder = await verificationContext.ParkingOrders.SingleAsync(order => order.Id == orderId);
        Assert.Equal(PspInitializationStatus.Initialized, recoveredOrder.PspInitializationState);
        Assert.Equal(pspTransactionId, recoveredOrder.PspTransactionId);
        Assert.Equal(ParkingOrderStatus.PendingPayment, recoveredOrder.Status);
        Assert.False(await verificationContext.ParkingSessions.AnyAsync(
            session => session.InitialOrderId == orderId));
    }

    [SqlServerFact]
    public async Task Checkout_TemporaryUnavailableRetriesSameStableRequest()
    {
        var (userId, orderId) = await CreateOrderAsync();
        var state = new FakePspState { ForcedStatusCode = HttpStatusCode.ServiceUnavailable };
        using var factory = CreateFactory(state);
        using var client = CreateAuthenticatedClient(factory, userId);

        using var firstResponse = await StartCheckoutAsync(client, orderId);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, firstResponse.StatusCode);
        await using (var dbContext = fixture.CreateContext())
        {
            var savedOrder = await dbContext.ParkingOrders.SingleAsync(order => order.Id == orderId);
            Assert.Equal(PspInitializationStatus.TemporarilyUnavailable, savedOrder.PspInitializationState);
            Assert.NotNull(savedOrder.PspMerchantTimestampUtc);
        }

        state.ForcedStatusCode = null;
        using var retryResponse = await StartCheckoutAsync(client, orderId);

        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        Assert.Equal(2, state.Requests.Count);
        Assert.Equal(state.Requests.First(), state.Requests.Last());
        Assert.Single(state.StoredTransactions);
    }

    [SqlServerFact]
    public async Task Checkout_InvalidPspCheckoutUrlIsNotReturnedOrStoredAsInitialized()
    {
        var (userId, orderId) = await CreateOrderAsync();
        var state = new FakePspState { CheckoutUrlOverride = "https://attacker.invalid/checkout/" + new string('A', 43) };
        using var factory = CreateFactory(state);
        using var client = CreateAuthenticatedClient(factory, userId);

        using var response = await StartCheckoutAsync(client, orderId);

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        var responseBody = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("attacker.invalid", responseBody, StringComparison.Ordinal);

        await using var dbContext = fixture.CreateContext();
        var savedOrder = await dbContext.ParkingOrders.SingleAsync(order => order.Id == orderId);
        Assert.Equal(PspInitializationStatus.Unknown, savedOrder.PspInitializationState);
        Assert.Null(savedOrder.PspTransactionId);
    }

    private ParkingCheckoutTestFactory CreateFactory(FakePspState state, Guid? merchantId = null) =>
        new(fixture.ConnectionString!, state, merchantId ?? TestMerchantId);

    private static HttpClient CreateAuthenticatedClient(ParkingCheckoutTestFactory factory, Guid userId)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add(TestParkingAuthenticationHandler.UserIdHeaderName, userId.ToString("D"));
        return client;
    }

    private static Task<HttpResponseMessage> StartCheckoutAsync(
        HttpClient client,
        Guid orderId,
        HttpContent? content = null) =>
        client.PostAsync($"/api/parking/orders/{orderId:D}/checkout", content);

    private async Task<(Guid UserId, Guid OrderId)> CreateOrderAsync(
        bool expired = false,
        ParkingOrderStatus status = ParkingOrderStatus.PendingPayment)
    {
        var now = DateTimeOffset.UtcNow;
        var createdAt = expired ? now.AddMinutes(-20) : now;
        var expiresAt = expired ? now.AddMinutes(-10) : now.AddMinutes(10);
        var userId = Guid.NewGuid();
        var order = ParkingOrder.Create(
            userId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            Guid.NewGuid(),
            ParkingOrderKind.Initial,
            null,
            60,
            30_000,
            "RSD",
            Guid.NewGuid().ToString("N"),
            createdAt,
            expiresAt);
        if (status == ParkingOrderStatus.Failed)
        {
            order.MarkFailed();
        }

        var userTag = Guid.NewGuid().ToString("N");
        var user = new ParkingUser
        {
            Id = userId,
            UserName = $"checkout-{userTag}@example.test",
            NormalizedUserName = $"CHECKOUT-{userTag}@EXAMPLE.TEST",
            Email = $"checkout-{userTag}@example.test",
            NormalizedEmail = $"CHECKOUT-{userTag}@EXAMPLE.TEST"
        };

        await using var dbContext = fixture.CreateContext();
        dbContext.Users.Add(user);
        dbContext.ParkingOrders.Add(order);
        await dbContext.SaveChangesAsync();
        return (userId, order.Id);
    }

    private async Task<Guid> GetUserIdAsync(Guid orderId)
    {
        await using var dbContext = fixture.CreateContext();
        return await dbContext.ParkingOrders
            .Where(order => order.Id == orderId)
            .Select(order => order.UserId)
            .SingleAsync();
    }

    private sealed class ParkingCheckoutTestFactory(
        string connectionString,
        FakePspState pspState,
        Guid merchantId)
        : WebApplicationFactory<Program>
    {
        private readonly string _contentRoot = Path.Combine(
            Path.GetTempPath(), "ParkingPspCheckoutTests", Guid.NewGuid().ToString("N"));

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(_contentRoot);
            builder.UseEnvironment("Testing");
            builder.UseContentRoot(_contentRoot);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:ParkingDatabase"] = connectionString,
                    ["Services:PspBaseUrl"] = "https://localhost:7186",
                    ["PspIntegration:MerchantId"] = merchantId.ToString("D"),
                    ["PspIntegration:ApiKey"] = TestApiKey,
                    ["PspIntegration:TimeoutSeconds"] = "10",
                    ["ParkingOrder:PaymentWindowMinutes"] = "10"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestParkingAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme = TestParkingAuthenticationHandler.SchemeName;
                }).AddScheme<AuthenticationSchemeOptions, TestParkingAuthenticationHandler>(
                    TestParkingAuthenticationHandler.SchemeName, _ => { });

                services.AddHttpClient<PspTransactionClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => new FakePspHandler(pspState));

                services.AddDataProtection()
                    .PersistKeysToFileSystem(new DirectoryInfo(_contentRoot))
                    .SetApplicationName("ParkingPspCheckoutTests");
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                Serilog.Log.CloseAndFlush();
                if (Directory.Exists(_contentRoot))
                {
                    Directory.Delete(_contentRoot, recursive: true);
                }
            }
        }
    }

    private sealed class TestParkingAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "ParkingPspCheckoutTest";
        public const string UserIdHeaderName = "X-Test-Parking-User";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserIdHeaderName, out var values) ||
                values.Count != 1 || !Guid.TryParse(values[0], out var userId) || userId == Guid.Empty)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")),
                new Claim("sub", userId.ToString("D"))
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
            var ticket = new AuthenticationTicket(principal, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private sealed class FakePspState
    {
        private readonly ConcurrentDictionary<string, StoredTransaction> _transactions = new(StringComparer.Ordinal);
        private int _timeoutAfterFirstCommit;

        public FakePspState(bool timeoutAfterFirstCommit = false)
        {
            TimeoutAfterFirstCommit = timeoutAfterFirstCommit;
        }

        public bool TimeoutAfterFirstCommit
        {
            get => Volatile.Read(ref _timeoutAfterFirstCommit) != 0;
            set => Volatile.Write(ref _timeoutAfterFirstCommit, value ? 1 : 0);
        }

        public int? ResponseDelayMilliseconds { get; init; }
        public HttpStatusCode? ForcedStatusCode { get; set; }
        public string? CheckoutUrlOverride { get; init; }
        public ConcurrentQueue<PspTransactionInitializationRequest> Requests { get; } = new();
        public IReadOnlyCollection<StoredTransaction> StoredTransactions => _transactions.Values.ToArray();

        public async Task<HttpResponseMessage> HandleAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (ResponseDelayMilliseconds is > 0)
            {
                await Task.Delay(ResponseDelayMilliseconds.Value, cancellationToken);
            }

            if (!request.Headers.TryGetValues(PspTransactionClient.MerchantApiKeyHeaderName, out var apiKeys) ||
                !string.Equals(apiKeys.SingleOrDefault(), TestApiKey, StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            var requestBody = await request.Content!.ReadFromJsonAsync<Parking.API.Contracts.PspTransactionInitializationRequest>(
                cancellationToken: cancellationToken);
            if (requestBody is null)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }

            Requests.Enqueue(requestBody);
            if (ForcedStatusCode is { } forcedStatusCode)
            {
                return new HttpResponseMessage(forcedStatusCode);
            }

            var key = $"{requestBody.MerchantId:N}:{requestBody.MerchantOrderId}";
            var candidate = new StoredTransaction(
                requestBody,
                Guid.NewGuid(),
                CheckoutUrlOverride ?? $"https://localhost:7186/checkout/{new string('A', 43)}");
            var isNew = _transactions.TryAdd(key, candidate);
            var stored = isNew ? candidate : _transactions[key];
            if (stored.Request != requestBody)
            {
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            }

            if (TimeoutAfterFirstCommit && Interlocked.Exchange(ref _timeoutAfterFirstCommit, 0) == 1)
            {
                // Models PSP committing its transaction before the HTTP response is lost.
                throw new TaskCanceledException("Synthetic response loss after PSP commit.");
            }

            var response = new Parking.API.Contracts.PspTransactionResponse(
                stored.PspTransactionId,
                stored.Request.MerchantId,
                stored.Request.MerchantOrderId,
                stored.Request.AmountMinor,
                stored.Request.Currency,
                "Pending",
                DateTimeOffset.UtcNow,
                stored.Request.PaymentExpiresAtUtc,
                stored.CheckoutUrl,
                IsReplay: !isNew);
            return new HttpResponseMessage(isNew ? HttpStatusCode.Created : HttpStatusCode.OK)
            {
                Content = JsonContent.Create(response)
            };
        }

        public sealed record StoredTransaction(
            Parking.API.Contracts.PspTransactionInitializationRequest Request,
            Guid PspTransactionId,
            string CheckoutUrl);
    }

    private sealed class FakePspHandler(FakePspState state) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => state.HandleAsync(request, cancellationToken);
    }
}
