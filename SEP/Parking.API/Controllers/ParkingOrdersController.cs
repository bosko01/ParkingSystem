using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Parking.API.Application.Models;
using Parking.API.Application.Services;
using Parking.API.Security;

namespace Parking.API.Controllers;

[ApiController]
[Authorize]
[Route("api/parking/orders")]
public sealed class ParkingOrdersController(ParkingOrderCreationService creationService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ParkingOrderResponse>> CreateOrder(
        CreateParkingOrderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetParkingUserId(out var userId))
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return BadRequest(new ProblemDetails { Title = "Idempotency-Key zaglavlje je obavezno." });
        }

        try
        {
            var result = await creationService.CreateAsync(
                userId, request, idempotencyKey, cancellationToken);

            if (!result.WasCreated)
            {
                return Ok(result.Order);
            }

            return StatusCode(StatusCodes.Status201Created, result.Order);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = exception.Message });
        }
        catch (KeyNotFoundException exception)
        {
            return NotFound(new ProblemDetails { Title = exception.Message });
        }
        catch (ParkingOrderIdempotencyConflictException exception)
        {
            return Conflict(new ProblemDetails { Title = exception.Message });
        }
    }
}
