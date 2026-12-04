namespace Parking.API.Domain.Entities;

public sealed class Tariff
{
    private Tariff()
    {
    }

    private Tariff(
        Guid id,
        Guid zoneId,
        string code,
        string name,
        long pricePerMinuteMinor,
        string currency,
        int minimumDurationMinutes,
        int maximumDurationMinutes,
        bool isActive)
    {
        Id = id;
        ZoneId = zoneId;
        Code = code;
        Name = name;
        PricePerMinuteMinor = pricePerMinuteMinor;
        Currency = currency;
        MinimumDurationMinutes = minimumDurationMinutes;
        MaximumDurationMinutes = maximumDurationMinutes;
        IsActive = isActive;
    }

    public Guid Id { get; private set; }
    public Guid ZoneId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public long PricePerMinuteMinor { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public int MinimumDurationMinutes { get; private set; }
    public int MaximumDurationMinutes { get; private set; }
    public bool IsActive { get; private set; }

    public static Tariff Create(
        Guid zoneId,
        string code,
        string name,
        long pricePerMinuteMinor,
        string currency,
        int minimumDurationMinutes,
        int maximumDurationMinutes,
        bool isActive = true,
        Guid? id = null)
    {
        if (zoneId == Guid.Empty)
        {
            throw new ArgumentException("Tarifa mora pripadati validnoj zoni.", nameof(zoneId));
        }

        var tariffId = id ?? Guid.NewGuid();
        if (tariffId == Guid.Empty)
        {
            throw new ArgumentException("Tarifa mora imati validan identifikator.", nameof(id));
        }

        var normalizedCode = ParkingZone.NormalizeRequiredText(code, nameof(code), 32);
        var normalizedName = ParkingZone.NormalizeRequiredText(name, nameof(name), 100);
        if (pricePerMinuteMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pricePerMinuteMinor));
        }

        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3 ||
            currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException(
                "Valuta mora biti ISO oznaka od tri velika slova.", nameof(currency));
        }

        ParkingZone.ValidateDurationRange(minimumDurationMinutes, maximumDurationMinutes);

        return new Tariff(
            tariffId, zoneId, normalizedCode, normalizedName, pricePerMinuteMinor,
            currency, minimumDurationMinutes, maximumDurationMinutes, isActive);
    }

    public bool AllowsDuration(int durationMinutes) =>
        IsActive && durationMinutes >= MinimumDurationMinutes &&
        durationMinutes <= MaximumDurationMinutes;

    public long CalculateAmountMinor(int durationMinutes)
    {
        if (durationMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMinutes));
        }

        if (!AllowsDuration(durationMinutes))
        {
            throw new ArgumentOutOfRangeException(
                nameof(durationMinutes), "Trajanje nije dozvoljeno za ovu tarifu.");
        }

        return checked(PricePerMinuteMinor * durationMinutes);
    }
}
