using Bank.API.Application.Models;
using Bank.API.Application.Services;
using Bank.API.Domain.Entities;
using Bank.API.Domain.Enums;
using Bank.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bank.API.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = BankApiKeyAuthenticationHandler.SchemeName)]
[Route("api/bank/payments")]
public sealed class BankPaymentsController(BankPaymentProcessingService paymentService) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<BankPaymentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<BankPaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BankPaymentResponse>> Process(
        [FromBody] BankPaymentRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await paymentService.ProcessAsync(
                request, DateTimeOffset.UtcNow, cancellationToken);
            var response = ToResponse(result.Payment, result.IsReplay);

            if (result.IsReplay)
            {
                return Ok(response);
            }

            return CreatedAtAction(
                nameof(GetStatus),
                new { pspTransactionId = result.Payment.PspTransactionId },
                response);
        }
        catch (BankPaymentRequestConflictException exception)
        {
            return Conflict(new ProblemDetails
            {
                Title = "PSP transaction ID conflict",
                Detail = exception.Message,
                Status = StatusCodes.Status409Conflict
            });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid payment request",
                Detail = exception.Message,
                Status = StatusCodes.Status400BadRequest
            });
        }
    }

    /// <summary>
    /// Returns the stored result for the PSP transaction ID. This endpoint is also API-key protected.
    /// </summary>
    [HttpGet("{pspTransactionId:guid}")]
    [ProducesResponseType<BankPaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BankPaymentResponse>> GetStatus(
        Guid pspTransactionId,
        CancellationToken cancellationToken)
    {
        if (pspTransactionId == Guid.Empty)
        {
            return BadRequest();
        }

        var payment = await paymentService.FindByPspTransactionIdAsync(
            pspTransactionId, cancellationToken);

        return payment is null
            ? NotFound()
            : Ok(ToResponse(payment, isReplay: false));
    }

    private static BankPaymentResponse ToResponse(BankPayment payment, bool isReplay) => new(
        payment.Id,
        payment.PspTransactionId,
        payment.AmountMinor,
        payment.Currency,
        payment.Status,
        payment.DeclineReason,
        payment.ProcessedAtUtc,
        isReplay);
}

public sealed record BankPaymentResponse(
    Guid BankPaymentId,
    Guid PspTransactionId,
    long AmountMinor,
    string Currency,
    BankPaymentStatus Status,
    BankPaymentDeclineReason? DeclineReason,
    DateTimeOffset ProcessedAtUtc,
    bool IsReplay);
