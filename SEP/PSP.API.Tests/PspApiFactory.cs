using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using PSP.API.Domain.Entities;

namespace PSP.API.Tests;

public sealed class PspApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    public string ParkingApiKey { get; } = NewSecret();
    public string SecondMerchantApiKey { get; } = NewSecret();
    public string InactiveMerchantApiKey { get; } = NewSecret();
    public string UnknownMerchantApiKey { get; } = NewSecret();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PspDatabase"] = connectionString,
                ["Psp:CheckoutBaseUrl"] = "https://localhost:7186",
                ["Psp:CheckoutLifetimeMinutes"] = "10",
                ["Psp:MerchantTimestampFutureSkewMinutes"] = "5",
                ["Psp:CheckoutTokenSigningKey"] = NewSecret(),
                [$"Psp:Merchants:{Merchant.DevelopmentParkingMerchantId:D}:ApiKey"] = ParkingApiKey,
                [$"Psp:Merchants:{Merchant.DevelopmentParkingMerchantId:D}:SuccessUrl"] = "https://parking.example/payment/success",
                [$"Psp:Merchants:{Merchant.DevelopmentParkingMerchantId:D}:FailedUrl"] = "https://parking.example/payment/failed",
                [$"Psp:Merchants:{Merchant.DevelopmentParkingMerchantId:D}:ErrorUrl"] = "https://parking.example/payment/error",
                [$"Psp:Merchants:{PspTestData.SecondMerchantId:D}:ApiKey"] = SecondMerchantApiKey,
                [$"Psp:Merchants:{PspTestData.SecondMerchantId:D}:SuccessUrl"] = "https://merchant-two.example/success",
                [$"Psp:Merchants:{PspTestData.SecondMerchantId:D}:FailedUrl"] = "https://merchant-two.example/failed",
                [$"Psp:Merchants:{PspTestData.SecondMerchantId:D}:ErrorUrl"] = "https://merchant-two.example/error",
                [$"Psp:Merchants:{PspTestData.InactiveMerchantId:D}:ApiKey"] = InactiveMerchantApiKey,
                [$"Psp:Merchants:{PspTestData.InactiveMerchantId:D}:SuccessUrl"] = "https://inactive.example/success",
                [$"Psp:Merchants:{PspTestData.InactiveMerchantId:D}:FailedUrl"] = "https://inactive.example/failed",
                [$"Psp:Merchants:{PspTestData.InactiveMerchantId:D}:ErrorUrl"] = "https://inactive.example/error",
                [$"Psp:Merchants:{PspTestData.UnknownMerchantId:D}:ApiKey"] = UnknownMerchantApiKey,
                [$"Psp:Merchants:{PspTestData.UnknownMerchantId:D}:SuccessUrl"] = "https://unknown.example/success",
                [$"Psp:Merchants:{PspTestData.UnknownMerchantId:D}:FailedUrl"] = "https://unknown.example/failed",
                [$"Psp:Merchants:{PspTestData.UnknownMerchantId:D}:ErrorUrl"] = "https://unknown.example/error"
            });
        });
    }

    public HttpClient CreateMerchantClient(string? apiKey = null)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        if (apiKey is not null)
        {
            client.DefaultRequestHeaders.Add("X-Psp-Merchant-Key", apiKey);
        }

        return client;
    }

    private static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}
