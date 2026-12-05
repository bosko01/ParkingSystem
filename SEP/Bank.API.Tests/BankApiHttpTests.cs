using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Bank.API.Application.Models;
using Bank.API.Controllers;
using Bank.API.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Bank.API.Infrastructure.Persistence;

namespace Bank.API.Tests;

[Collection(BankApiHttpCollection.Name)]
public sealed class BankApiHttpTests(BankApiHttpFixture fixture)
{
    [Fact]
    public async Task Initialize_WithoutApiKey_ReturnsUnauthorized()
    {
        using var client = fixture.Factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/bank/payments/initialize", ValidRequest());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Initialize_WithIncorrectApiKey_ReturnsUnauthorized()
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Add(BankApiKeyAuthenticationHandler.HeaderName, "incorrect-test-key");

        var response = await client.PostAsJsonAsync("/api/bank/payments/initialize", ValidRequest());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Initialize_WithUnknownBankMerchant_ReturnsForbiddenBeforeDatabaseAccess()
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Add(BankApiKeyAuthenticationHandler.HeaderName, fixture.ApiKey);

        var response = await client.PostAsJsonAsync(
            "/api/bank/payments/initialize",
            ValidRequest() with { BankMerchantId = "UNKNOWN_BANK_MERCHANT" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task LegacyDirectCardTokenChargeRoute_IsNotAvailable()
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Add(BankApiKeyAuthenticationHandler.HeaderName, fixture.ApiKey);

        var response = await client.PostAsJsonAsync("/api/bank/payments", new
        {
            PspTransactionId = Guid.NewGuid(),
            CardToken = Guid.NewGuid(),
            AmountMinor = 1,
            Currency = "RSD"
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CheckoutTokenRedactionMiddleware_RemovesTokenFromLoggedRequestPath()
    {
        var paymentId = Guid.NewGuid();
        var token = "A".PadRight(43, 'B');
        string? downstreamPath = null;
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = $"/bank/checkout/{paymentId:D}/{token}";
        var middleware = new CheckoutTokenRedactionMiddleware(httpContext =>
        {
            downstreamPath = httpContext.Request.Path;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.Equal($"/bank/checkout/{paymentId:D}/form", downstreamPath);
        Assert.DoesNotContain(token, context.Request.Path.Value, StringComparison.Ordinal);
        Assert.Equal(token, context.Items[CheckoutTokenRedactionMiddleware.FormTokenItemKey]);
    }

    [Fact]
    public async Task CheckoutTokenRedactionMiddleware_RejectsHttpBeforeLoggingOrRouting()
    {
        var called = false;
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Request.Path = $"/bank/checkout/{Guid.NewGuid():D}/" + "A".PadRight(43, 'B');
        var middleware = new CheckoutTokenRedactionMiddleware(_ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.False(called);
        Assert.Equal((int)HttpStatusCode.BadRequest, context.Response.StatusCode);
    }

    [BankSqlServerFact]
    public async Task CheckoutUrl_RedactsTokenBeforeEndpointRoutingAndLoadsForm()
    {
        var configured = Environment.GetEnvironmentVariable(BankSqlServerFactAttribute.ConnectionStringVariable);
        var connection = new SqlConnectionStringBuilder(configured);
        Assert.Equal(@"localhost\SQLEXPRESS", connection.DataSource);
        Assert.Equal("SEP_Bank_Test", connection.InitialCatalog);
        Assert.True(connection.IntegratedSecurity);

        var options = new DbContextOptionsBuilder<BankDbContext>()
            .UseSqlServer(configured)
            .Options;
        await using (var dbContext = new BankDbContext(options))
        {
            await dbContext.Database.MigrateAsync();
        }

        using var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        client.DefaultRequestHeaders.Add(BankApiKeyAuthenticationHandler.HeaderName, fixture.ApiKey);

        var now = DateTimeOffset.UtcNow;
        var initializeResponse = await client.PostAsJsonAsync(
            "/api/bank/payments/initialize",
            new BankPaymentInitializationRequest(
                "SEP_BANK_MERCHANT",
                Guid.NewGuid(),
                "987654",
                now,
                30_000,
                "RSD",
                now.AddMinutes(5)));

        Assert.Equal(HttpStatusCode.Created, initializeResponse.StatusCode);
        var initialized = await initializeResponse.Content.ReadFromJsonAsync<BankPaymentInitializationResponse>();
        Assert.NotNull(initialized);

        var checkoutUri = new Uri(initialized.PaymentUrl);
        var formResponse = await client.GetAsync(checkoutUri.PathAndQuery);
        var html = await formResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, formResponse.StatusCode);
        Assert.Contains("300.00 RSD", html, StringComparison.Ordinal);
        Assert.Equal("DENY", formResponse.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("no-store", formResponse.Headers.CacheControl!.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static BankPaymentInitializationRequest ValidRequest() =>
        new("SEP_BANK_MERCHANT", Guid.NewGuid(), "123456", DateTimeOffset.UtcNow,
            30_000, "RSD", DateTimeOffset.UtcNow.AddMinutes(10));
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BankApiHttpCollection : ICollectionFixture<BankApiHttpFixture>
{
    public const string Name = "Bank API HTTP tests";
}

public sealed class BankApiHttpFixture : IAsyncLifetime
{
    private readonly string _contentRoot;

    public BankApiHttpFixture()
    {
        ApiKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var checkoutKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var fingerprintKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        _contentRoot = Path.GetFullPath(Path.Combine(
            Environment.CurrentDirectory, "tmp", $"bank-http-{Guid.NewGuid():N}"));
        Directory.CreateDirectory(_contentRoot);

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseContentRoot(_contentRoot);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Bank:ApiKey"] = ApiKey,
                    ["Bank:MerchantId"] = "SEP_BANK_MERCHANT",
                    ["Bank:PublicBaseUrl"] = "https://localhost:7212",
                    ["Bank:CheckoutTokenKey"] = checkoutKey,
                    ["Bank:PanFingerprintKey"] = fingerprintKey,
                    ["ConnectionStrings:BankDatabase"] =
                        "Server=localhost\\SQLEXPRESS;Database=SEP_Bank_Test;Integrated Security=True;Encrypt=True;TrustServerCertificate=True"
                }));
        });
    }

    public string ApiKey { get; }
    public WebApplicationFactory<Program> Factory { get; }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        Log.CloseAndFlush();

        var safeRoot = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "tmp")) + Path.DirectorySeparatorChar;
        if (_contentRoot.StartsWith(safeRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(_contentRoot))
        {
            Directory.Delete(_contentRoot, recursive: true);
        }
    }
}
