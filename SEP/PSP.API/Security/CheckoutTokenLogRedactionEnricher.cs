using Microsoft.AspNetCore.Http;
using Serilog.Core;
using Serilog.Events;

namespace PSP.API.Security;

/// <summary>Redacts checkout bearer tokens from log properties captured before middleware runs.</summary>
public sealed class CheckoutTokenLogRedactionEnricher(IHttpContextAccessor httpContextAccessor)
    : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext?.Items.TryGetValue(
                CheckoutRequestPathRedactionMiddleware.CheckoutTokenItemKey,
                out var tokenValue) != true || tokenValue is not string token || token.Length == 0)
        {
            return;
        }

        foreach (var property in logEvent.Properties.ToArray())
        {
            if (property.Value is not ScalarValue { Value: string value } ||
                !value.Contains(token, StringComparison.Ordinal))
            {
                continue;
            }

            logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty(
                property.Key,
                value.Replace(token, "[redacted]", StringComparison.Ordinal)));
        }
    }
}
