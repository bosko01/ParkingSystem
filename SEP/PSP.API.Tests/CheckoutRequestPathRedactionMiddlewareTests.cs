using Microsoft.AspNetCore.Http;
using PSP.API.Security;

namespace PSP.API.Tests;

public sealed class CheckoutRequestPathRedactionMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_MasksTokenBeforeDownstreamMiddlewareCanLogPath()
    {
        const string checkoutToken = "synthetic-checkout-token-value";
        PathString pathSeenDownstream = default;
        string? tokenSeenDownstream = null;
        var context = new DefaultHttpContext();
        context.Request.Path = $"/checkout/{checkoutToken}";

        var middleware = new CheckoutRequestPathRedactionMiddleware(httpContext =>
        {
            pathSeenDownstream = httpContext.Request.Path;
            tokenSeenDownstream = httpContext.Items[
                CheckoutRequestPathRedactionMiddleware.CheckoutTokenItemKey] as string;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.Equal("/checkout/[redacted]", pathSeenDownstream.Value);
        Assert.Equal(checkoutToken, tokenSeenDownstream);
        Assert.Equal("/checkout/[redacted]", context.Request.Path.Value);
    }

    [Fact]
    public async Task InvokeAsync_MalformedPathWithExtraSegment_StillMarksEntireSuffixForRedaction()
    {
        const string checkoutToken = "synthetic-checkout-token-value";
        const string malformedSuffix = checkoutToken + "/extra";
        string? suffixSeenDownstream = null;
        var context = new DefaultHttpContext();
        context.Request.Path = $"/checkout/{malformedSuffix}";

        var middleware = new CheckoutRequestPathRedactionMiddleware(httpContext =>
        {
            suffixSeenDownstream = httpContext.Items[
                CheckoutRequestPathRedactionMiddleware.CheckoutTokenItemKey] as string;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.Equal(malformedSuffix, suffixSeenDownstream);
        Assert.Equal("/checkout/[redacted]", context.Request.Path.Value);
    }
}
