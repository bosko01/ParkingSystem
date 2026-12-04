namespace Parking.API.Domain.Entities;

public sealed class ParkingVehicle
{
    private ParkingVehicle()
    {
    }

    private ParkingVehicle(Guid id, Guid userId, string licensePlate, DateTimeOffset createdAtUtc)
    {
        Id = id;
        UserId = userId;
        LicensePlate = licensePlate;
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
        IsActive = true;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string LicensePlate { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public bool IsActive { get; private set; }

    public static ParkingVehicle Create(
        Guid userId,
        string licensePlate,
        DateTimeOffset createdAtUtc,
        Guid? id = null)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User identifikator ne sme biti prazan.", nameof(userId));
        }

        var normalizedPlate = NormalizeLicensePlate(licensePlate);
        if (normalizedPlate.Length is < 3 or > 15 ||
            normalizedPlate.Any(character =>
                !char.IsAsciiLetterOrDigit(character) && character != '-'))
        {
            throw new ArgumentException(
                "Registarska oznaka mora sadržati 3 do 15 slova, cifara ili crtica.",
                nameof(licensePlate));
        }

        var vehicleId = id ?? Guid.NewGuid();
        if (vehicleId == Guid.Empty)
        {
            throw new ArgumentException("Vozilo mora imati validan identifikator.", nameof(id));
        }

        return new ParkingVehicle(vehicleId, userId, normalizedPlate, createdAtUtc);
    }

    public void Deactivate() => IsActive = false;

    private static string NormalizeLicensePlate(string licensePlate)
    {
        if (string.IsNullOrWhiteSpace(licensePlate))
        {
            throw new ArgumentException("Registarska oznaka je obavezna.", nameof(licensePlate));
        }

        return string.Concat(licensePlate.Where(character => !char.IsWhiteSpace(character)))
            .ToUpperInvariant();
    }
}
