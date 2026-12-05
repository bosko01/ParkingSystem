using Bank.API.Security;
using Microsoft.AspNetCore.Http;
using Serilog;
using Serilog.Context;
using Serilog.Core;
using Serilog.Events;

namespace Bank.API.Tests;

public sealed class CheckoutTokenRedactionTests
{
    [Fact]
    public void RedactingSink_RemovesCheckoutTokenFromCapturedRequestPath()
    {
        var paymentId = Guid.NewGuid();
        var token = "a".PadRight(43, 'b');
        var originalPath = $"/bank/checkout/{paymentId:D}/{token}";
        var events = new List<LogEvent>();
        using var downstream = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.Sink(new CollectingSink(events))
            .CreateLogger();
        using var logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Enrich.FromLogContext()
            .WriteTo.Sink(new CheckoutTokenRedactingSink(downstream))
            .CreateLogger();

        using (LogContext.PushProperty("RequestPath", originalPath))
        {
            logger.Information("Checkout request processed");
        }

        var requestPath = events.Single().Properties["RequestPath"].ToString();
        Assert.Contains("[redacted]", requestPath, StringComparison.Ordinal);
        Assert.False(requestPath.Contains(token, StringComparison.Ordinal),
            "Checkout bearer token must not be written to log sinks.");
    }

    [Fact]
    public async Task InvokeAsync_CheckoutPathOverridesEarlierLoggingScope()
    {
        var paymentId = Guid.NewGuid();
        var token = "a".PadRight(43, 'b');
        var originalPath = $"/bank/checkout/{paymentId:D}/{token}";
        var events = new List<LogEvent>();
        using var logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Enrich.FromLogContext()
            .WriteTo.Sink(new CollectingSink(events))
            .CreateLogger();

        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = originalPath;
        var middleware = new CheckoutTokenRedactionMiddleware(_ =>
        {
            logger.Information("Checkout request processed");
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("RequestPath", originalPath))
        {
            await middleware.InvokeAsync(context);
        }

        var requestPath = events.Single().Properties["RequestPath"].ToString();
        Assert.Contains($"/bank/checkout/{paymentId:D}/form", requestPath, StringComparison.Ordinal);
        Assert.DoesNotContain(token, requestPath, StringComparison.Ordinal);
        Assert.Equal($"/bank/checkout/{paymentId:D}/form", context.Request.Path.Value);
    }

    private sealed class CollectingSink(List<LogEvent> events) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => events.Add(logEvent);
    }
}
