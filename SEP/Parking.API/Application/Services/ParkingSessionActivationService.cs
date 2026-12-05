using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Parking.API.Domain.Entities;
using Parking.API.Domain.Enums;
using Parking.API.Infrastructure.Persistence;

namespace Parking.API.Application.Services;

public sealed class ParkingSessionActivationService(ParkingDbContext dbContext)
{
    public async Task<ParkingSession> ActivateAsync(
        Guid orderId,
        DateTimeOffset activatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            cancellationToken);

        try
        {
            var order = await dbContext.ParkingOrders
                .SingleOrDefaultAsync(order => order.Id == orderId, cancellationToken)
                ?? throw new KeyNotFoundException($"Parking nalog '{orderId}' nije pronađen.");

            if (order.Kind != ParkingOrderKind.Initial)
            {
                throw new InvalidOperationException(
                    "Samo početni parking nalog može aktivirati sesiju.");
            }

            var existingSession = await dbContext.ParkingSessions
                .SingleOrDefaultAsync(
                    session => session.InitialOrderId == orderId,
                    cancellationToken);

            if (existingSession is not null)
            {
                await transaction.CommitAsync(cancellationToken);
                return existingSession;
            }

            if (order.Status != ParkingOrderStatus.Paid)
            {
                throw new InvalidOperationException(
                    "Parking sesija može biti aktivirana samo iz pouzdano potvrđenog Paid naloga.");
            }

            var activatedAt = activatedAtUtc.ToUniversalTime();
            var session = ParkingSession.CreateFromPaidOrder(order, activatedAt);
            order.MarkApplied(activatedAt);
            dbContext.ParkingSessions.Add(session);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return session;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();

            // ParkingOrder now has a rowversion as well as ParkingSession. When
            // another request committed the same activation first, return its session.
            var existingSession = await dbContext.ParkingSessions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    session => session.InitialOrderId == orderId,
                    cancellationToken);

            if (existingSession is not null)
            {
                return existingSession;
            }

            throw;
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();

            var existingSession = await dbContext.ParkingSessions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    session => session.InitialOrderId == orderId,
                    cancellationToken);

            if (existingSession is not null)
            {
                return existingSession;
            }

            throw;
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is SqlException { Number: 2601 or 2627 })
            {
                return true;
            }
        }

        return false;
    }
}
