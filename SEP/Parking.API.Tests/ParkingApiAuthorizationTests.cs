using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Parking.API.Tests;

[Collection(ParkingSqlServerCollection.Name)]
public sealed class ParkingApiAuthorizationTests(ParkingSqlServerFixture fixture)
{
    [Fact]
    public async Task CreateOrder_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var factory = new ParkingTestApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/parking/orders")
        {
            Content = JsonContent.Create(new
            {
                vehicleId = Guid.NewGuid(),
                zoneId = Guid.NewGuid(),
                tariffId = Guid.NewGuid(),
                durationMinutes = 60
            })
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SqlServerFact]
    public async Task IdentityApi_RegistersAndAuthenticatesUser()
    {
        using var factory = new ParkingTestApplicationFactory(fixture.ConnectionString);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var unique = Guid.NewGuid().ToString("N");
        var email = $"parking-{unique}@example.test";
        var password = $"P@ss-{unique}A1";
        using var registration = await client.PostAsJsonAsync(
            "/api/auth/register",
            new { email, password });
        Assert.True(registration.IsSuccessStatusCode);

        using var login = await client.PostAsJsonAsync(
            "/api/auth/login?useCookies=false",
            new { email, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using var loginContent = await login.Content.ReadAsStreamAsync();
        using var loginJson = await JsonDocument.ParseAsync(loginContent);
        var accessToken = loginJson.RootElement.GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);

        using var priceInjection = new HttpRequestMessage(HttpMethod.Post, "/api/parking/orders")
        {
            Content = JsonContent.Create(new
            {
                vehicleId = Guid.NewGuid(),
                zoneId = Guid.NewGuid(),
                tariffId = Guid.NewGuid(),
                durationMinutes = 60,
                amountMinor = 1,
                currency = "RSD"
            })
        };
        priceInjection.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var rejectedPrice = await client.SendAsync(priceInjection);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedPrice.StatusCode);

        using var vehicles = await client.GetAsync("/api/parking/vehicles");

        Assert.Equal(HttpStatusCode.OK, vehicles.StatusCode);
    }

    private sealed class ParkingTestApplicationFactory : WebApplicationFactory<Program>
    {
        private readonly string _connectionString;
        private readonly string _contentRoot = Path.Combine(
            Path.GetTempPath(), "ParkingApiTests", Guid.NewGuid().ToString("N"));

        public ParkingTestApplicationFactory(string? connectionString = null)
        {
            _connectionString = connectionString ??
                "Server=localhost;Database=ParkingApiAuthorizationTests;Integrated Security=True;TrustServerCertificate=True";
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(_contentRoot);
            builder.UseEnvironment("Testing");
            builder.UseContentRoot(_contentRoot);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:ParkingDatabase"] =
                        _connectionString,
                    ["Services:PspBaseUrl"] = "https://localhost:7186",
                    ["PspIntegration:MerchantId"] = "a1000000-0000-4000-8000-000000000001",
                    ["PspIntegration:ApiKey"] = new string('T', 48),
                    ["PspIntegration:TimeoutSeconds"] = "10",
                    ["ParkingOrder:PaymentWindowMinutes"] = "10"
                }));
            builder.ConfigureServices(services => services
                .AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(_contentRoot))
                .SetApplicationName("ParkingApiTests"));
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                Serilog.Log.CloseAndFlush();
                if (Directory.Exists(_contentRoot))
                {
                    Directory.Delete(_contentRoot, recursive: true);
                }
            }
        }
    }
}
