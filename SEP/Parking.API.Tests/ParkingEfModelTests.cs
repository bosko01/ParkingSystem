using Microsoft.EntityFrameworkCore;
using Parking.API.Domain.Entities;
using Parking.API.Domain.Enums;
using Parking.API.Infrastructure.Persistence;

namespace Parking.API.Tests;

public sealed class ParkingEfModelTests
{
    [Fact]
    public void RowVersion_DefensiveCopy_DoesNotMarkAttachedSessionAsModified()
    {
        var now = DateTimeOffset.UtcNow;
        var order = ParkingOrder.Create(
            userId: Guid.NewGuid(),
            vehicleId: Guid.NewGuid(),
            zoneId: Guid.NewGuid(),
            locationId: null,
            tariffId: Guid.NewGuid(),
            kind: ParkingOrderKind.Initial,
            targetSessionId: null,
            durationMinutes: 30,
            amountMinor: 100,
            currency: "RSD",
            idempotencyKey: Guid.NewGuid().ToString("N"),
            createdAtUtc: now,
            paymentExpiresAtUtc: now.AddMinutes(15));
        order.MarkPaid(now.AddMinutes(1));
        var session = ParkingSession.CreateFromPaidOrder(order, now);

        var options = new DbContextOptionsBuilder<ParkingDbContext>()
            .UseSqlServer(
                "Server=localhost;Database=UnusedModelOnly;Integrated Security=True;TrustServerCertificate=True")
            .Options;

        using var dbContext = new ParkingDbContext(options);
        dbContext.Attach(session);
        dbContext.ChangeTracker.DetectChanges();

        Assert.Equal(EntityState.Unchanged, dbContext.Entry(session).State);
    }
}
