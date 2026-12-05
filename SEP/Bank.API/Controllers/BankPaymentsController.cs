using Bank.API.Application.Models;
using Bank.API.Application.Services;
using Bank.API.Domain.Entities;
using Bank.API.Domain.Enums;
using Bank.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Bank.API.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = BankApiKeyAuthenticationHandler.SchemeName)]
[Route("api/bank/payments")]
public sealed class BankPaymentsController(BankPaymentProcessingService paymentService) : ControllerBase
{
    [HttpPost("initialize")]
    [ProducesResponseType<BankPaymentInitializationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<BankPaymentInitializationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BankPaymentInitializationResponse>> Initialize(
        [FromBody] BankPaymentInitializationRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            Response.Headers.CacheControl = "no-store";
            var result = await paymentService.InitializeAsync(
                request, DateTimeOffset.UtcNow, cancellationToken);
            var response = ToInitializationResponse(result);
            if (result.IsReplay)
            {
                return Ok(response);
            }

            return CreatedAtAction(
                nameof(GetStatus),
                new { paymentId = result.Payment.Id },
                response);
        }
        catch (BankMerchantNotAllowedException)
        {
            return Forbid();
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
                Title = "Invalid bank payment initialization",
                Detail = exception.Message,
                Status = StatusCodes.Status400BadRequest
            });
        }
    }

    /// <summary>Authenticated PSP status lookup by the bank-owned PAYMENT_ID.</summary>
    [HttpGet("{paymentId:guid}")]
    [ProducesResponseType<BankPaymentStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BankPaymentStatusResponse>> GetStatus(
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        if (paymentId == Guid.Empty)
        {
            return BadRequest();
        }

        var payment = await paymentService.FindByPaymentIdAsync(paymentId, cancellationToken);
        return payment is null ? NotFound() : Ok(ToStatusResponse(payment));
    }

    private static BankPaymentInitializationResponse ToInitializationResponse(
        BankPaymentInitializationResult result) => new(
        result.Payment.Id,
        result.Payment.PspTransactionId,
        result.Payment.AmountMinor,
        result.Payment.Currency,
        result.Payment.Status,
        result.Payment.PaymentExpiresAtUtc,
        result.Payment.FormExpiresAtUtc,
        result.PaymentUrl,
        result.IsReplay);

    internal static BankPaymentStatusResponse ToStatusResponse(BankPayment payment) => new(
        payment.Id,
        payment.PspTransactionId,
        payment.AmountMinor,
        payment.Currency,
        payment.Status,
        payment.DeclineReason,
        payment.GlobalTransactionId,
        payment.ProcessedAtUtc,
        payment.AcquirerTimestampUtc);
}

public sealed record BankPaymentInitializationResponse(
    Guid PaymentId,
    Guid PspTransactionId,
    long AmountMinor,
    string Currency,
    BankPaymentStatus Status,
    DateTimeOffset PaymentExpiresAtUtc,
    DateTimeOffset FormExpiresAtUtc,
    string PaymentUrl,
    bool IsReplay);

public sealed record BankPaymentStatusResponse(
    Guid PaymentId,
    Guid PspTransactionId,
    long AmountMinor,
    string Currency,
    BankPaymentStatus Status,
    BankPaymentDeclineReason? DeclineReason,
    Guid? GlobalTransactionId,
    DateTimeOffset? ProcessedAtUtc,
    DateTimeOffset? AcquirerTimestampUtc);
