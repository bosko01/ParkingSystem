using Parking.API.Domain.Enums;

namespace Parking.API.Domain.Entities;

public sealed class ParkingSession
{
    private byte[] _rowVersion = [];

    private ParkingSession()
    {
    }

    private ParkingSession(
        Guid id,
        Guid initialOrderId,
        Guid userId,
        Guid vehicleId,
        Guid zoneId,
        Guid? locationId,
        DateTimeOffset startsAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        Id = id;
        InitialOrderId = initialOrderId;
        UserId = userId;
        VehicleId = vehicleId;
        ZoneId = zoneId;
        LocationId = locationId;
        StartsAtUtc = startsAtUtc.ToUniversalTime();
        ExpiresAtUtc = expiresAtUtc.ToUniversalTime();
        Status = ParkingSessionStatus.Active;
        ExtensionCount = 0;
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

    /// <summary>
    /// Reserved for a future SQL Server rowversion mapping. It is not generated
    /// or incremented by this domain model.
    /// </summary>
    public byte[] RowVersion
    {
        get => (byte[])_rowVersion.Clone();
        private set => _rowVersion = value is null ? [] : (byte[])value.Clone();
    }

    /// <summary>
    /// Creates a session from an initial order whose payment was authoritatively
    /// confirmed. The application layer must persist this together with marking
    /// the order Applied in one future database transaction.
    /// </summary>
    /// <remarks>
    /// The EF Core phase must add a unique index on InitialOrderId, atomically
    /// create the session and mark its order Applied, make activation requests
    /// idempotent, and include an integration test that tries to activate the
    /// same order twice.
    /// </remarks>
    public static ParkingSession CreateFromPaidOrder(
        ParkingOrder initialOrder,
        DateTimeOffset startsAtUtc,
        Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(initialOrder);

        if (initialOrder.Kind != ParkingOrderKind.Initial)
        {
            throw new ArgumentException(
                "Parking sesija mora biti kreirana početnim nalogom.", nameof(initialOrder));
        }

        if (initialOrder.Status != ParkingOrderStatus.Paid)
        {
            throw new InvalidOperationException(
                "Sesija može biti aktivirana tek nakon potvrđene naplate naloga.");
        }

        var startsUtc = startsAtUtc.ToUniversalTime();
        var expiresUtc = startsUtc.AddMinutes(initialOrder.DurationMinutes);

        return Create(
            id ?? Guid.NewGuid(), initialOrder.Id, initialOrder.UserId,
            initialOrder.VehicleId, initialOrder.ZoneId, initialOrder.LocationId,
            startsUtc, expiresUtc);
    }

    /// <summary>
    /// Creates an active session with validated identifiers and a positive period.
    /// </summary>
    private static ParkingSession Create(
        Guid id,
        Guid initialOrderId,
        Guid userId,
        Guid vehicleId,
        Guid zoneId,
        Guid? locationId,
        DateTimeOffset startsAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        EnsureGuid(id, nameof(id));
        EnsureGuid(initialOrderId, nameof(initialOrderId));
        EnsureGuid(userId, nameof(userId));
        EnsureGuid(vehicleId, nameof(vehicleId));
        EnsureGuid(zoneId, nameof(zoneId));

        if (locationId is Guid location)
        {
            EnsureGuid(location, nameof(locationId));
        }

        if (expiresAtUtc.ToUniversalTime() <= startsAtUtc.ToUniversalTime())
        {
            throw new ArgumentException("Istek sesije mora biti nakon njenog početka.",
                nameof(expiresAtUtc));
        }

        return new ParkingSession(
            id, initialOrderId, userId, vehicleId, zoneId, locationId,
            startsAtUtc, expiresAtUtc);
    }

    /// <summary>
    /// Extends an active session from its current expiry. Limits come from the
    /// parking zone; this in-memory operation does not provide concurrency or
    /// duplicate-request protection without a database transaction and constraints.
    /// </summary>
    public void Extend(
        TimeSpan extensionDuration,
        DateTimeOffset businessTimeUtc,
        int maximumExtensionCount,
        TimeSpan maximumTotalDuration)
    {
        if (extensionDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(extensionDuration), "Trajanje produženja mora biti pozitivno.");
        }

        if (maximumExtensionCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumExtensionCount));
        }

        if (maximumTotalDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumTotalDuration));
        }

        if (!IsActiveAt(businessTimeUtc))
        {
            throw new InvalidOperationException(
                "Moguće je produžiti samo aktivnu sesiju kojoj još nije istekao rok.");
        }

        if (ExtensionCount >= maximumExtensionCount)
        {
            throw new InvalidOperationException("Dostignut je maksimalan broj produženja.");
        }

        var newExpiry = ExpiresAtUtc.Add(extensionDuration);
        var maximumExpiry = StartsAtUtc.Add(maximumTotalDuration);

        if (newExpiry <= ExpiresAtUtc)
        {
            throw new ArgumentOutOfRangeException(
                nameof(extensionDuration), "Produženje mora pomeriti vreme isteka unapred.");
        }

        if (newExpiry > maximumExpiry)
        {
            throw new InvalidOperationException(
                "Produženje bi prekoračilo maksimalno ukupno trajanje parkinga.");
        }

        ExpiresAtUtc = newExpiry;
        ExtensionCount++;
    }

    public void Expire(DateTimeOffset businessTimeUtc)
    {
        if (Status == ParkingSessionStatus.Expired)
        {
            return;
        }

        if (businessTimeUtc.ToUniversalTime() < ExpiresAtUtc)
        {
            throw new InvalidOperationException("Sesija ne može isteći pre roka isteka.");
        }

        Status = ParkingSessionStatus.Expired;
    }

    public bool IsActiveAt(DateTimeOffset businessTimeUtc) =>
        Status == ParkingSessionStatus.Active &&
        StartsAtUtc <= businessTimeUtc.ToUniversalTime() &&
        businessTimeUtc.ToUniversalTime() < ExpiresAtUtc;

    private static void EnsureGuid(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Identifikator ne sme biti prazan.", parameterName);
        }
    }
}
