using System.Text;
using Microsoft.Extensions.Options;

namespace Parking.API.Application.Options;

public sealed class PspIntegrationOptionsValidator : IValidateOptions<PspIntegrationOptions>
{
    public ValidateOptionsResult Validate(string? name, PspIntegrationOptions options)
    {
        var errors = new List<string>();
        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri) ||
            baseUri.Scheme != Uri.UriSchemeHttps || baseUri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(baseUri.UserInfo) || !string.IsNullOrEmpty(baseUri.Query) ||
            !string.IsNullOrEmpty(baseUri.Fragment))
        {
            errors.Add("Services:PspBaseUrl mora biti HTTPS origin bez kredencijala, putanje ili upita.");
        }

        if (options.MerchantId == Guid.Empty)
        {
            errors.Add("PspIntegration:MerchantId mora biti validan Parking MerchantId konfigurisan kod PSP-a.");
        }

        if (string.IsNullOrWhiteSpace(options.ApiKey) ||
            Encoding.UTF8.GetByteCount(options.ApiKey) < 32)
        {
            errors.Add("PspIntegration:ApiKey mora biti podešen van Git-a i imati najmanje 32 UTF-8 bajta.");
        }

        if (options.TimeoutSeconds is < 1 or > 60)
        {
            errors.Add("PspIntegration:TimeoutSeconds mora biti između 1 i 60.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
