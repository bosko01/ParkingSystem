using System.Text.RegularExpressions;
using Parking.API.Domain.Enums;

namespace Parking.API.Domain.Entities;

public sealed class ParkingOrder
{
    private static readonly Regex CurrencyPattern = new("^[A-Z]{3}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private ParkingOrder() { }

    private ParkingOrder(Guid id, Guid userId, Guid vehicleId, Guid zoneId,
        Guid? locationId, Guid tariffId, ParkingOrderKind kind, Guid? targetSessionId,
        int durationMinutes, long amountMinor, string currency, string idempotencyKey,
        DateTimeOffset createdAtUtc, DateTimeOffset paymentExpiresAtUtc,
        DateTimeOffset? sourceSessionExpiresAtUtc)
    {
        Id = Required(id, nameof(id)); UserId = Required(userId, nameof(userId));
        VehicleId = Required(vehicleId, nameof(vehicleId)); ZoneId = Required(zoneId, nameof(zoneId));
        TariffId = Required(tariffId, nameof(tariffId));
        if (locationId == Guid.Empty) throw new ArgumentException("LocationId cannot be empty.", nameof(locationId));
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (durationMinutes <= 0) throw new ArgumentOutOfRangeException(nameof(durationMinutes));
        if (amountMinor <= 0) throw new ArgumentOutOfRangeException(nameof(amountMinor));
        if (currency is null || !CurrencyPattern.IsMatch(currency)) throw new ArgumentException("Currency must be three uppercase letters.", nameof(currency));
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        CreatedAtUtc = createdAtUtc.ToUniversalTime(); PaymentExpiresAtUtc = paymentExpiresAtUtc.ToUniversalTime();
        if (PaymentExpiresAtUtc <= CreatedAtUtc) throw new ArgumentException("Payment expiry must be after creation.", nameof(paymentExpiresAtUtc));
        if (kind == ParkingOrderKind.Initial && (targetSessionId is not null || sourceSessionExpiresAtUtc is not null))
            throw new ArgumentException("Initial orders cannot target a session.");
        if (kind == ParkingOrderKind.Extension &&
            (targetSessionId is null || targetSessionId == Guid.Empty || sourceSessionExpiresAtUtc is null))
            throw new ArgumentException("Extension orders require a target session and its expiry.");
        LocationId = locationId; Kind = kind; TargetSessionId = targetSessionId; DurationMinutes = durationMinutes;
        AmountMinor = amountMinor; Currency = currency; IdempotencyKey = idempotencyKey;
        Status = ParkingOrderStatus.PendingPayment; SourceSessionExpiresAtUtc = sourceSessionExpiresAtUtc?.ToUniversalTime();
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
    public string Currency { get; private set; } = null!;
    public ParkingOrderStatus Status { get; private set; }
    public string IdempotencyKey { get; private set; } = null!;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset PaymentExpiresAtUtc { get; private set; }
    public DateTimeOffset? SourceSessionExpiresAtUtc { get; private set; }
    public DateTimeOffset? AppliedAtUtc { get; private set; }

    public static ParkingOrder Create(Guid id, Guid userId, Guid vehicleId, Guid zoneId, Guid? locationId,
        Guid tariffId, ParkingOrderKind kind, Guid? targetSessionId, int durationMinutes, long amountMinor,
        string currency, string idempotencyKey, DateTimeOffset createdAtUtc, DateTimeOffset paymentExpiresAtUtc,
        DateTimeOffset? sourceSessionExpiresAtUtc = null) =>
        new(id, userId, vehicleId, zoneId, locationId, tariffId, kind, targetSessionId, durationMinutes,
            amountMinor, currency, idempotencyKey, createdAtUtc, paymentExpiresAtUtc, sourceSessionExpiresAtUtc);

    // A confirmed late/ambiguous payment is never applied; it requires reconciliation and refund.
    public void MarkPaid(DateTimeOffset confirmedAtUtc)
    {
        confirmedAtUtc = confirmedAtUtc.ToUniversalTime();
        if (Status == ParkingOrderStatus.Paid) return;
        if (Status == ParkingOrderStatus.PendingPayment)
        {
            Status = confirmedAtUtc > PaymentExpiresAtUtc
                ? ParkingOrderStatus.RefundPending
                : ParkingOrderStatus.Paid;
            return;
        }
        if (Status is ParkingOrderStatus.Expired or ParkingOrderStatus.Failed) { Status = ParkingOrderStatus.RefundPending; return; }
        throw InvalidTransition();
    }

    public void MarkApplied(DateTimeOffset appliedAtUtc)
    {
        if (Status == ParkingOrderStatus.Applied) return;
        Require(ParkingOrderStatus.Paid);
        AppliedAtUtc = appliedAtUtc.ToUniversalTime(); Status = ParkingOrderStatus.Applied;
    }
    public void MarkFailed() { if (Status == ParkingOrderStatus.Failed) return; Require(ParkingOrderStatus.PendingPayment); Status = ParkingOrderStatus.Failed; }
    public void MarkExpired(DateTimeOffset nowUtc) { if (Status == ParkingOrderStatus.Expired) return; Require(ParkingOrderStatus.PendingPayment); if (nowUtc.ToUniversalTime() < PaymentExpiresAtUtc) throw new InvalidOperationException("Payment deadline has not passed."); Status = ParkingOrderStatus.Expired; }
    public void RequestRefund() { if (Status == ParkingOrderStatus.RefundPending) return; if (Status is not (ParkingOrderStatus.Paid or ParkingOrderStatus.Expired or ParkingOrderStatus.Failed)) throw InvalidTransition(); Status = ParkingOrderStatus.RefundPending; }
    public void MarkRefunded() { if (Status == ParkingOrderStatus.Refunded) return; Require(ParkingOrderStatus.RefundPending); Status = ParkingOrderStatus.Refunded; }

    private void Require(ParkingOrderStatus expected) { if (Status != expected) throw InvalidTransition(); }
    private InvalidOperationException InvalidTransition() => new($"Transition from {Status} is not allowed.");
    private static Guid Required(Guid value, string name) => value == Guid.Empty ? throw new ArgumentException("Identifier cannot be empty.", name) : value;
}
