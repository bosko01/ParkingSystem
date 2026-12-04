using Microsoft.AspNetCore.Http;
using PSP.API.Security;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace PSP.API.Tests;

public sealed class CheckoutTokenLogRedactionEnricherTests
{
    [Fact]
    public void Enrich_CheckoutRequest_ReplacesTokenInCapturedLogProperties()
    {
        const string token = "test-checkout-bearer-token";
        const string pathSuffix = token + "/unexpected";
        var contextAccessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext()
        };
        contextAccessor.HttpContext.Items[CheckoutRequestPathRedactionMiddleware.CheckoutTokenItemKey] = pathSuffix;

        var sink = new CollectingSink();
        using var logger = new LoggerConfiguration()
            .Enrich.With(new CheckoutTokenLogRedactionEnricher(contextAccessor))
            .WriteTo.Sink(sink)
            .CreateLogger();

        logger.Information("Request path {RequestPath}", $"/checkout/{pathSuffix}");

        var logEvent = Assert.Single(sink.Events);
        var renderedMessage = logEvent.RenderMessage();

        Assert.DoesNotContain(token, renderedMessage, StringComparison.Ordinal);
        Assert.Contains("/checkout/[redacted]", renderedMessage, StringComparison.Ordinal);
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
