using System.Text.RegularExpressions;
using Serilog.Context;

namespace Bank.API.Security;

/// <summary>Removes the bearer form token from the request path before request logging.</summary>
public sealed class CheckoutTokenRedactionMiddleware(RequestDelegate next)
{
    public const string FormTokenItemKey = "Bank.CheckoutFormToken";
    private static readonly Regex TokenPattern = new("^[A-Za-z0-9_-]{40,50}$", RegexOptions.CultureInvariant);

    public async Task InvokeAsync(HttpContext context)
    {
        var segments = context.Request.Path.Value?
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (segments is { Length: >= 4 } &&
            string.Equals(segments[0], "bank", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(segments[1], "checkout", StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParse(segments[2], out var paymentId))
        {
            context.Items[FormTokenItemKey] = segments[3];
            context.Request.Path = $"/bank/checkout/{paymentId:D}/form";

            if (segments.Length != 4 || !context.Request.IsHttps || !TokenPattern.IsMatch(segments[3]))
            {
                context.Response.StatusCode = segments.Length == 4
                    ? StatusCodes.Status400BadRequest
                    : StatusCodes.Status404NotFound;
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                return;
            }
        }

        // The hosting layer may have captured the original URL in an ambient
        // logging scope before this middleware runs. Override that value for all
        // downstream logs after the path has been sanitized.
        using (LogContext.PushProperty("RequestPath", context.Request.Path.Value ?? string.Empty))
        {
            await next(context);
        }
    }
}
