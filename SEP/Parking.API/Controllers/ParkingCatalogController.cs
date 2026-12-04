using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Parking.API.Application.Models;
using Parking.API.Infrastructure.Persistence;

namespace Parking.API.Controllers;

[ApiController]
[Route("api/parking/zones")]
public sealed class ParkingCatalogController(ParkingDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ParkingZoneResponse>>> GetZones(
        CancellationToken cancellationToken)
    {
        var zones = await dbContext.ParkingZones
            .AsNoTracking()
            .Where(zone => zone.IsActive)
            .OrderBy(zone => zone.Code)
            .Select(zone => new
            {
                zone.Id,
                zone.Code,
                zone.Name,
                zone.MinimumDurationMinutes,
                zone.MaximumDurationMinutes
            })
            .ToListAsync(cancellationToken);

        var zoneIds = zones.Select(zone => zone.Id).ToArray();
        var tariffs = await dbContext.ParkingTariffs
            .AsNoTracking()
            .Where(tariff => tariff.IsActive && zoneIds.Contains(tariff.ZoneId))
            .OrderBy(tariff => tariff.Code)
            .Select(tariff => new ParkingTariffResponse(
                tariff.Id,
                tariff.ZoneId,
                tariff.Code,
                tariff.Name,
                tariff.PricePerMinuteMinor,
                tariff.Currency,
                tariff.MinimumDurationMinutes,
                tariff.MaximumDurationMinutes))
            .ToListAsync(cancellationToken);

        var tariffGroups = tariffs.ToLookup(tariff => tariff.ZoneId);
        var response = zones
            .Select(zone => new ParkingZoneResponse(
                zone.Id,
                zone.Code,
                zone.Name,
                zone.MinimumDurationMinutes,
                zone.MaximumDurationMinutes,
                tariffGroups[zone.Id].ToArray()))
            .ToArray();

        return Ok(response);
    }

    [HttpGet("{zoneId:guid}/tariffs")]
    public async Task<ActionResult<IReadOnlyList<ParkingTariffResponse>>> GetTariffs(
        Guid zoneId,
        CancellationToken cancellationToken)
    {
        var zoneIsActive = await dbContext.ParkingZones
            .AsNoTracking()
            .AnyAsync(zone => zone.Id == zoneId && zone.IsActive, cancellationToken);

        if (!zoneIsActive)
        {
            return NotFound();
        }

        var tariffs = await dbContext.ParkingTariffs
            .AsNoTracking()
            .Where(tariff => tariff.ZoneId == zoneId && tariff.IsActive)
            .OrderBy(tariff => tariff.Code)
            .Select(tariff => new ParkingTariffResponse(
                tariff.Id,
                tariff.ZoneId,
                tariff.Code,
                tariff.Name,
                tariff.PricePerMinuteMinor,
                tariff.Currency,
                tariff.MinimumDurationMinutes,
                tariff.MaximumDurationMinutes))
            .ToListAsync(cancellationToken);

        return Ok(tariffs);
    }
}
