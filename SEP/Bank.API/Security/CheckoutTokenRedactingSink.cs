using System.Text.RegularExpressions;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Bank.API.Security;

/// <summary>
/// Redacts bearer checkout tokens from structured log properties, including
/// request paths captured by the hosting layer before application middleware runs.
/// </summary>
public sealed class CheckoutTokenRedactingSink(Serilog.ILogger innerLogger) : ILogEventSink, IDisposable
{
    private static readonly Regex CheckoutUrlPattern = new(
        "(?<prefix>(?:https?://[^/]+)?/bank/checkout/[0-9a-fA-F-]{36}/)[A-Za-z0-9_-]{40,50}",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public void Emit(LogEvent logEvent)
    {
        var replacements = logEvent.Properties
            .Select(property =>
            {
                if (property.Value is not ScalarValue { Value: string value })
                {
                    return (property.Key, Value: (string?)null);
                }

                var redacted = CheckoutUrlPattern.Replace(value, "${prefix}[redacted]");
                return (property.Key, Value: string.Equals(value, redacted, StringComparison.Ordinal)
                    ? null
                    : redacted);
            })
            .Where(property => property.Value is not null)
            .ToArray();

        foreach (var (key, value) in replacements)
        {
            logEvent.AddOrUpdateProperty(new LogEventProperty(key, new ScalarValue(value)));
        }

        innerLogger.Write(logEvent);
    }

    public void Dispose()
    {
        if (innerLogger is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
