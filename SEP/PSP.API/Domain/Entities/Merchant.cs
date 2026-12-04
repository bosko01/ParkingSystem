namespace PSP.API.Domain.Entities;

public sealed class Merchant
{
    public static readonly Guid DevelopmentParkingMerchantId =
        Guid.Parse("a1000000-0000-4000-8000-000000000001");

    private Merchant()
    {
    }

    private Merchant(Guid id, string displayName, bool isActive)
    {
        Id = id;
        DisplayName = displayName;
        IsActive = isActive;
    }

    public Guid Id { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }

    public static Merchant Create(Guid id, string displayName, bool isActive = true)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Merchant identitet ne sme biti prazan.", nameof(id));
        }

        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > 160)
        {
            throw new ArgumentException("Naziv trgovca je obavezan i najviše 160 karaktera.",
                nameof(displayName));
        }

        return new Merchant(id, displayName.Trim(), isActive);
    }
}
