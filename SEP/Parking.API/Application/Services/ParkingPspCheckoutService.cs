using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parking.API.Application.Models;
using Parking.API.Application.Options;
using Parking.API.Contracts;
using Parking.API.Domain.Entities;
using Parking.API.Domain.Enums;
using Parking.API.Infrastructure.Persistence;

namespace Parking.API.Application.Services;

/// <summary>
/// Persists the stable request before calling PSP.API. No SQL transaction is held
/// across the HTTP request; a retry always uses the same merchant order and payload.
/// </summary>
public sealed class ParkingPspCheckoutService(
    ParkingDbContext dbContext,
    PspTransactionClient pspClient,
    IOptions<PspIntegrationOptions> options,
    TimeProvider timeProvider)
{
    public async Task<ParkingCheckoutResult?> InitializeAsync(
        Guid userId,
        Guid parkingOrderId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Korisnički identitet nije validan.", nameof(userId));
        }

        var order = await LoadAndStartRequestAsync(userId, parkingOrderId, cancellationToken);
        if (order is null)
        {
            return null;
        }

        if (order.PspInitializationState == PspInitializationStatus.Rejected)
        {
            throw new PspInitializationRejectedException(
                "PSP je definitivno odbio inicijalizaciju. Za novi pokušaj potrebno je kreirati novi parking nalog.");
        }

        var merchantTimestampUtc = order.PspMerchantTimestampUtc
            ?? throw new InvalidOperationException("Parking nalog nema trajno sačuvan MerchantTimestamp.");
        var merchantId = order.PspMerchantId
            ?? throw new InvalidOperationException("Parking nalog nema trajno sačuvan PSP MerchantId.");
        var merchantOrderId = order.Id.ToString("N");
        var request = new PspTransactionInitializationRequest(
            merchantId,
            merchantOrderId,
            order.AmountMinor,
            order.Currency,
            merchantTimestampUtc,
            order.PaymentExpiresAtUtc);

        PspTransactionResponse response;
        try
        {
            response = await pspClient.InitializeAsync(request, cancellationToken);
        }
        catch (PspInitializationTemporarilyUnavailableException)
        {
            await PersistInitializationIssueAsync(
                userId, parkingOrderId, PspInitializationStatus.TemporarilyUnavailable, cancellationToken);
            throw;
        }
        catch (PspInitializationOutcomeUnknownException)
        {
            await PersistInitializationIssueAsync(
                userId, parkingOrderId, PspInitializationStatus.Unknown, cancellationToken);
            throw;
        }
        catch (PspInitializationRejectedException)
        {
            await PersistInitializationIssueAsync(
                userId, parkingOrderId, PspInitializationStatus.Rejected, cancellationToken);
            throw;
        }

        try
        {
            ValidateResponse(request, order, response);
        }
        catch (PspInitializationOutcomeUnknownException)
        {
            await PersistInitializationIssueAsync(
                userId, parkingOrderId, PspInitializationStatus.Unknown, cancellationToken);
            throw;
        }

        var initializedOrder = await PersistInitializedAsync(
            userId, parkingOrderId, response.PspTransactionId, cancellationToken);

        var checkoutUrl = string.Equals(response.Status, "Pending", StringComparison.Ordinal)
            ? response.CheckoutUrl
            : null;
        return new ParkingCheckoutResult(
            initializedOrder.Id,
            response.PspTransactionId,
            response.Status,
            checkoutUrl,
            response.IsReplay);
    }

    private async Task<ParkingOrder?> LoadAndStartRequestAsync(
        Guid userId,
        Guid parkingOrderId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            dbContext.ChangeTracker.Clear();
            var order = await dbContext.ParkingOrders.SingleOrDefaultAsync(
                item => item.Id == parkingOrderId && item.UserId == userId,
                cancellationToken);

            if (order is null)
            {
                return null;
            }

            if (order.Status != ParkingOrderStatus.PendingPayment)
            {
                throw new ParkingOrderCannotStartPaymentException(
                    "Samo parking nalog u statusu PendingPayment može započeti checkout.");
            }

            if (order.PspInitializationState == PspInitializationStatus.Rejected)
            {
                return order;
            }

            if (order.PspInitializationState != PspInitializationStatus.NotStarted)
            {
                return order;
            }

            var now = timeProvider.GetUtcNow();
            if (now >= order.PaymentExpiresAtUtc)
            {
                throw new ParkingOrderPaymentExpiredException(
                    "Rok parking naloga je istekao; nova PSP transakcija nije započeta.");
            }

            order.StartPspInitialization(options.Value.MerchantId, now);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return order;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                // Another request persisted the timestamp; reload and use its exact request data.
            }
        }

        throw new DbUpdateConcurrencyException(
            "PSP inicijalizacija nije mogla da sačuva stabilan zahtev posle ponovljenih konflikata.");
    }

    private async Task PersistInitializationIssueAsync(
        Guid userId,
        Guid parkingOrderId,
        PspInitializationStatus status,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            dbContext.ChangeTracker.Clear();
            var order = await LoadOwnedOrderAsync(userId, parkingOrderId, cancellationToken);
            if (order is null)
            {
                return;
            }

            var changed = status switch
            {
                PspInitializationStatus.TemporarilyUnavailable =>
                    order.MarkPspInitializationTemporarilyUnavailable(),
                PspInitializationStatus.Unknown => order.MarkPspInitializationUnknown(),
                PspInitializationStatus.Rejected => order.MarkPspInitializationRejected(),
                _ => throw new ArgumentOutOfRangeException(nameof(status))
            };

            if (!changed)
            {
                return;
            }

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                // A successful parallel response is reloaded and cannot be overwritten by a late failure.
            }
        }

        throw new DbUpdateConcurrencyException(
            "PSP inicijalizacioni status nije mogao biti sačuvan posle ponovljenih konflikata.");
    }

    private async Task<ParkingOrder> PersistInitializedAsync(
        Guid userId,
        Guid parkingOrderId,
        Guid pspTransactionId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            dbContext.ChangeTracker.Clear();
            var order = await LoadOwnedOrderAsync(userId, parkingOrderId, cancellationToken)
                ?? throw new InvalidOperationException("Parking nalog je nestao tokom PSP inicijalizacije.");
            var changed = order.MarkPspInitialized(pspTransactionId);
            if (!changed)
            {
                return order;
            }

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return order;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                // A parallel request may already have saved the same PSP transaction ID.
            }
        }

        throw new DbUpdateConcurrencyException(
            "PSP transaction ID nije mogao biti sačuvan posle ponovljenih konflikata.");
    }

    private async Task<ParkingOrder?> LoadOwnedOrderAsync(
        Guid userId,
        Guid parkingOrderId,
        CancellationToken cancellationToken) =>
        await dbContext.ParkingOrders.SingleOrDefaultAsync(
            item => item.Id == parkingOrderId && item.UserId == userId,
            cancellationToken);

    private void ValidateResponse(
        PspTransactionInitializationRequest request,
        ParkingOrder order,
        PspTransactionResponse response)
    {
        var validStatus = response.Status is "Pending" or "Expired" or "Reserved" or "Declined";
        var pendingHasValidUrl = response.Status != "Pending" ||
                                 response.CheckoutUrl is not null && IsAllowedCheckoutUrl(response.CheckoutUrl);

        if (response.PspTransactionId == Guid.Empty ||
            response.MerchantId != request.MerchantId ||
            !string.Equals(response.MerchantOrderId, order.Id.ToString("N"), StringComparison.Ordinal) ||
            response.AmountMinor != order.AmountMinor ||
            !string.Equals(response.Currency, order.Currency, StringComparison.Ordinal) ||
            response.PaymentExpiresAtUtc.ToUniversalTime() != order.PaymentExpiresAtUtc ||
            !validStatus || !pendingHasValidUrl)
        {
            throw new PspInitializationOutcomeUnknownException(
                "Odgovor PSP.API-ja ne odgovara zaključanom parking nalogu; ishod treba ponoviti istim zahtevom.");
        }
    }

    private bool IsAllowedCheckoutUrl(string value)
    {
        var configuredOrigin = new Uri(options.Value.BaseUrl, UriKind.Absolute);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var checkoutUri) ||
            checkoutUri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(checkoutUri.UserInfo) ||
            !string.IsNullOrEmpty(checkoutUri.Query) || !string.IsNullOrEmpty(checkoutUri.Fragment) ||
            !string.Equals(checkoutUri.GetLeftPart(UriPartial.Authority),
                configuredOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = checkoutUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 2 &&
               string.Equals(segments[0], "checkout", StringComparison.Ordinal) &&
               segments[1].Length == 43 &&
               segments[1].All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
    }
}
