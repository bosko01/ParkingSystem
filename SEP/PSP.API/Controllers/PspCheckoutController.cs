using System.Globalization;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PSP.API.Application.Services;
using PSP.API.Domain.Enums;
using PSP.API.Security;

namespace PSP.API.Controllers;

[ApiController]
[AllowAnonymous]
public sealed class PspCheckoutController(PspPaymentInitializationService paymentService) : ControllerBase
{
    [HttpGet("/checkout/{checkoutToken}")]
    [Produces("text/html")]
    public async Task<IActionResult> Show(
        CancellationToken cancellationToken)
    {
        SetPrivatePageHeaders();
        if (HttpContext.Items[CheckoutRequestPathRedactionMiddleware.CheckoutTokenItemKey] is not string checkoutToken)
        {
            return NotFound();
        }

        var payment = await paymentService.GetCheckoutAsync(checkoutToken, cancellationToken);
        if (payment is null)
        {
            return NotFound();
        }

        var expired = payment.Status == PspPaymentStatus.Expired;
        var merchantName = HtmlEncoder.Default.Encode(payment.Merchant.DisplayName);
        var amount = (payment.AmountMinor / 100m).ToString("0.00", CultureInfo.InvariantCulture);
        var expiry = payment.PaymentExpiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        var content = expired
            ? $"<!doctype html><html lang=\"sr\"><meta charset=\"utf-8\"><title>Plaćanje je isteklo</title><h1>Plaćanje je isteklo</h1><p>{merchantName}</p><p>{amount} {payment.Currency}</p></html>"
            : $"<!doctype html><html lang=\"sr\"><meta charset=\"utf-8\"><title>PSP plaćanje</title><h1>Potvrda porudžbine</h1><p>Trgovac: {merchantName}</p><p>Iznos: {amount} {payment.Currency}</p><p>Način plaćanja: platna kartica</p><p>Rok važenja: {expiry}</p><p>Nastavak kartičnog plaćanja trenutno nije dostupan.</p></html>";

        return new ContentResult
        {
            Content = content,
            ContentType = "text/html; charset=utf-8",
            StatusCode = expired ? StatusCodes.Status410Gone : StatusCodes.Status200OK
        };
    }

    private void SetPrivatePageHeaders()
    {
        Response.Headers.CacheControl = "no-store, no-cache, private, max-age=0";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["X-Frame-Options"] = "DENY";
        Response.Headers.ContentSecurityPolicy =
            "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'";
    }
}
