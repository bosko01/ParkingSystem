using System.Text.Json;
using Parking.API.Application.Models;
using Parking.API.Domain.Entities;

namespace Parking.API.Tests;

public sealed class ParkingCatalogDomainTests
{
    [Fact]
    public void Tariff_CalculatesLockedAmountInMinorUnits()
    {
        var tariff = Tariff.Create(
            Guid.NewGuid(), "CENTAR", "Standard", 500, "RSD", 15, 180);

        var amountMinor = tariff.CalculateAmountMinor(60);

        Assert.Equal(30_000, amountMinor);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    [InlineData(181)]
    public void Tariff_RejectsDurationOutsideAllowedRange(int durationMinutes)
    {
        var tariff = Tariff.Create(
            Guid.NewGuid(), "CENTAR", "Standard", 500, "RSD", 15, 180);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => tariff.CalculateAmountMinor(durationMinutes));
    }

    [Fact]
    public void CreateParkingOrderRequest_RejectsClientSuppliedPrice()
    {
        const string json = """
            {
              "vehicleId": "11111111-1111-4111-8111-111111111111",
              "zoneId": "22222222-2222-4222-8222-222222222222",
              "tariffId": "33333333-3333-4333-8333-333333333333",
              "durationMinutes": 60,
              "amountMinor": 1,
              "currency": "RSD"
            }
            """;

        Assert.Throws<JsonException>(
            () => JsonSerializer.Deserialize<CreateParkingOrderRequest>(json));
    }

    [Fact]
    public void ParkingVehicle_NormalizesLicensePlate()
    {
        var vehicle = ParkingVehicle.Create(Guid.NewGuid(), "bg 123-ab", DateTimeOffset.UtcNow);

        Assert.Equal("BG123-AB", vehicle.LicensePlate);
        Assert.True(vehicle.IsActive);
    }
}
