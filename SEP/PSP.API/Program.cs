using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using PSP.API.Application.Options;
using PSP.API.Application.Services;
using PSP.API.Infrastructure.Persistence;
using PSP.API.Security;
using SEP.Contracts;
using SEP.Observability;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.AddSepLogging("PSP.API");
var httpContextAccessor = new HttpContextAccessor();
builder.Services.AddSingleton<IHttpContextAccessor>(httpContextAccessor);
Log.Logger = Log.Logger.ForContext(new CheckoutTokenLogRedactionEnricher(httpContextAccessor));

builder.Services.AddControllers();
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "__Host-PspCheckoutAntiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Path = "/";
    options.FormFieldName = "__RequestVerificationToken";
});
builder.Services.AddOpenApi();
builder.Services.AddDbContext<PspDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("PspDatabase")
        ?? throw new InvalidOperationException("PspDatabase connection string nije konfigurisan.")));
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<CheckoutTokenService>();
builder.Services.AddScoped<PspPaymentInitializationService>();
builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<PspOptions>, PspOptionsValidator>();
builder.Services.AddOptions<PspOptions>()
    .Bind(builder.Configuration.GetSection(PspOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<BankIntegrationOptions>,
    BankIntegrationOptionsValidator>();
builder.Services.AddOptions<BankIntegrationOptions>()
    .Bind(builder.Configuration.GetSection(BankIntegrationOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddHttpClient<BankApiClient>((services, client) =>
{
    var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<BankIntegrationOptions>>().Value;
    client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
    client.DefaultRequestHeaders.Add(BankApiClient.ApiKeyHeaderName, options.ApiKey);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    // Do not forward the bank API key to an origin returned in an HTTP redirect.
    AllowAutoRedirect = false
});
builder.Services.AddScoped<PspBankPaymentService>();

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = PspMerchantApiKeyAuthenticationHandler.SchemeName;
        options.DefaultChallengeScheme = PspMerchantApiKeyAuthenticationHandler.SchemeName;
    })
    .AddScheme<AuthenticationSchemeOptions, PspMerchantApiKeyAuthenticationHandler>(
        PspMerchantApiKeyAuthenticationHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();

// Existing PSP -> Bank diagnostic communication remains available unchanged.
builder.Services.AddHttpClient("Bank", client =>
{
    var bankUrl = builder.Configuration["Services:BankBaseUrl"]
        ?? throw new InvalidOperationException("BankBaseUrl nije konfigurisan.");

    client.BaseAddress = new Uri(bankUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(10);
});

try
{
    Log.Information("Pokretanje PSP.API");
    var app = builder.Build();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.MapGet("/debug/ping", (ILogger<Program> logger) =>
        {
            var traceId = Activity.Current?.TraceId.ToString();
            logger.LogInformation("PSP testni zahtev. TraceId: {TraceId}", traceId);
            return Results.Ok(new
            {
                Message = "PSP API radi!",
                Service = "PSP.API",
                TraceId = traceId,
                Timestamp = DateTimeOffset.UtcNow
            });
        });

        app.MapGet("/debug/trace", async (
            IHttpClientFactory factory,
            ILogger<Program> logger,
            CancellationToken ct) =>
        {
            var traceId = Activity.Current?.TraceId.ToString();
            logger.LogInformation("PSP primio zahtev. TraceId: {TraceId}", traceId);

            try
            {
                var client = factory.CreateClient("Bank");
                logger.LogInformation("PSP salje zahtev prema Bank.API");
                var bankResponse = await client.GetFromJsonAsync<DebugTraceResponse>("debug/trace", ct);

                if (bankResponse is null)
                {
                    logger.LogWarning("Bank.API vratio prazan odgovor");
                    return Results.Problem("Banka je vratila prazan odgovor.", statusCode: 502);
                }

                logger.LogInformation(
                    "PSP primio odgovor banke. BankTraceId: {BankTraceId}", bankResponse.TraceId);
                return Results.Ok(new DebugTraceResponse(
                    Service: "PSP.API",
                    TraceId: traceId,
                    Message: "PSP je kontaktirao banku.",
                    Downstream: bankResponse));
            }
            catch (HttpRequestException ex)
            {
                logger.LogError(ex, "Greska u komunikaciji sa Bank.API");
                return Results.Problem("Komunikacija sa bankom nije uspela.", statusCode: 502);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Bank.API nije odgovorio na vreme");
                return Results.Problem("Banka nije odgovorila na vreme.", statusCode: 504);
            }
        });
    }

    app.UseHttpsRedirection();
    app.UseMiddleware<CheckoutRequestPathRedactionMiddleware>();
    app.UseRouting();
    app.UseSepRequestLogging();
    // Checkout is a bearer-token page and permits anonymous browser access. Skip
    // default merchant-key authentication there so framework auth logs cannot
    // attach the original URL from the hosting scope to a log event.
    app.UseWhen(
        context => !context.Request.Path.StartsWithSegments("/checkout"),
        branch => branch.UseAuthentication());
    app.UseAuthorization();
    app.MapControllers();

    Log.Information("PSP.API konfigurisan");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Kriticna greska u PSP.API");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program { }
