namespace Bank.API.Application.Services;

public sealed class BankPaymentOptions
{
    public const string SectionName = "Bank";

    public string MerchantId { get; set; } = string.Empty;
    public string PublicBaseUrl { get; set; } = string.Empty;
    public string CheckoutTokenKey { get; set; } = string.Empty;
    public string PanFingerprintKey { get; set; } = string.Empty;
}
