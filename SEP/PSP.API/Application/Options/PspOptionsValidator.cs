using System.Text;
using Microsoft.Extensions.Options;

namespace PSP.API.Application.Options;

public sealed class PspOptionsValidator : IValidateOptions<PspOptions>
{
    public ValidateOptionsResult Validate(string? name, PspOptions options)
    {
        var errors = new List<string>();
        if (!IsHttpsUrl(options.CheckoutBaseUrl, allowPath: false))
        {
            errors.Add("Psp:CheckoutBaseUrl mora biti HTTPS origin bez kredencijala ili fragmenta.");
        }

        if (options.CheckoutLifetimeMinutes is < 1 or > 10)
        {
            errors.Add("Psp:CheckoutLifetimeMinutes mora biti između 1 i 10.");
        }

        if (options.MerchantTimestampFutureSkewMinutes is < 0 or > 15)
        {
            errors.Add("Psp:MerchantTimestampFutureSkewMinutes mora biti između 0 i 15.");
        }

        if (string.IsNullOrWhiteSpace(options.CheckoutTokenSigningKey) ||
            Encoding.UTF8.GetByteCount(options.CheckoutTokenSigningKey) < 32)
        {
            errors.Add("Psp:CheckoutTokenSigningKey mora imati najmanje 32 UTF-8 bajta i biti unet izvan Git-a.");
        }

        if (options.Merchants.Count == 0)
        {
            errors.Add("Psp:Merchants mora sadržati najmanje jednog konfigurisanog trgovca.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (merchantId, merchantOptions) in options.Merchants)
        {
            if (!Guid.TryParse(merchantId, out var id) || id == Guid.Empty)
            {
                errors.Add($"Psp:Merchants sadrži neispravan MerchantId '{merchantId}'.");
            }

            if (string.IsNullOrWhiteSpace(merchantOptions.ApiKey) ||
                Encoding.UTF8.GetByteCount(merchantOptions.ApiKey) < 32)
            {
                errors.Add($"API ključ za Merchant '{merchantId}' mora imati najmanje 32 UTF-8 bajta.");
            }
            else if (!keys.Add(merchantOptions.ApiKey))
            {
                errors.Add("Svaki Merchant mora imati jedinstven API ključ.");
            }

            if (!IsHttpsUrl(merchantOptions.SuccessUrl, allowPath: true) ||
                !IsHttpsUrl(merchantOptions.FailedUrl, allowPath: true) ||
                !IsHttpsUrl(merchantOptions.ErrorUrl, allowPath: true) ||
                merchantOptions.SuccessUrl!.Length > 2048 ||
                merchantOptions.FailedUrl!.Length > 2048 ||
                merchantOptions.ErrorUrl!.Length > 2048)
            {
                errors.Add($"SuccessUrl, FailedUrl i ErrorUrl za Merchant '{merchantId}' moraju biti HTTPS URL-ovi bez kredencijala ili fragmenta.");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    public static bool IsHttpsUrl(string? value, bool allowPath)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        return allowPath || (uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.Query));
    }
}
