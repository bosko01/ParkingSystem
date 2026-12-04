using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parking.API.Application.Models;
using Parking.API.Application.Services;
using Parking.API.Domain.Entities;
using Parking.API.Infrastructure.Persistence;

namespace Parking.API.Tests;

[Collection(ParkingSqlServerCollection.Name)]
public sealed class ParkingOrderCreationIntegrationTests(ParkingSqlServerFixture fixture)
{
    [SqlServerFact]
    public async Task CreateOrder_UsesActiveTariffAndPersistsLockedPrice()
    {
        var data = await CreateScenarioAsync();
        var request = Request(data);

        var result = await CreateOrderAsync(data.User.Id, request, "price-lock-" + Guid.NewGuid().ToString("N"));

        Assert.True(result.WasCreated);
        Assert.Equal(60, result.Order.DurationMinutes);
        Assert.Equal(30_000, result.Order.AmountMinor);
        Assert.Equal("RSD", result.Order.Currency);
        Assert.Equal("PendingPayment", result.Order.Status);
        Assert.Equal(result.Order.CreatedAtUtc.AddMinutes(10), result.Order.PaymentExpiresAtUtc);

        await using var verificationContext = fixture.CreateContext();
        var saved = await verificationContext.ParkingOrders.SingleAsync(order => order.Id == result.Order.Id);
        Assert.Equal(30_000, saved.AmountMinor);
        Assert.Equal("RSD", saved.Currency);
    }

    [SqlServerFact]
    public async Task CreateOrder_RejectsDurationOutsideZoneAndTariffRules()
    {
        var data = await CreateScenarioAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CreateOrderAsync(
            data.User.Id, Request(data, durationMinutes: 10), "duration-" + Guid.NewGuid().ToString("N")));

        await AssertNoOrdersAsync(data.User.Id);
    }

    [SqlServerFact]
    public async Task CreateOrder_RejectsUnknownZone()
    {
        var data = await CreateScenarioAsync();
        var request = Request(data) with { ZoneId = Guid.NewGuid() };

        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateOrderAsync(
            data.User.Id, request, "unknown-zone-" + Guid.NewGuid().ToString("N")));

        await AssertNoOrdersAsync(data.User.Id);
    }

    [SqlServerFact]
    public async Task CreateOrder_RejectsInactiveZone()
    {
        var data = await CreateScenarioAsync(zoneActive: false);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateOrderAsync(
            data.User.Id, Request(data), "inactive-zone-" + Guid.NewGuid().ToString("N")));

        await AssertNoOrdersAsync(data.User.Id);
    }

    [SqlServerFact]
    public async Task CreateOrder_RejectsUnknownOrInactiveTariff()
    {
        var data = await CreateScenarioAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateOrderAsync(
            data.User.Id,
            Request(data) with { TariffId = Guid.NewGuid() },
            "unknown-tariff-" + Guid.NewGuid().ToString("N")));

        var inactive = await CreateScenarioAsync(tariffActive: false);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateOrderAsync(
            inactive.User.Id,
            Request(inactive),
            "inactive-tariff-" + Guid.NewGuid().ToString("N")));

        await AssertNoOrdersAsync(data.User.Id);
        await AssertNoOrdersAsync(inactive.User.Id);
    }

    [SqlServerFact]
    public async Task CreateOrder_RejectsVehicleOwnedByAnotherUser()
    {
        var data = await CreateScenarioAsync();
        var otherUser = await CreateUserAsync();
        var otherVehicle = ParkingVehicle.Create(otherUser.Id, "NS" + Guid.NewGuid().ToString("N")[..6], DateTimeOffset.UtcNow);

        await using (var dbContext = fixture.CreateContext())
        {
            dbContext.ParkingVehicles.Add(otherVehicle);
            await dbContext.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateOrderAsync(
            data.User.Id,
            Request(data) with { VehicleId = otherVehicle.Id },
            "foreign-vehicle-" + Guid.NewGuid().ToString("N")));

        await AssertNoOrdersAsync(data.User.Id);
    }

    [SqlServerFact]
    public async Task CreateOrder_RepeatedSameRequestAndKey_ReturnsSameOrder()
    {
        var data = await CreateScenarioAsync();
        var key = "repeat-" + Guid.NewGuid().ToString("N");
        var first = await CreateOrderAsync(data.User.Id, Request(data), key);
        var second = await CreateOrderAsync(data.User.Id, Request(data), key);

        Assert.True(first.WasCreated);
        Assert.False(second.WasCreated);
        Assert.Equal(first.Order.Id, second.Order.Id);

        await using var dbContext = fixture.CreateContext();
        Assert.Equal(1, await dbContext.ParkingOrders.CountAsync(order => order.UserId == data.User.Id));
    }

    [SqlServerFact]
    public async Task CreateOrder_ConcurrentSameRequestAndKey_CreatesOneOrder()
    {
        var data = await CreateScenarioAsync();
        var key = "concurrent-" + Guid.NewGuid().ToString("N");
        var request = Request(data);

        var results = await Task.WhenAll(
            CreateOrderAsync(data.User.Id, request, key),
            CreateOrderAsync(data.User.Id, request, key));

        Assert.Equal(results[0].Order.Id, results[1].Order.Id);
        Assert.Single(results, result => result.WasCreated);

        await using var dbContext = fixture.CreateContext();
        Assert.Equal(1, await dbContext.ParkingOrders.CountAsync(order => order.UserId == data.User.Id));
    }

    [SqlServerFact]
    public async Task CreateOrder_ReusedKeyWithDifferentRequestReturnsConflict()
    {
        var data = await CreateScenarioAsync();
        var key = "conflict-" + Guid.NewGuid().ToString("N");
        await CreateOrderAsync(data.User.Id, Request(data), key);

        await Assert.ThrowsAsync<ParkingOrderIdempotencyConflictException>(() => CreateOrderAsync(
            data.User.Id, Request(data, durationMinutes: 90), key));

        await using var dbContext = fixture.CreateContext();
        Assert.Equal(1, await dbContext.ParkingOrders.CountAsync(order => order.UserId == data.User.Id));
    }

    private async Task<ScenarioData> CreateScenarioAsync(
        bool zoneActive = true,
        bool tariffActive = true)
    {
        var user = await CreateUserAsync();
        var zone = ParkingZone.Create(
            "TEST-" + Guid.NewGuid().ToString("N")[..8],
            "Test zona",
            15,
            240,
            zoneActive);
        var tariff = Tariff.Create(
            zone.Id,
            "TARIFF-" + Guid.NewGuid().ToString("N")[..8],
            "Test tarifa",
            500,
            "RSD",
            15,
            180,
            tariffActive);
        var vehicle = ParkingVehicle.Create(
            user.Id,
            "BG" + Guid.NewGuid().ToString("N")[..6],
            DateTimeOffset.UtcNow);

        await using var dbContext = fixture.CreateContext();
        dbContext.ParkingZones.Add(zone);
        dbContext.ParkingTariffs.Add(tariff);
        dbContext.ParkingVehicles.Add(vehicle);
        await dbContext.SaveChangesAsync();

        return new ScenarioData(user, vehicle, zone, tariff);
    }

    private async Task<ParkingUser> CreateUserAsync()
    {
        var unique = Guid.NewGuid().ToString("N");
        var user = new ParkingUser
        {
            UserName = $"test-{unique}@example.test",
            NormalizedUserName = $"TEST-{unique}@EXAMPLE.TEST",
            Email = $"test-{unique}@example.test",
            NormalizedEmail = $"TEST-{unique}@EXAMPLE.TEST"
        };

        await using var dbContext = fixture.CreateContext();
        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();
        return user;
    }

    private async Task<CreateParkingOrderResult> CreateOrderAsync(
        Guid userId,
        CreateParkingOrderRequest request,
        string idempotencyKey)
    {
        await using var dbContext = fixture.CreateContext();
        var service = new ParkingOrderCreationService(
            dbContext,
            TimeProvider.System,
            Options.Create(new ParkingOrderCreationOptions { PaymentWindowMinutes = 10 }));

        return await service.CreateAsync(userId, request, idempotencyKey);
    }

    private async Task AssertNoOrdersAsync(Guid userId)
    {
        await using var dbContext = fixture.CreateContext();
        Assert.False(await dbContext.ParkingOrders.AnyAsync(order => order.UserId == userId));
    }

    private static CreateParkingOrderRequest Request(ScenarioData data, int durationMinutes = 60) => new(
        data.Vehicle.Id,
        data.Zone.Id,
        data.Tariff.Id,
        durationMinutes);

    private sealed record ScenarioData(
        ParkingUser User,
        ParkingVehicle Vehicle,
        ParkingZone Zone,
        Tariff Tariff);
}
