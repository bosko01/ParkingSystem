using Parking.API.Domain.Enums;

namespace Parking.API.Domain.Entities;

public sealed class ParkingSession
{
    private ParkingSession() { }

    private ParkingSession(Guid id, Guid initialOrderId, Guid userId, Guid vehicleId, Guid zoneId,
        Guid? locationId, DateTimeOffset startsAtUtc, DateTimeOffset expiresAtUtc)
    {
        Id = Required(id, nameof(id)); InitialOrderId = Required(initialOrderId, nameof(initialOrderId));
        UserId = Required(userId, nameof(userId)); VehicleId = Required(vehicleId, nameof(vehicleId)); ZoneId = Required(zoneId, nameof(zoneId));
        if (locationId == Guid.Empty) throw new ArgumentException("LocationId cannot be empty.", nameof(locationId));
        StartsAtUtc = startsAtUtc.ToUniversalTime(); ExpiresAtUtc = expiresAtUtc.ToUniversalTime();
        if (ExpiresAtUtc <= StartsAtUtc) throw new ArgumentException("Expiry must be after start.", nameof(expiresAtUtc));
        LocationId = locationId; Status = ParkingSessionStatus.Active; RowVersion = [];
    }

    public Guid Id { get; private set; }
    public Guid InitialOrderId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid VehicleId { get; private set; }
    public Guid ZoneId { get; private set; }
    public Guid? LocationId { get; private set; }
    public DateTimeOffset StartsAtUtc { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public ParkingSessionStatus Status { get; private set; }
    public int ExtensionCount { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static ParkingSession CreatePaid(Guid id, Guid initialOrderId, Guid userId, Guid vehicleId,
        Guid zoneId, Guid? locationId, DateTimeOffset startsAtUtc, DateTimeOffset expiresAtUtc) =>
        new(id, initialOrderId, userId, vehicleId, zoneId, locationId, startsAtUtc, expiresAtUtc);

    public bool IsActiveAt(DateTimeOffset atUtc) => Status == ParkingSessionStatus.Active && atUtc.ToUniversalTime() < ExpiresAtUtc;

    /// <summary>Local mutation only; persistence transactions, idempotency and concurrency must be enforced by the application/database layer.</summary>
    public void Extend(DateTimeOffset nowUtc, int durationMinutes, int maxExtensions, int maxTotalDurationMinutes)
    {
        if (!IsActiveAt(nowUtc)) throw new InvalidOperationException("Only an unexpired active session can be extended.");
        if (durationMinutes <= 0) throw new ArgumentOutOfRangeException(nameof(durationMinutes));
        if (maxExtensions < 0) throw new ArgumentOutOfRangeException(nameof(maxExtensions));
        if (maxTotalDurationMinutes <= 0) throw new ArgumentOutOfRangeException(nameof(maxTotalDurationMinutes));
        if (ExtensionCount >= maxExtensions) throw new InvalidOperationException("Maximum extensions reached.");
        var expiry = ExpiresAtUtc.AddMinutes(durationMinutes);
        if (expiry - StartsAtUtc > TimeSpan.FromMinutes(maxTotalDurationMinutes)) throw new InvalidOperationException("Maximum total parking duration exceeded.");
        ExpiresAtUtc = expiry; ExtensionCount++;
    }

    public void Expire(DateTimeOffset nowUtc)
    {
        if (Status == ParkingSessionStatus.Expired) return;
        if (nowUtc.ToUniversalTime() < ExpiresAtUtc) throw new InvalidOperationException("Session has not expired.");
        Status = ParkingSessionStatus.Expired;
    }

    private static Guid Required(Guid value, string name) => value == Guid.Empty ? throw new ArgumentException("Identifier cannot be empty.", name) : value;
}
