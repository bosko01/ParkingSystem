namespace Parking.API.Application.Options;

public sealed class PspIntegrationOptions
{
    public const string SectionName = "PspIntegration";

    public string BaseUrl { get; set; } = string.Empty;
    public Guid MerchantId { get; set; }
    public string? ApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 10;
}
