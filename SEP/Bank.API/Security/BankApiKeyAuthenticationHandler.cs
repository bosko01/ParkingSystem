using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Bank.API.Security;

public sealed class BankApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "BankApiKey";
    public const string HeaderName = "X-Bank-Api-Key";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var configuredKey = configuration["Bank:ApiKey"];

        if (!Request.Headers.TryGetValue(HeaderName, out var suppliedKeys) ||
            suppliedKeys.Count != 1 ||
            !BankApiKeyValidator.IsValid(configuredKey, suppliedKeys[0]))
        {
            // Missing configuration fails closed. Never log or echo either key.
            return Task.FromResult(AuthenticateResult.Fail("Valid bank API credentials are required."));
        }

        var claims = new[] { new Claim(ClaimTypes.Name, "AuthorizedPsp") };
        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
