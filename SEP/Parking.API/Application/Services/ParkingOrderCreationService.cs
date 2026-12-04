using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parking.API.Application.Models;
using Parking.API.Domain.Entities;
using Parking.API.Domain.Enums;
using Parking.API.Infrastructure.Persistence;

namespace Parking.API.Application.Services;

public sealed class ParkingOrderCreationService(
    ParkingDbContext dbContext,
    TimeProvider timeProvider,
    IOptions<ParkingOrderCreationOptions> options)
{
    public async Task<CreateParkingOrderResult> CreateAsync(
        Guid userId,
        CreateParkingOrderRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        ValidateRequest(userId, request, idempotencyKey);
        var normalizedKey = idempotencyKey.Trim();

        var previousOrder = await dbContext.ParkingOrders
            .AsNoTracking()
            .SingleOrDefaultAsync(
                order => order.UserId == userId && order.IdempotencyKey == normalizedKey,
                cancellationToken);

        if (previousOrder is not null)
        {
            return ExistingOrConflict(previousOrder, request);
        }

        var vehicle = await dbContext.ParkingVehicles
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == request.VehicleId &&
                        item.UserId == userId &&
                        item.IsActive,
                cancellationToken);

        if (vehicle is null)
        {
            throw new KeyNotFoundException("Vozilo nije pronađeno među aktivnim vozilima korisnika.");
        }

        var zone = await dbContext.ParkingZones
            .AsNoTracking()
            .SingleOrDefaultAsync(zone => zone.Id == request.ZoneId && zone.IsActive, cancellationToken);

        if (zone is null)
        {
            throw new KeyNotFoundException("Parking zona nije pronađena ili nije aktivna.");
        }

        var tariff = await dbContext.ParkingTariffs
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == request.TariffId &&
                        item.ZoneId == zone.Id &&
                        item.IsActive,
                cancellationToken);

        if (tariff is null)
        {
            throw new KeyNotFoundException("Tarifa nije pronađena, nije aktivna ili ne pripada izabranoj zoni.");
        }

        if (!zone.AllowsDuration(request.DurationMinutes) ||
            !tariff.AllowsDuration(request.DurationMinutes))
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.DurationMinutes),
                "Trajanje ne zadovoljava ograničenja zone i tarife.");
        }

        var amountMinor = tariff.CalculateAmountMinor(request.DurationMinutes);
        var createdAtUtc = timeProvider.GetUtcNow();
        var paymentWindowMinutes = options.Value.PaymentWindowMinutes;
        if (paymentWindowMinutes <= 0)
        {
            throw new InvalidOperationException("ParkingOrder:PaymentWindowMinutes mora biti veći od nule.");
        }

        var order = ParkingOrder.Create(
            userId: userId,
            vehicleId: vehicle.Id,
            zoneId: zone.Id,
            locationId: null,
            tariffId: tariff.Id,
            kind: ParkingOrderKind.Initial,
            targetSessionId: null,
            durationMinutes: request.DurationMinutes,
            amountMinor: amountMinor,
            currency: tariff.Currency,
            idempotencyKey: normalizedKey,
            createdAtUtc: createdAtUtc,
            paymentExpiresAtUtc: createdAtUtc.AddMinutes(paymentWindowMinutes));

        dbContext.ParkingOrders.Add(order);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return new CreateParkingOrderResult(ToResponse(order), WasCreated: true);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            dbContext.ChangeTracker.Clear();

            var concurrentOrder = await dbContext.ParkingOrders
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    saved => saved.UserId == userId && saved.IdempotencyKey == normalizedKey,
                    cancellationToken);

            if (concurrentOrder is null)
            {
                throw;
            }

            return ExistingOrConflict(concurrentOrder, request);
        }
    }

    private static void ValidateRequest(
        Guid userId,
        CreateParkingOrderRequest request,
        string idempotencyKey)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Korisnički identitet nije validan.", nameof(userId));
        }

        if (request.VehicleId == Guid.Empty || request.ZoneId == Guid.Empty || request.TariffId == Guid.Empty)
        {
            throw new ArgumentException("Vozilo, zona i tarifa moraju imati validne identifikatore.", nameof(request));
        }

        if (request.DurationMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request.DurationMinutes));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) ||
            idempotencyKey.Trim().Length > 128 ||
            idempotencyKey.Any(character => character < '!' || character > '~'))
        {
            throw new ArgumentException(
                "Idempotency-Key mora sadržati 1 do 128 vidljivih ASCII znakova.", nameof(idempotencyKey));
        }
    }

    private static CreateParkingOrderResult ExistingOrConflict(
        ParkingOrder existingOrder,
        CreateParkingOrderRequest request)
    {
        if (existingOrder.VehicleId != request.VehicleId ||
            existingOrder.ZoneId != request.ZoneId ||
            existingOrder.TariffId != request.TariffId ||
            existingOrder.DurationMinutes != request.DurationMinutes)
        {
            throw new ParkingOrderIdempotencyConflictException(
                "Idempotency-Key je već upotrebljen za drugačiji zahtev.");
        }

        return new CreateParkingOrderResult(ToResponse(existingOrder), WasCreated: false);
    }

    private static ParkingOrderResponse ToResponse(ParkingOrder order) => new(
        order.Id,
        order.VehicleId,
        order.ZoneId,
        order.TariffId,
        order.DurationMinutes,
        order.AmountMinor,
        order.Currency,
        order.Status.ToString(),
        order.CreatedAtUtc,
        order.PaymentExpiresAtUtc);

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
