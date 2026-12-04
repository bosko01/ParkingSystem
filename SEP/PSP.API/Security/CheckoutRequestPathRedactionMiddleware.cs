namespace PSP.API.Security;

/// <summary>Hides bearer checkout tokens from the shared HTTP request path logger.</summary>
public sealed class CheckoutRequestPathRedactionMiddleware(RequestDelegate next)
{
    public const string CheckoutTokenItemKey = "Psp.CheckoutToken";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/checkout", out var remaining) ||
            string.IsNullOrEmpty(remaining.Value) || remaining.Value == "/")
        {
            await next(context);
            return;
        }

        var suppliedToken = remaining.Value.TrimStart('/');
        if (suppliedToken.Length > 0)
        {
            // Keep the entire suffix for log redaction. If extra path segments are
            // present, the checkout service rejects it as a malformed token.
            context.Items[CheckoutTokenItemKey] = suppliedToken;
        }

        // Redact before routing, authentication, and any logging middleware. The
        // controller retrieves the original token from HttpContext.Items instead.
        context.Request.Path = "/checkout/[redacted]";
        await next(context);
    }
}
