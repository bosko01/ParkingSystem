using System.Globalization;
using System.Text.Encodings.Web;
using Bank.API.Application.Models;
using Bank.API.Application.Services;
using Bank.API.Domain.Enums;
using Bank.API.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bank.API.Controllers;

[ApiController]
[AllowAnonymous]
[Route("bank/checkout/{paymentId:guid}/form")]
public sealed class BankCheckoutController(
    BankPaymentProcessingService paymentService,
    IAntiforgery antiforgery) : ControllerBase
{
    [HttpGet]
    [Produces("text/html")]
    public async Task<IActionResult> GetForm(Guid paymentId, CancellationToken cancellationToken)
    {
        var token = GetFormToken();
        if (token is null)
        {
            return NotFound();
        }

        Bank.API.Domain.Entities.BankPayment payment;
        try
        {
            payment = await paymentService.GetCheckoutFormPaymentAsync(paymentId, token, cancellationToken);
        }
        catch (BankPaymentFormNotFoundException)
        {
            return NotFound();
        }

        if (payment.Status != BankPaymentStatus.AwaitingCardEntry)
        {
            return Html(StatusPage(payment.Status));
        }

        if (DateTimeOffset.UtcNow >= payment.FormExpiresAtUtc ||
            DateTimeOffset.UtcNow >= payment.PaymentExpiresAtUtc)
        {
            return Html("<h1>Forma je istekla</h1><p>Nije izvršena rezervacija sredstava.</p>",
                StatusCodes.Status410Gone);
        }

        var antiForgeryTokens = antiforgery.GetAndStoreTokens(HttpContext);
        var encodedToken = HtmlEncoder.Default.Encode(antiForgeryTokens.RequestToken ?? string.Empty);
        var encodedPathToken = HtmlEncoder.Default.Encode(token);
        var paymentAmount = (payment.AmountMinor / 100m).ToString("N2", CultureInfo.InvariantCulture);
        var html = $"""
              <main>
                <h1>Bankarsko plaćanje</h1>
                <p>Iznos: <strong>{paymentAmount} {HtmlEncoder.Default.Encode(payment.Currency)}</strong></p>
                <p>Rok za plaćanje: <time>{payment.FormExpiresAtUtc:O}</time></p>
                <form method="post" action="/bank/checkout/{payment.Id:D}/{encodedPathToken}" autocomplete="off">
                  <input type="hidden" name="__RequestVerificationToken" value="{encodedToken}">
                  <label for="pan">PAN</label>
                  <input id="pan" name="PAN" type="text" inputmode="numeric" autocomplete="off" maxlength="23" required>
                  <label for="securityCode">SECURITY_CODE</label>
                  <input id="securityCode" name="SECURITY_CODE" type="password" inputmode="numeric" autocomplete="off" maxlength="3" required>
                  <label for="holder">CARD_HOLDER_NAME</label>
                  <input id="holder" name="CARD_HOLDER_NAME" type="text" autocomplete="off" maxlength="80" required>
                  <label for="expiry">MM/YY</label>
                  <input id="expiry" name="MM_YY" type="text" inputmode="numeric" autocomplete="off" placeholder="MM/YY" maxlength="5" required>
                  <button type="submit">Potvrdi plaćanje</button>
                </form>
              </main>
            """;

        return Html(html);
    }

    [HttpPost]
    [Consumes("application/x-www-form-urlencoded")]
    [Produces("text/html")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status410Gone)]
    public async Task<IActionResult> Submit(
        Guid paymentId,
        [FromForm(Name = "PAN")] string pan,
        [FromForm(Name = "SECURITY_CODE")] string securityCode,
        [FromForm(Name = "CARD_HOLDER_NAME")] string cardHolderName,
        [FromForm(Name = "MM_YY")] string expiry,
        CancellationToken cancellationToken)
    {
        var token = GetFormToken();
        if (token is null)
        {
            return NotFound();
        }

        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            return BadRequest(Html("<h1>Forma nije validna</h1><p>Osvežite stranicu i pokušajte ponovo.</p>"));
        }

        try
        {
            var result = await paymentService.CompleteCardEntryAsync(
                paymentId,
                token,
                new BankCardFormSubmission(pan, securityCode, cardHolderName, expiry),
                cancellationToken);
            return Html(StatusPage(result.Payment.Status));
        }
        catch (BankPaymentFormNotFoundException)
        {
            return NotFound();
        }
        catch (BankPaymentFormExpiredException)
        {
            return Html("<h1>Forma je istekla</h1><p>Nije izvršena rezervacija sredstava.</p>",
                StatusCodes.Status410Gone);
        }
        catch (BankCardFormValidationException exception)
        {
            return Html($"<h1>Podaci nisu ispravni</h1><p>{HtmlEncoder.Default.Encode(exception.Message)}</p>",
                StatusCodes.Status400BadRequest);
        }
    }

    private string? GetFormToken() =>
        HttpContext.Items.TryGetValue(CheckoutTokenRedactionMiddleware.FormTokenItemKey, out var token)
            ? token as string
            : null;

    private ContentResult Html(string content, int statusCode = StatusCodes.Status200OK) => new()
    {
        Content = $"<!doctype html><html lang=\"sr\"><head><meta charset=\"utf-8\"><meta name=\"referrer\" content=\"no-referrer\"><title>Bankarsko plaćanje</title></head><body>{content}</body></html>",
        ContentType = "text/html; charset=utf-8",
        StatusCode = statusCode
    };

    private static string StatusPage(BankPaymentStatus status) => status switch
    {
        BankPaymentStatus.Reserved => "<h1>Plaćanje je potvrđeno</h1><p>Sredstva su rezervisana.</p>",
        BankPaymentStatus.Declined => "<h1>Plaćanje je odbijeno</h1><p>Banka nije odobrila transakciju.</p>",
        BankPaymentStatus.AwaitingCardEntry => "<h1>Plaćanje čeka unos kartice</h1>",
        _ => "<h1>Status plaćanja nije prepoznat</h1>"
    };
}
