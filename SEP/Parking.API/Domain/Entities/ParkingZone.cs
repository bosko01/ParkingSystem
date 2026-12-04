namespace Parking.API.Domain.Entities;

public sealed class ParkingZone
{
    private ParkingZone()
    {
    }

    private ParkingZone(
        Guid id,
        string code,
        string name,
        int minimumDurationMinutes,
        int maximumDurationMinutes,
        bool isActive)
    {
        Id = id;
        Code = code;
        Name = name;
        MinimumDurationMinutes = minimumDurationMinutes;
        MaximumDurationMinutes = maximumDurationMinutes;
        IsActive = isActive;
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public int MinimumDurationMinutes { get; private set; }
    public int MaximumDurationMinutes { get; private set; }
    public bool IsActive { get; private set; }

    public static ParkingZone Create(
        string code,
        string name,
        int minimumDurationMinutes,
        int maximumDurationMinutes,
        bool isActive = true,
        Guid? id = null)
    {
        var zoneId = id ?? Guid.NewGuid();
        if (zoneId == Guid.Empty)
        {
            throw new ArgumentException("Zona mora imati validan identifikator.", nameof(id));
        }

        var normalizedCode = NormalizeRequiredText(code, nameof(code), 32);
        var normalizedName = NormalizeRequiredText(name, nameof(name), 100);
        ValidateDurationRange(minimumDurationMinutes, maximumDurationMinutes);

        return new ParkingZone(
            zoneId, normalizedCode, normalizedName,
            minimumDurationMinutes, maximumDurationMinutes, isActive);
    }

    public bool AllowsDuration(int durationMinutes) =>
        IsActive && durationMinutes >= MinimumDurationMinutes &&
        durationMinutes <= MaximumDurationMinutes;

    internal static void ValidateDurationRange(int minimumDurationMinutes, int maximumDurationMinutes)
    {
        if (minimumDurationMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumDurationMinutes));
        }

        if (maximumDurationMinutes < minimumDurationMinutes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumDurationMinutes), "Maksimalno trajanje mora biti barem minimalno trajanje.");
        }
    }

    internal static string NormalizeRequiredText(string value, string parameterName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Vrednost je obavezna.", parameterName);
        }

        var normalized = value.Trim();
        if (normalized.Length > maxLength)
        {
            throw new ArgumentException($"Vrednost ne sme biti duža od {maxLength} znakova.", parameterName);
        }

        return normalized;
    }
}
