namespace PSP.API.Application.Options;

public sealed class BankIntegrationOptions
{
    public const string SectionName = "BankIntegration";

    public string BaseUrl { get; set; } = string.Empty;
    public string MerchantId { get; set; } = string.Empty;
    public string? ApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 10;
}
