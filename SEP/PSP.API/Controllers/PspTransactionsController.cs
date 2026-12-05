using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PSP.API.Application.Services;
using PSP.API.Contracts;
using PSP.API.Domain.Entities;
using PSP.API.Security;

namespace PSP.API.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = PspMerchantApiKeyAuthenticationHandler.SchemeName)]
[Route("api/psp/transactions")]
public sealed class PspTransactionsController(
    PspPaymentInitializationService paymentService,
    PspBankPaymentService bankPaymentService) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<PspTransactionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<PspTransactionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PspTransactionResponse>> Initialize(
        [FromBody] PspTransactionInitializationRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var merchantId = GetAuthenticatedMerchantId();
            var result = await paymentService.InitializeAsync(merchantId, request, cancellationToken);
            var response = ToResponse(result.Payment, result.CheckoutUrl, result.IsReplay);
            if (result.IsReplay)
            {
                return Ok(response);
            }

            return CreatedAtAction(
                nameof(GetStatus),
                new { pspTransactionId = result.Payment.PspTransactionId },
                response);
        }
        catch (PspPaymentRequestConflictException exception)
        {
            return Conflict(ToProblem("Merchant order conflict", exception.Message, StatusCodes.Status409Conflict));
        }
        catch (PspMerchantUnavailableException)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ToProblem("Merchant unavailable", "Merchant nije aktivan ili ne postoji.", StatusCodes.Status403Forbidden));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(ToProblem("Invalid transaction request", exception.Message,
                StatusCodes.Status400BadRequest));
        }
    }

    [HttpGet("{pspTransactionId:guid}")]
    [ProducesResponseType<PspTransactionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PspTransactionResponse>> GetStatus(
        Guid pspTransactionId,
        CancellationToken cancellationToken)
    {
        if (pspTransactionId == Guid.Empty)
        {
            return NotFound();
        }

        try
        {
            var payment = await bankPaymentService.RefreshStatusAsync(
                GetAuthenticatedMerchantId(), pspTransactionId, cancellationToken);
            return payment is null
                ? NotFound()
                : Ok(ToResponse(payment, checkoutUrl: null, isReplay: false));
        }
        catch (PspBankTemporarilyUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                ToProblem("Bank status unavailable", "Bank.API status trenutno nije dostupan.",
                    StatusCodes.Status503ServiceUnavailable));
        }
        catch (PspBankOutcomeUnknownException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                ToProblem("Bank status unresolved", "Bankarski ishod nije moguće pouzdano potvrditi.",
                    StatusCodes.Status503ServiceUnavailable));
        }
    }

    private Guid GetAuthenticatedMerchantId()
    {
        var merchantId = User.FindFirstValue(PspMerchantApiKeyAuthenticationHandler.MerchantIdClaim);
        return Guid.TryParse(merchantId, out var parsed) ? parsed : Guid.Empty;
    }

    private static PspTransactionResponse ToResponse(PspPayment payment, string? checkoutUrl, bool isReplay) => new(
        payment.PspTransactionId,
        payment.MerchantId,
        payment.MerchantOrderId,
        payment.AmountMinor,
        payment.Currency,
        payment.Status.ToString(),
        payment.CreatedAtUtc,
        payment.PaymentExpiresAtUtc,
        checkoutUrl,
        isReplay);

    private static ProblemDetails ToProblem(string title, string detail, int status) => new()
    {
        Title = title,
        Detail = detail,
        Status = status
    };
}
