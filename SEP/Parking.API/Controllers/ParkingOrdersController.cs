using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Parking.API.Application.Models;
using Parking.API.Application.Services;
using Parking.API.Security;

namespace Parking.API.Controllers;

[ApiController]
[Authorize]
[Route("api/parking/orders")]
public sealed class ParkingOrdersController(
    ParkingOrderCreationService creationService,
    ParkingPspCheckoutService pspCheckoutService) : ControllerBase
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

    [HttpPost("{orderId:guid}/checkout")]
    [ProducesResponseType<ParkingCheckoutResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ParkingCheckoutResponse>> StartCheckout(
        Guid orderId,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetParkingUserId(out var userId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await pspCheckoutService.InitializeAsync(userId, orderId, cancellationToken);
            if (result is null)
            {
                return NotFound();
            }

            if (result.CheckoutUrl is null)
            {
                var expired = string.Equals(result.PspStatus, "Expired", StringComparison.Ordinal);
                var status = expired ? StatusCodes.Status410Gone : StatusCodes.Status409Conflict;
                return StatusCode(status, new ProblemDetails
                {
                    Title = expired ? "PSP checkout expired" : "PSP transaction is not awaiting checkout",
                    Detail = "Parking nije označio nalog plaćenim niti je aktivirao parking sesiju.",
                    Status = status
                });
            }

            return Ok(new ParkingCheckoutResponse(
                result.ParkingOrderId,
                result.PspTransactionId,
                result.PspStatus,
                result.CheckoutUrl,
                result.IsReplay));
        }
        catch (ParkingOrderPaymentExpiredException exception)
        {
            return StatusCode(StatusCodes.Status410Gone, new ProblemDetails
            {
                Title = "Parking order expired",
                Detail = exception.Message,
                Status = StatusCodes.Status410Gone
            });
        }
        catch (ParkingOrderCannotStartPaymentException exception)
        {
            return Conflict(new ProblemDetails { Title = exception.Message });
        }
        catch (PspInitializationRejectedException exception)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new ProblemDetails
            {
                Title = "PSP rejected initialization",
                Detail = exception.Message,
                Status = StatusCodes.Status502BadGateway
            });
        }
        catch (PspInitializationTemporarilyUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
            {
                Title = "PSP temporarily unavailable",
                Detail = "Inicijalizacija nije potvrđena. Ponovljeni zahtev koristi iste sačuvane podatke.",
                Status = StatusCodes.Status503ServiceUnavailable
            });
        }
        catch (PspInitializationOutcomeUnknownException)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout, new ProblemDetails
            {
                Title = "PSP initialization outcome unknown",
                Detail = "Ishod nije poznat. Ponovljeni zahtev koristi isti MerchantOrderId i isti sadržaj.",
                Status = StatusCodes.Status504GatewayTimeout
            });
        }
    }
}
