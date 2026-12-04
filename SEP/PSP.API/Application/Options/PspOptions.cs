namespace PSP.API.Application.Options;

public sealed class PspOptions
{
    public const string SectionName = "Psp";

    public string CheckoutBaseUrl { get; set; } = "";
    public int CheckoutLifetimeMinutes { get; set; }
    public int MerchantTimestampFutureSkewMinutes { get; set; }
    public string? CheckoutTokenSigningKey { get; set; }
    public Dictionary<string, PspMerchantOptions> Merchants { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class PspMerchantOptions
{
    public string? ApiKey { get; set; }
    public string? SuccessUrl { get; set; }
    public string? FailedUrl { get; set; }
    public string? ErrorUrl { get; set; }
}
