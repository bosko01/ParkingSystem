
using SEP.Contracts;
using SEP.Observability;
using Bank.API.Application.Services;
using Bank.API.Infrastructure.Persistence;
using Bank.API.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Serilog;
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

// ==========================================
// 1. LOGGING KONFIGURACIJA
// ==========================================

builder.AddSepLogging("Bank.API");

// Hosting scopes may capture the original URL before the request middleware can
// rewrite it. Redact checkout bearer tokens at the Serilog sink as a final guard.
var configuredLogger = Log.Logger;
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Verbose()
    .WriteTo.Sink(new CheckoutTokenRedactingSink(configuredLogger))
    .CreateLogger();

// ==========================================
// 2. REGISTRACIJA SERVISA
// ==========================================

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "__Host-BankAntiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Path = "/";
    options.FormFieldName = "__RequestVerificationToken";
});
builder.Services.AddDbContext<BankDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("BankDatabase")
        ?? throw new InvalidOperationException(
            "BankDatabase connection string nije konfigurisan.")));
builder.Services.AddScoped<BankPaymentProcessingService>();
builder.Services.AddScoped<BankSyntheticCardSeeder>();
builder.Services.Configure<BankPaymentOptions>(
    builder.Configuration.GetSection(BankPaymentOptions.SectionName));
builder.Services.AddSingleton<BankPaymentSecurityService>();
builder.Services.AddSingleton(new DevelopmentSyntheticSecurityCodeVerifier(builder.Environment.IsDevelopment()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services
    .AddAuthentication(BankApiKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, BankApiKeyAuthenticationHandler>(
        BankApiKeyAuthenticationHandler.SchemeName,
        _ => { });
builder.Services.AddAuthorization();

// ==========================================
// 3. POKRETANJE APLIKACIJE
// ==========================================

try
{
    Log.Information("Pokretanje Bank.API");

    var app = builder.Build();

    // ======================================
    // 4. HTTP REQUEST LOGGING
    // ======================================

    // Redact the bearer form token before any HTTP request logging runs.
    app.UseMiddleware<CheckoutTokenRedactionMiddleware>();
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/bank/checkout"))
        {
            context.Response.Headers.CacheControl = "no-store, no-cache";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";
        }

        await next();
    });
    app.UseSepRequestLogging();

    // ======================================
    // 5. DEVELOPMENT ENDPOINTS
    // ======================================

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();

        // Provera da li Bank.API radi
        app.MapGet("/debug/ping",
            (ILogger<Program> logger) =>
            {
                var traceId =
                    Activity.Current?.TraceId.ToString();

                logger.LogInformation(
                    "Bank testni zahtev. TraceId: {TraceId}",
                    traceId);

                return Results.Ok(new
                {
                    Message = "Bank API radi!",
                    Service = "Bank.API",
                    TraceId = traceId,
                    Timestamp = DateTimeOffset.UtcNow
                });
            });

        // ==================================
        // DISTRIBUTED TRACING TEST
        // ==================================

        // Ovaj endpoint poziva PSP.API
        // kako bismo proverili da li se
        // TraceId prenosi izmedju servisa.

        app.MapGet("/debug/trace",
            (ILogger<Program> logger) =>
            {
                var traceId =
                    Activity.Current?.TraceId.ToString();

                logger.LogInformation(
                    "Banka primila zahtev. TraceId: {TraceId}",
                    traceId);

                return Results.Ok(
                    new DebugTraceResponse(
                        Service: "Bank.API",
                        TraceId: traceId,
                        Message: "Banka je primila zahtev."
                    )
                );
            });
    }

    // ======================================
    // 6. HTTP PIPELINE
    // ======================================

    app.UseHttpsRedirection();

    // CheckoutTokenRedactionMiddleware rewrites the bearer-token URL to the
    // controller route, so endpoint routing must run after that rewrite.
    app.UseRouting();
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapControllers();

    // Explicit opt-in only. The synthetic PAN and holder name are read from local
    // User Secrets/environment configuration and are not persisted or logged.
    if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Bank:SeedSyntheticCard"))
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<BankSyntheticCardSeeder>().SeedAsync();
    }

    Log.Information("Bank.API konfigurisan");

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(
        ex,
        "Kriticna greska u Bank.API");

    throw;
}
finally
{
    // Upis preostalih logova pre gasenja
    Log.CloseAndFlush();
}

public partial class Program { }
