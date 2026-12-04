using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using PSP.API.Application.Options;

namespace PSP.API.Security;

public sealed class PspMerchantApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptionsMonitor<PspOptions> pspOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "PspMerchantApiKey";
    public const string HeaderName = "X-Psp-Merchant-Key";
    public const string MerchantIdClaim = "sep_merchant_id";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Path.StartsWithSegments("/checkout") ||
            Context.Items.ContainsKey(CheckoutRequestPathRedactionMiddleware.CheckoutTokenItemKey))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!Request.Headers.TryGetValue(HeaderName, out var suppliedKeys) || suppliedKeys.Count != 1)
        {
            return Task.FromResult(AuthenticateResult.Fail("Valid merchant credentials are required."));
        }

        Guid? authenticatedMerchantId = null;
        foreach (var (configuredId, merchant) in pspOptions.CurrentValue.Merchants)
        {
            if (PspMerchantApiKeyValidator.IsValid(merchant.ApiKey, suppliedKeys[0]) &&
                Guid.TryParse(configuredId, out var merchantId))
            {
                authenticatedMerchantId = merchantId;
            }
        }

        if (authenticatedMerchantId is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Valid merchant credentials are required."));
        }

        var claims = new[] { new Claim(MerchantIdClaim, authenticatedMerchantId.Value.ToString("D")) };
        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(principal, SchemeName)));
    }
}
