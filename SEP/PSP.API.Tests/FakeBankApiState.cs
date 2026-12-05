using System.Net;
using System.Net.Http.Json;
using PSP.API.Application.Services;
using PSP.API.Contracts;

namespace PSP.API.Tests;

public sealed class FakeBankApiState
{
    private readonly object _sync = new();
    private readonly Dictionary<Guid, FakeBankPayment> _payments = [];
    private readonly List<BankPaymentInitializationRequest> _requests = [];
    private int _initializationCalls;
    private int _serviceUnavailableNext;
    private int _redirectNextInitialization;

    public int InitializationCalls => Volatile.Read(ref _initializationCalls);

    public int PaymentCount
    {
        get
        {
            lock (_sync)
            {
                return _payments.Count;
            }
        }
    }

    public IReadOnlyList<BankPaymentInitializationRequest> InitializationRequests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToArray();
            }
        }
    }

    public bool TimeoutAfterFirstCreatedResponse { get; set; }
    public bool ReturnLegacyTransactionId { get; set; }

    public void MakeNextInitializationTemporarilyUnavailable() => Interlocked.Exchange(ref _serviceUnavailableNext, 1);
    public void RedirectNextInitialization() => Interlocked.Exchange(ref _redirectNextInitialization, 1);
    public bool ConsumeInitializationRedirect() => Interlocked.Exchange(ref _redirectNextInitialization, 0) == 1;

    public void SetPaymentStatus(
        Guid paymentId,
        int status,
        string? globalTransactionId = null,
        DateTimeOffset? acquirerTimestampUtc = null)
    {
        lock (_sync)
        {
            var item = _payments.Values.Single(payment => payment.PaymentId == paymentId);
            item.Status = status;
            item.GlobalTransactionId = globalTransactionId;
            item.AcquirerTimestampUtc = acquirerTimestampUtc;
        }
    }

    public BankPaymentInitializationResponse? HandleInitialization(
        BankPaymentInitializationRequest request,
        string suppliedApiKey,
        string expectedApiKey,
        out HttpStatusCode statusCode,
        out bool throwAfterBankCommit)
    {
        lock (_sync)
        {
            Interlocked.Increment(ref _initializationCalls);
            _requests.Add(request);
            throwAfterBankCommit = false;

            if (!string.Equals(suppliedApiKey, expectedApiKey, StringComparison.Ordinal))
            {
                statusCode = HttpStatusCode.Unauthorized;
                return null;
            }

            if (Interlocked.Exchange(ref _serviceUnavailableNext, 0) == 1)
            {
                statusCode = HttpStatusCode.ServiceUnavailable;
                return null;
            }

            var existing = _payments.GetValueOrDefault(request.PspTransactionId);
            if (existing is not null && existing.Request != request)
            {
                statusCode = HttpStatusCode.Conflict;
                return null;
            }

            if (existing is null)
            {
                var paymentId = Guid.NewGuid();
                var formExpires = Min(DateTimeOffset.UtcNow.AddMinutes(10), request.PaymentExpiresAtUtc);
                existing = new FakeBankPayment(
                    request,
                    paymentId,
                    $"https://bank.example/bank/checkout/{paymentId:D}/{new string('A', 43)}",
                    formExpires);
                _payments.Add(request.PspTransactionId, existing);
                statusCode = HttpStatusCode.Created;
                if (TimeoutAfterFirstCreatedResponse)
                {
                    TimeoutAfterFirstCreatedResponse = false;
                    throwAfterBankCommit = true;
                }
            }
            else
            {
                statusCode = HttpStatusCode.OK;
            }

            return ToInitializationResponse(existing, statusCode == HttpStatusCode.OK);
        }
    }

    public BankPaymentStatusResponse? FindStatus(Guid paymentId, string suppliedApiKey, string expectedApiKey)
    {
        if (!string.Equals(suppliedApiKey, expectedApiKey, StringComparison.Ordinal))
        {
            return null;
        }

        lock (_sync)
        {
            var payment = _payments.Values.SingleOrDefault(item => item.PaymentId == paymentId);
            if (payment is null)
            {
                return null;
            }

            return new BankPaymentStatusResponse(
                payment.PaymentId,
                payment.Request.PspTransactionId,
                payment.Request.AmountMinor,
                payment.Request.Currency,
                payment.Status,
                null,
                ReturnLegacyTransactionId ? "!LEGACY!" : payment.GlobalTransactionId,
                payment.Status == 1 ? payment.AcquirerTimestampUtc : null,
                payment.Status == 1 ? payment.AcquirerTimestampUtc : null);
        }
    }

    private static BankPaymentInitializationResponse ToInitializationResponse(FakeBankPayment payment, bool isReplay) => new(
        payment.PaymentId,
        payment.Request.PspTransactionId,
        payment.Request.AmountMinor,
        payment.Request.Currency,
        3,
        payment.Request.PaymentExpiresAtUtc,
        payment.FormExpiresAtUtc,
        payment.PaymentUrl,
        isReplay);

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;

    private sealed class FakeBankPayment(
        BankPaymentInitializationRequest request,
        Guid paymentId,
        string paymentUrl,
        DateTimeOffset formExpiresAtUtc)
    {
        public BankPaymentInitializationRequest Request { get; } = request;
        public Guid PaymentId { get; } = paymentId;
        public string PaymentUrl { get; } = paymentUrl;
        public DateTimeOffset FormExpiresAtUtc { get; } = formExpiresAtUtc;
        public int Status { get; set; } = 3;
        public string? GlobalTransactionId { get; set; }
        public DateTimeOffset? AcquirerTimestampUtc { get; set; }
    }
}

internal sealed class FakeBankApiHandler(FakeBankApiState state, string expectedApiKey) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var suppliedKey = request.Headers.TryGetValues(BankApiClient.ApiKeyHeaderName, out var values)
            ? values.SingleOrDefault() ?? string.Empty
            : string.Empty;

        if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/api/bank/payments/initialize")
        {
            var payload = await request.Content!.ReadFromJsonAsync<BankPaymentInitializationRequest>(
                cancellationToken: cancellationToken);
            Assert.NotNull(payload);
            if (state.ConsumeInitializationRedirect())
            {
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri("https://redirect.example/collect") }
                };
            }

            var response = state.HandleInitialization(payload, suppliedKey, expectedApiKey, out var status, out var throwAfterCommit);
            if (throwAfterCommit)
            {
                throw new HttpRequestException("Simulated lost response after bank commit.");
            }

            return response is null
                ? new HttpResponseMessage(status)
                : new HttpResponseMessage(status) { Content = JsonContent.Create(response) };
        }

        if (request.Method == HttpMethod.Get &&
            Guid.TryParse(request.RequestUri?.Segments.LastOrDefault()?.TrimEnd('/'), out var paymentId))
        {
            var response = state.FindStatus(paymentId, suppliedKey, expectedApiKey);
            return response is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(response) };
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
