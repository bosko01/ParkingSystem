using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PSP.API.Contracts;

namespace PSP.API.Application.Services;

/// <summary>Authenticated HTTP client for the configured Bank.API origin.</summary>
public sealed class BankApiClient(HttpClient httpClient)
{
    public const string ApiKeyHeaderName = "X-Bank-Api-Key";

    public async Task<BankPaymentInitializationResponse> InitializeAsync(
        BankPaymentInitializationRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () => httpClient.PostAsJsonAsync("api/bank/payments/initialize", request, cancellationToken),
            cancellationToken);

        if (response.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.OK))
        {
            ThrowForStatus(response.StatusCode, "inicijalizacije");
        }

        try
        {
            return await response.Content.ReadFromJsonAsync<BankPaymentInitializationResponse>(
                       cancellationToken: cancellationToken)
                   ?? throw new BankApiUnknownOutcomeException("Bank.API je vratio prazan odgovor.");
        }
        catch (JsonException)
        {
            throw new BankApiUnknownOutcomeException("Odgovor o bankarskoj inicijalizaciji nije validan JSON.");
        }
    }

    public async Task<BankPaymentStatusResponse> GetStatusAsync(
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () => httpClient.GetAsync($"api/bank/payments/{paymentId:D}", cancellationToken),
            cancellationToken);

        if (response.StatusCode != HttpStatusCode.OK)
        {
            ThrowForStatus(response.StatusCode, "čitanja statusa");
        }

        try
        {
            return await response.Content.ReadFromJsonAsync<BankPaymentStatusResponse>(
                       cancellationToken: cancellationToken)
                   ?? throw new BankApiUnknownOutcomeException("Bank.API je vratio prazan status.");
        }
        catch (JsonException)
        {
            throw new BankApiUnknownOutcomeException("Odgovor statusa Bank.API-ja nije validan JSON.");
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(
        Func<Task<HttpResponseMessage>> send,
        CancellationToken cancellationToken)
    {
        try
        {
            return await send();
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BankApiUnknownOutcomeException("Bank.API nije odgovorio u podešenom roku.", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new BankApiUnknownOutcomeException("Ishod zahteva prema Bank.API-ju nije poznat.", exception);
        }
    }

    private static void ThrowForStatus(HttpStatusCode statusCode, string operation)
    {
        var numericStatus = (int)statusCode;
        if (numericStatus is >= 300 and < 400)
        {
            // A redirect may be misconfigured or could follow a committed request. Do not
            // follow it with the bank API key or classify the payment as definitively rejected.
            throw new BankApiUnknownOutcomeException(
                $"Bank.API je vratio preusmerenje tokom {operation}; ishod zahteva se mora proveriti.");
        }

        if (statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
        {
            throw new BankApiTemporarilyUnavailableException(
                $"Bank.API trenutno nije dostupan za {operation} (HTTP {numericStatus}).");
        }

        if (numericStatus >= 500)
        {
            // A server error can arrive after the bank committed its transaction.
            throw new BankApiUnknownOutcomeException(
                $"Bank.API je vratio serversku grešku tokom {operation} (HTTP {numericStatus}).");
        }

        if (statusCode == HttpStatusCode.Conflict)
        {
            // A bank conflict means this PSP transaction ID already belongs to a different request;
            // its payment outcome must be reconciled, never treated as a clean rejection.
            throw new BankApiUnknownOutcomeException(
                "Bank.API je vratio konflikt za postojeći PSP transaction ID.");
        }

        throw new BankApiRejectedException(
            $"Bank.API je odbio zahtev za {operation} (HTTP {numericStatus}).");
    }
}

public sealed class BankApiTemporarilyUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class BankApiUnknownOutcomeException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class BankApiRejectedException(string message) : Exception(message);
