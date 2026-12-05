using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Parking.API.Contracts;
using Parking.API.Application.Options;

namespace Parking.API.Application.Services;

/// <summary>Authenticated HTTP client for the configured PSP.API origin.</summary>
public sealed class PspTransactionClient(
    HttpClient httpClient,
    IOptions<PspIntegrationOptions> options)
{
    public const string MerchantApiKeyHeaderName = "X-Psp-Merchant-Key";

    public async Task<PspTransactionResponse> InitializeAsync(
        PspTransactionInitializationRequest request,
        CancellationToken cancellationToken)
    {
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/psp/transactions")
        {
            Content = JsonContent.Create(request)
        };
        httpRequest.Headers.Add(MerchantApiKeyHeaderName, options.Value.ApiKey!);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(httpRequest, cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PspInitializationOutcomeUnknownException(
                "PSP.API nije odgovorio u podešenom roku; ishod inicijalizacije je nepoznat.", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new PspInitializationOutcomeUnknownException(
                "Nije moguće potvrditi ishod zahteva prema PSP.API-ju.", exception);
        }

        using (response)
        {
            if (response.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.OK))
            {
                ThrowForStatus(response.StatusCode);
            }

            try
            {
                return await response.Content.ReadFromJsonAsync<PspTransactionResponse>(
                           cancellationToken: cancellationToken)
                       ?? throw new PspInitializationOutcomeUnknownException(
                           "PSP.API je vratio prazan odgovor o transakciji.");
            }
            catch (JsonException exception)
            {
                throw new PspInitializationOutcomeUnknownException(
                    "Odgovor PSP.API-ja nije validan JSON; transakcija se mora ponovo proveriti istim zahtevom.",
                    exception);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new PspInitializationOutcomeUnknownException(
                    "Čitanje odgovora PSP.API-ja je isteklo; ishod se mora ponovo proveriti istim zahtevom.",
                    exception);
            }
            catch (HttpRequestException exception)
            {
                throw new PspInitializationOutcomeUnknownException(
                    "Veza sa PSP.API-jem je prekinuta tokom čitanja odgovora; ishod se mora ponovo proveriti istim zahtevom.",
                    exception);
            }
            catch (IOException exception)
            {
                throw new PspInitializationOutcomeUnknownException(
                    "Odgovor PSP.API-ja nije mogao biti pročitan; ishod se mora ponovo proveriti istim zahtevom.",
                    exception);
            }
        }
    }

    private static void ThrowForStatus(HttpStatusCode statusCode)
    {
        var numericStatus = (int)statusCode;
        if (statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or
            HttpStatusCode.ServiceUnavailable)
        {
            throw new PspInitializationTemporarilyUnavailableException(
                $"PSP.API je privremeno nedostupan (HTTP {numericStatus}).");
        }

        if (numericStatus is >= 300 and < 400 || statusCode == HttpStatusCode.Conflict || numericStatus >= 500)
        {
            throw new PspInitializationOutcomeUnknownException(
                $"PSP.API je vratio HTTP {numericStatus}; rezultat transakcije nije bezbedno klasifikovati kao odbijen.");
        }

        throw new PspInitializationRejectedException(
            $"PSP.API je odbio zahtev za inicijalizaciju (HTTP {numericStatus}).");
    }
}

public sealed class PspInitializationTemporarilyUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class PspInitializationOutcomeUnknownException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class PspInitializationRejectedException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class ParkingOrderPaymentExpiredException(string message) : Exception(message);

public sealed class ParkingOrderCannotStartPaymentException(string message) : Exception(message);
