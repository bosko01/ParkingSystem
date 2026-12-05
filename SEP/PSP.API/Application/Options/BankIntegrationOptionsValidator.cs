using System.Text;
using Microsoft.Extensions.Options;

namespace PSP.API.Application.Options;

public sealed class BankIntegrationOptionsValidator : IValidateOptions<BankIntegrationOptions>
{
    public ValidateOptionsResult Validate(string? name, BankIntegrationOptions options)
    {
        var errors = new List<string>();
        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri) ||
            baseUri.Scheme != Uri.UriSchemeHttps || baseUri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(baseUri.UserInfo) || !string.IsNullOrEmpty(baseUri.Query) ||
            !string.IsNullOrEmpty(baseUri.Fragment))
        {
            errors.Add("BankIntegration:BaseUrl mora biti HTTPS origin bez kredencijala, putanje ili upita.");
        }

        if (string.IsNullOrWhiteSpace(options.MerchantId) || options.MerchantId.Length > 64 ||
            options.MerchantId.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
        {
            errors.Add("BankIntegration:MerchantId mora biti validan bankarski MERCHANT_ID.");
        }

        if (string.IsNullOrWhiteSpace(options.ApiKey) ||
            Encoding.UTF8.GetByteCount(options.ApiKey) < 32)
        {
            errors.Add("BankIntegration:ApiKey mora biti podešen izvan Git-a i imati najmanje 32 UTF-8 bajta.");
        }

        if (options.TimeoutSeconds is < 1 or > 60)
        {
            errors.Add("BankIntegration:TimeoutSeconds mora biti između 1 i 60.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
