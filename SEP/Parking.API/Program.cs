
using SEP.Contracts;
using SEP.Observability;
using Parking.API.Application.Options;
using Parking.API.Application.Services;
using Parking.API.Domain.Entities;
using Parking.API.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Serilog;
using System.Diagnostics;
using System.Net.Http.Json;

var builder = WebApplication.CreateBuilder(args);

// ==========================================
// 1. LOGGING
// ==========================================

builder.AddSepLogging("Parking.API");

// ==========================================
// 2. REGISTRACIJA SERVISA
// ==========================================

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services
    .AddIdentityApiEndpoints<ParkingUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddEntityFrameworkStores<ParkingDbContext>();
builder.Services.AddAuthorization();

builder.Services.AddDbContext<ParkingDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("ParkingDatabase")
        ?? throw new InvalidOperationException(
            "ParkingDatabase connection string nije konfigurisan.")));
builder.Services.AddScoped<ParkingSessionActivationService>();
builder.Services.AddScoped<ParkingOrderCreationService>();
builder.Services.AddScoped<ParkingPspCheckoutService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<ParkingOrderCreationOptions>()
    .BindConfiguration("ParkingOrder")
    .Validate(options => options.PaymentWindowMinutes > 0,
        "ParkingOrder:PaymentWindowMinutes mora biti veći od nule.")
    .ValidateOnStart();

builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<PspIntegrationOptions>,
    PspIntegrationOptionsValidator>();
builder.Services.AddOptions<PspIntegrationOptions>()
    .Bind(builder.Configuration.GetSection(PspIntegrationOptions.SectionName))
    .PostConfigure(options =>
        options.BaseUrl = builder.Configuration["Services:PspBaseUrl"] ?? string.Empty)
    .ValidateOnStart();

// ==========================================
// 3. HTTP CLIENT - PSP
// ==========================================

builder.Services.AddHttpClient("PSP", client =>
{
    var pspUrl = builder.Configuration[
        "Services:PspBaseUrl"]
        ?? throw new InvalidOperationException(
            "PspBaseUrl nije konfigurisan.");

    client.BaseAddress = new Uri(
        pspUrl.TrimEnd('/') + "/");

    client.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddHttpClient<PspTransactionClient>((services, client) =>
{
    var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PspIntegrationOptions>>().Value;
    client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    // Never forward the merchant API key to a redirect target returned by a remote server.
    AllowAutoRedirect = false
});

// ==========================================
// 4. POKRETANJE APLIKACIJE
// ==========================================

try
{
    Log.Information("Pokretanje Parking.API");

    var app = builder.Build();

    app.UseSepRequestLogging();

    // ======================================
    // 5. DEVELOPMENT ENDPOINTS
    // ======================================

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();

        // Test rada Parking.API
        app.MapGet("/debug/ping",
            (ILogger<Program> logger) =>
            {
                var traceId =
                    Activity.Current?.TraceId.ToString();

                logger.LogInformation(
                    "Parking testni zahtev. TraceId: {TraceId}",
                    traceId);

                return Results.Ok(new
                {
                    Message = "Parking API radi!",
                    Service = "Parking.API",
                    TraceId = traceId,
                    Timestamp = DateTimeOffset.UtcNow
                });
            });

        // ==================================
        // PARKING -> PSP -> BANKA
        // ==================================

        app.MapGet("/debug/trace",
            async (
                IHttpClientFactory factory,
                ILogger<Program> logger,
                CancellationToken ct) =>
            {
                var traceId =
                    Activity.Current?.TraceId.ToString();

                logger.LogInformation(
                    "Parking pokrenuo komunikaciju. " +
                    "TraceId: {TraceId}",
                    traceId);

                try
                {
                    var client =
                        factory.CreateClient("PSP");

                    logger.LogInformation(
                        "Parking salje zahtev prema PSP.API");

                    var pspResponse =
                        await client.GetFromJsonAsync
                            <DebugTraceResponse>(
                                "debug/trace",
                                ct);

                    if (pspResponse is null)
                    {
                        logger.LogWarning(
                            "PSP.API vratio prazan odgovor");

                        return Results.Problem(
                            "PSP je vratio prazan odgovor.",
                            statusCode: 502);
                    }

                    logger.LogInformation(
                        "Parking primio odgovor PSP-a. " +
                        "PspTraceId: {PspTraceId}",
                        pspResponse.TraceId);

                    return Results.Ok(
                        new DebugTraceResponse(
                            Service: "Parking.API",
                            TraceId: traceId,
                            Message:
                                "Parking je kontaktirao PSP.",
                            Downstream: pspResponse
                        )
                    );
                }
                catch (HttpRequestException ex)
                {
                    logger.LogError(
                        ex,
                        "Greska u komunikaciji sa PSP.API");

                    return Results.Problem(
                        "Komunikacija sa PSP-om nije uspela.",
                        statusCode: 502);
                }
                catch (TaskCanceledException ex)
                    when (!ct.IsCancellationRequested)
                {
                    logger.LogError(
                        ex,
                        "PSP.API nije odgovorio na vreme");

                    return Results.Problem(
                        "PSP nije odgovorio na vreme.",
                        statusCode: 504);
                }
            });
    }

    // ======================================
    // 6. HTTP PIPELINE
    // ======================================

    app.UseHttpsRedirection();
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();
    app.MapGroup("/api/auth").MapIdentityApi<ParkingUser>();

    Log.Information("Parking.API konfigurisan");

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(
        ex,
        "Kriticna greska u Parking.API");

    throw;
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program { }
