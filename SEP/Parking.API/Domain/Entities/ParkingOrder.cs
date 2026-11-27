using Parking.API.Domain.Enums;

namespace Parking.API.Domain.Entities;

public sealed class ParkingOrder
{
    private ParkingOrder()
    {
    }

    private ParkingOrder(
        Guid id,
        Guid userId,
        Guid vehicleId,
        Guid zoneId,
        Guid? locationId,
        Guid tariffId,
        ParkingOrderKind kind,
        Guid? targetSessionId,
        int durationMinutes,
        long amountMinor,
        string currency,
        string idempotencyKey,
        DateTimeOffset createdAtUtc,
        DateTimeOffset paymentExpiresAtUtc,
        DateTimeOffset? sourceSessionExpiresAtUtc)
    {
        Id = id;
        UserId = userId;
        VehicleId = vehicleId;
        ZoneId = zoneId;
        LocationId = locationId;
        TariffId = tariffId;
        Kind = kind;
        TargetSessionId = targetSessionId;
        DurationMinutes = durationMinutes;
        AmountMinor = amountMinor;
        Currency = currency;
        IdempotencyKey = idempotencyKey;
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
        PaymentExpiresAtUtc = paymentExpiresAtUtc.ToUniversalTime();
        SourceSessionExpiresAtUtc = sourceSessionExpiresAtUtc?.ToUniversalTime();
        Status = ParkingOrderStatus.PendingPayment;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid VehicleId { get; private set; }
    public Guid ZoneId { get; private set; }
    public Guid? LocationId { get; private set; }
    public Guid TariffId { get; private set; }
    public ParkingOrderKind Kind { get; private set; }
    public Guid? TargetSessionId { get; private set; }
    public int DurationMinutes { get; private set; }
    public long AmountMinor { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public ParkingOrderStatus Status { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset PaymentExpiresAtUtc { get; private set; }
    public DateTimeOffset? SourceSessionExpiresAtUtc { get; private set; }
    public DateTimeOffset? AppliedAtUtc { get; private set; }

    public static ParkingOrder Create(
        Guid userId,
        Guid vehicleId,
        Guid zoneId,
        Guid? locationId,
        Guid tariffId,
        ParkingOrderKind kind,
        Guid? targetSessionId,
        int durationMinutes,
        long amountMinor,
        string currency,
        string idempotencyKey,
        DateTimeOffset createdAtUtc,
        DateTimeOffset paymentExpiresAtUtc,
        DateTimeOffset? sourceSessionExpiresAtUtc = null,
        Guid? id = null)
    {
        var orderId = id ?? Guid.NewGuid();
        EnsureGuid(orderId, nameof(id));
        EnsureGuid(userId, nameof(userId));
        EnsureGuid(vehicleId, nameof(vehicleId));
        EnsureGuid(zoneId, nameof(zoneId));
        EnsureGuid(tariffId, nameof(tariffId));

        if (locationId is Guid location)
        {
            EnsureGuid(location, nameof(locationId));
        }

        if (durationMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(durationMinutes), "Trajanje mora biti veće od nule.");
        }

        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amountMinor), "Iznos mora biti veći od nule.");
        }

        if (string.IsNullOrWhiteSpace(currency) ||
            currency.Length != 3 ||
            currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException(
                "Valuta mora biti ISO oznaka od tri velika slova.", nameof(currency));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new ArgumentException(
                "Idempotency ključ ne sme biti prazan.", nameof(idempotencyKey));
        }

        var createdUtc = createdAtUtc.ToUniversalTime();
        var paymentExpiresUtc = paymentExpiresAtUtc.ToUniversalTime();
        var sourceExpiresUtc = sourceSessionExpiresAtUtc?.ToUniversalTime();

        if (paymentExpiresUtc <= createdUtc)
        {
            throw new ArgumentException(
                "Rok za plaćanje mora biti nakon kreiranja naloga.", nameof(paymentExpiresAtUtc));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Nepoznata vrsta naloga.");
        }

        if (kind == ParkingOrderKind.Initial &&
            (targetSessionId is not null || sourceExpiresUtc is not null))
        {
            throw new ArgumentException(
                "Početni nalog ne može imati ciljnu sesiju ni njen rok isteka.");
        }

        if (kind == ParkingOrderKind.Extension)
        {
            if (targetSessionId is null)
            {
                throw new ArgumentException(
                    "Nalog za produženje mora imati ciljnu sesiju.", nameof(targetSessionId));
            }

            EnsureGuid(targetSessionId.Value, nameof(targetSessionId));

            if (sourceExpiresUtc is null)
            {
                throw new ArgumentException(
                    "Nalog za produženje mora zabeležiti tadašnji istek sesije.",
                    nameof(sourceSessionExpiresAtUtc));
            }
        }

        return new ParkingOrder(
            orderId, userId, vehicleId, zoneId, locationId, tariffId,
            kind, targetSessionId, durationMinutes, amountMinor, currency,
            idempotencyKey, createdUtc, paymentExpiresUtc, sourceExpiresUtc);
    }

    /// <summary>
    /// Records an authoritative payment confirmation using the provider's actual
    /// successful payment time. A payment at or after the deadline, or a late
    /// confirmation for an already expired or failed order, is routed to refund
    /// handling and is never applied. Transient PSP/network errors must not be
    /// reported through this method.
    /// </summary>
    /// <remarks>
    /// <paramref name="providerPaidAtUtc"/> must come from a trusted PSP or bank
    /// payment result. Do not substitute the time the webhook was received or
    /// processed. Repeating the same confirmation while Paid is idempotent. Confirmations
    /// received after Applied, RefundPending, or Refunded leave the order unchanged
    /// to prevent reactivation. The application layer must warn or reconcile those
    /// cases unless it has established that the confirmation is a duplicate; this
    /// entity has no payment-event identity with which to make that distinction.
    /// </remarks>
    public void MarkPaid(DateTimeOffset providerPaidAtUtc)
    {
        switch (Status)
        {
            case ParkingOrderStatus.PendingPayment:
                Status = providerPaidAtUtc.ToUniversalTime() < PaymentExpiresAtUtc
                    ? ParkingOrderStatus.Paid
                    : ParkingOrderStatus.RefundPending;
                break;
            case ParkingOrderStatus.Expired:
            case ParkingOrderStatus.Failed:
                Status = ParkingOrderStatus.RefundPending;
                break;
            case ParkingOrderStatus.Paid:
            case ParkingOrderStatus.Applied:
            case ParkingOrderStatus.RefundPending:
            case ParkingOrderStatus.Refunded:
                // A repeated payment confirmation cannot re-apply the service.
                break;
            default:
                throw InvalidTransition("Paid");
        }
    }

    public void MarkApplied(DateTimeOffset appliedAtUtc)
    {
        if (Status == ParkingOrderStatus.Applied)
        {
            return;
        }

        EnsureStatus(ParkingOrderStatus.Paid, "primeniti parking uslugu");
        AppliedAtUtc = appliedAtUtc.ToUniversalTime();
        Status = ParkingOrderStatus.Applied;
    }

    public void MarkFailed()
    {
        if (Status == ParkingOrderStatus.Failed)
        {
            return;
        }

        EnsureStatus(ParkingOrderStatus.PendingPayment, "označiti neuspešno plaćanje");
        Status = ParkingOrderStatus.Failed;
    }

    /// <summary>
    /// Expires a pending order once its payment deadline has passed.
    /// </summary>
    /// <remarks>
    /// Before calling this method, the application service must confirm that no
    /// successful payment was received. A timeout or transport error is not proof
    /// that payment failed.
    /// </remarks>
    public void MarkExpired(DateTimeOffset businessTimeUtc)
    {
        if (Status == ParkingOrderStatus.Expired)
        {
            return;
        }

        EnsureStatus(ParkingOrderStatus.PendingPayment, "isteći nalog");

        if (businessTimeUtc.ToUniversalTime() < PaymentExpiresAtUtc)
        {
            throw new InvalidOperationException(
                "Nalog ne može isteći pre roka za plaćanje.");
        }

        Status = ParkingOrderStatus.Expired;
    }

    /// <param name="paymentWasConfirmed">
    /// Must be true when requesting a refund from Failed or Expired, because those
    /// states normally mean no payment was received.
    /// </param>
    public void RequestRefund(bool paymentWasConfirmed = false)
    {
        if (Status is ParkingOrderStatus.RefundPending or ParkingOrderStatus.Refunded)
        {
            return;
        }

        if (Status == ParkingOrderStatus.Paid)
        {
            Status = ParkingOrderStatus.RefundPending;
            return;
        }

        if ((Status is ParkingOrderStatus.Expired or ParkingOrderStatus.Failed) && paymentWasConfirmed)
        {
            Status = ParkingOrderStatus.RefundPending;
            return;
        }

        throw InvalidTransition("zahtevati povraćaj novca");
    }

    public void MarkRefunded()
    {
        if (Status == ParkingOrderStatus.Refunded)
        {
            return;
        }

        EnsureStatus(ParkingOrderStatus.RefundPending, "potvrditi povraćaj novca");
        Status = ParkingOrderStatus.Refunded;
    }

    private static void EnsureGuid(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Identifikator ne sme biti prazan.", parameterName);
        }
    }

    private void EnsureStatus(ParkingOrderStatus expected, string operation)
    {
        if (Status != expected)
        {
            throw InvalidTransition(operation);
        }
    }

    private InvalidOperationException InvalidTransition(string operation) =>
        new($"Nije moguće {operation} kada je nalog u stanju {Status}.");
}
