using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Parking.API.Application.Models;
using Parking.API.Domain.Entities;
using Parking.API.Infrastructure.Persistence;
using Parking.API.Security;

namespace Parking.API.Controllers;

[ApiController]
[Authorize]
[Route("api/parking/vehicles")]
public sealed class ParkingVehiclesController(
    ParkingDbContext dbContext,
    TimeProvider timeProvider) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ParkingVehicleResponse>>> GetMyVehicles(
        CancellationToken cancellationToken)
    {
        if (!User.TryGetParkingUserId(out var userId))
        {
            return Unauthorized();
        }

        var vehicles = await dbContext.ParkingVehicles
            .AsNoTracking()
            .Where(vehicle => vehicle.UserId == userId && vehicle.IsActive)
            .OrderBy(vehicle => vehicle.LicensePlate)
            .Select(vehicle => new ParkingVehicleResponse(
                vehicle.Id,
                vehicle.LicensePlate,
                vehicle.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(vehicles);
    }

    [HttpPost]
    public async Task<ActionResult<ParkingVehicleResponse>> AddVehicle(
        CreateParkingVehicleRequest request,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetParkingUserId(out var userId))
        {
            return Unauthorized();
        }

        ParkingVehicle vehicle;
        try
        {
            vehicle = ParkingVehicle.Create(userId, request.LicensePlate, timeProvider.GetUtcNow());
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = exception.Message });
        }

        dbContext.ParkingVehicles.Add(vehicle);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            return Conflict(new ProblemDetails
            {
                Title = "Ovo vozilo je već registrovano za korisnika."
            });
        }

        var response = new ParkingVehicleResponse(vehicle.Id, vehicle.LicensePlate, vehicle.CreatedAtUtc);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpDelete("{vehicleId:guid}")]
    public async Task<IActionResult> RemoveVehicle(Guid vehicleId, CancellationToken cancellationToken)
    {
        if (!User.TryGetParkingUserId(out var userId))
        {
            return Unauthorized();
        }

        var vehicle = await dbContext.ParkingVehicles
            .SingleOrDefaultAsync(
                item => item.Id == vehicleId && item.UserId == userId,
                cancellationToken);

        if (vehicle is null)
        {
            return NotFound();
        }

        vehicle.Deactivate();
        await dbContext.SaveChangesAsync(cancellationToken);
        return NoContent();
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
