using System.Net;
using System.Net.Http.Json;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Parking.API.Application.Options;
using Parking.API.Application.Services;
using Parking.API.Contracts;
using Parking.API.Domain.Entities;
using Parking.API.Domain.Enums;

namespace Parking.API.Tests;

public sealed class ParkingPspInitializationUnitTests
{
    private static readonly DateTimeOffset CreatedAtUtc = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PaymentExpiresAtUtc = CreatedAtUtc.AddMinutes(10);

    [Fact]
    public void StartPspInitialization_PersistsTimestampOnlyOnce()
    {
        var order = CreateOrder();
        var timestamp = CreatedAtUtc.AddSeconds(5);

        Assert.True(order.StartPspInitialization(TestMerchantId, timestamp));
        Assert.False(order.StartPspInitialization(Guid.NewGuid(), timestamp.AddSeconds(1)));
        Assert.Equal(PspInitializationStatus.InProgress, order.PspInitializationState);
        Assert.Equal(TestMerchantId, order.PspMerchantId);
        Assert.Equal(timestamp, order.PspMerchantTimestampUtc);
    }

    [Fact]
    public void StartPspInitialization_RejectsTimestampAtOrAfterOrderDeadline()
    {
        var order = CreateOrder();

        Assert.Throws<InvalidOperationException>(
            () => order.StartPspInitialization(TestMerchantId, PaymentExpiresAtUtc));
    }

    [Fact]
    public void MarkPspInitialized_IsIdempotentForSameTransactionAndRejectsDifferentId()
    {
        var order = CreateOrder();
        order.StartPspInitialization(TestMerchantId, CreatedAtUtc.AddSeconds(1));
        order.MarkPspInitializationUnknown();
        var pspTransactionId = Guid.NewGuid();

        Assert.True(order.MarkPspInitialized(pspTransactionId));
        Assert.False(order.MarkPspInitialized(pspTransactionId));
        Assert.Equal(PspInitializationStatus.Initialized, order.PspInitializationState);
        Assert.Equal(pspTransactionId, order.PspTransactionId);
        Assert.Throws<InvalidOperationException>(() => order.MarkPspInitialized(Guid.NewGuid()));
    }

    [Fact]
    public void LateTimeoutCannotOverwriteAlreadyInitializedState()
    {
        var order = CreateOrder();
        order.StartPspInitialization(TestMerchantId, CreatedAtUtc.AddSeconds(1));
        order.MarkPspInitialized(Guid.NewGuid());

        Assert.False(order.MarkPspInitializationUnknown());
        Assert.Equal(PspInitializationStatus.Initialized, order.PspInitializationState);
    }

    [Fact]
    public async Task Client_SendsExactContractAndMerchantAuthentication()
    {
        PspTransactionInitializationRequest? sentRequest = null;
        string? sentApiKey = null;
        var expected = CreatePspResponse();
        using var handler = new DelegateHttpMessageHandler(async (request, cancellationToken) =>
        {
            sentApiKey = request.Headers.GetValues(PspTransactionClient.MerchantApiKeyHeaderName).Single();
            sentRequest = await request.Content!.ReadFromJsonAsync<PspTransactionInitializationRequest>(
                cancellationToken: cancellationToken);
            return JsonResponse(HttpStatusCode.Created, expected);
        });
        using var httpClient = CreateHttpClient(handler);
        var client = new PspTransactionClient(httpClient, CreateOptions());
        var request = new PspTransactionInitializationRequest(
            TestMerchantId,
            Guid.NewGuid().ToString("N"),
            30_000,
            "RSD",
            CreatedAtUtc.AddSeconds(1),
            PaymentExpiresAtUtc);

        var response = await client.InitializeAsync(request, CancellationToken.None);

        Assert.Equal(request, sentRequest);
        Assert.Equal(TestApiKey, sentApiKey);
        Assert.Equal(expected.PspTransactionId, response.PspTransactionId);
    }

    [Fact]
    public async Task Client_ClassifiesTimeoutAndRedirectAsUnresolved()
    {
        using var timeoutHandler = new DelegateHttpMessageHandler(
            (_, _) => throw new TaskCanceledException("synthetic timeout"));
        using var timeoutClient = CreateHttpClient(timeoutHandler);
        var client = new PspTransactionClient(timeoutClient, CreateOptions());

        await Assert.ThrowsAsync<PspInitializationOutcomeUnknownException>(() =>
            client.InitializeAsync(CreateRequest(), CancellationToken.None));

        var redirectCalls = 0;
        using var redirectHandler = new DelegateHttpMessageHandler((_, _) =>
        {
            redirectCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect));
        });
        using var redirectClient = CreateHttpClient(redirectHandler);
        var redirectPspClient = new PspTransactionClient(redirectClient, CreateOptions());

        await Assert.ThrowsAsync<PspInitializationOutcomeUnknownException>(() =>
            redirectPspClient.InitializeAsync(CreateRequest(), CancellationToken.None));
        Assert.Equal(1, redirectCalls);
    }

    [Fact]
    public async Task Client_ClassifiesResponseBodyTransportFailureAsUnresolved()
    {
        using var handler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StreamContent(new FailingReadStream())
            }));
        using var httpClient = CreateHttpClient(handler);
        var client = new PspTransactionClient(httpClient, CreateOptions());

        await Assert.ThrowsAsync<PspInitializationOutcomeUnknownException>(() =>
            client.InitializeAsync(CreateRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task Client_ClassifiesTemporaryUnavailableAndDefinitiveRejectionSeparately()
    {
        using var unavailableHandler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var unavailableHttp = CreateHttpClient(unavailableHandler);
        var unavailableClient = new PspTransactionClient(unavailableHttp, CreateOptions());
        await Assert.ThrowsAsync<PspInitializationTemporarilyUnavailableException>(() =>
            unavailableClient.InitializeAsync(CreateRequest(), CancellationToken.None));

        using var rejectedHandler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        using var rejectedHttp = CreateHttpClient(rejectedHandler);
        var rejectedClient = new PspTransactionClient(rejectedHttp, CreateOptions());
        await Assert.ThrowsAsync<PspInitializationRejectedException>(() =>
            rejectedClient.InitializeAsync(CreateRequest(), CancellationToken.None));
    }

    private static ParkingOrder CreateOrder() => ParkingOrder.Create(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Guid.NewGuid(),
        ParkingOrderKind.Initial, null, 60, 30_000, "RSD", Guid.NewGuid().ToString("N"),
        CreatedAtUtc, PaymentExpiresAtUtc);

    private static PspTransactionInitializationRequest CreateRequest() => new(
        TestMerchantId, Guid.NewGuid().ToString("N"), 30_000, "RSD",
        CreatedAtUtc.AddSeconds(1), PaymentExpiresAtUtc);

    private static PspTransactionResponse CreatePspResponse() => new(
        Guid.NewGuid(), TestMerchantId, Guid.NewGuid().ToString("N"), 30_000, "RSD", "Pending",
        CreatedAtUtc.AddSeconds(2), PaymentExpiresAtUtc,
        $"https://localhost:7186/checkout/{new string('A', 43)}", false);

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, PspTransactionResponse response) =>
        new(status) { Content = JsonContent.Create(response) };

    private static HttpClient CreateHttpClient(HttpMessageHandler handler) => new(handler)
    {
        BaseAddress = new Uri("https://localhost:7186/")
    };

    private static IOptions<PspIntegrationOptions> CreateOptions() => Options.Create(
        new PspIntegrationOptions
        {
            BaseUrl = "https://localhost:7186",
            MerchantId = TestMerchantId,
            ApiKey = TestApiKey,
            TimeoutSeconds = 10
        });

    private const string TestApiKey = "synthetic-parking-merchant-api-key-for-tests";
    private static readonly Guid TestMerchantId = Guid.Parse("a1000000-0000-4000-8000-000000000001");

    private sealed class DelegateHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => send(request, cancellationToken);
    }

    private sealed class FailingReadStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) =>
            throw new IOException("synthetic response-body interruption");
        public override int Read(Span<byte> buffer) =>
            throw new IOException("synthetic response-body interruption");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("synthetic response-body interruption"));
        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken) =>
            Task.FromException<int>(new IOException("synthetic response-body interruption"));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
