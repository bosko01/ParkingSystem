using System.Globalization;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PSP.API.Domain.Entities;
using PSP.API.Application.Services;
using PSP.API.Domain.Enums;
using PSP.API.Security;

namespace PSP.API.Controllers;

[ApiController]
[AllowAnonymous]
public sealed class PspCheckoutController(
    PspPaymentInitializationService paymentService,
    PspBankPaymentService bankPaymentService,
    IAntiforgery antiforgery) : ControllerBase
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
        string content;
        if (expired)
        {
            content = $"<!doctype html><html lang=\"sr\"><meta charset=\"utf-8\"><title>Plaćanje je isteklo</title><h1>Plaćanje je isteklo</h1><p>{merchantName}</p><p>{amount} {payment.Currency}</p></html>";
        }
        else if (payment.Status == PspPaymentStatus.Reserved)
        {
            content = $"<!doctype html><html lang=\"sr\"><meta charset=\"utf-8\"><title>Sredstva su rezervisana</title><h1>Sredstva su rezervisana</h1><p>{merchantName}</p><p>{amount} {payment.Currency}</p><p>Parking sesija još nije aktivirana.</p></html>";
        }
        else if (payment.Status == PspPaymentStatus.Declined ||
                 payment.BankInitializationStatus == PSP.API.Domain.Enums.PspBankInitializationStatus.Rejected)
        {
            content = $"<!doctype html><html lang=\"sr\"><meta charset=\"utf-8\"><title>Plaćanje nije odobreno</title><h1>Plaćanje nije odobreno</h1><p>{merchantName}</p><p>{amount} {payment.Currency}</p></html>";
        }
        else
        {
            var antiForgeryTokens = antiforgery.GetAndStoreTokens(HttpContext);
            var encodedRequestToken = HtmlEncoder.Default.Encode(antiForgeryTokens.RequestToken ?? string.Empty);
            var encodedCheckoutToken = HtmlEncoder.Default.Encode(checkoutToken);
            var message = payment.BankInitializationStatus switch
            {
                PSP.API.Domain.Enums.PspBankInitializationStatus.Unknown => "Ishod prethodnog zahteva nije poznat. Provera koristi istu transakciju i neće napraviti novi pokušaj naplate.",
                PSP.API.Domain.Enums.PspBankInitializationStatus.TemporarilyUnavailable => "Banka je privremeno nedostupna. Pokušajte ponovo; zahtev ostaje vezan za istu transakciju.",
                PSP.API.Domain.Enums.PspBankInitializationStatus.Initialized => "Nastavite na bezbednoj bankarskoj formi.",
                _ => "Podaci i iznos su zaključani. Nastavite na bezbednoj bankarskoj formi."
            };
            content = $"""
                <!doctype html><html lang="sr"><head><meta charset="utf-8"><title>PSP plaćanje</title></head>
                <body><main><h1>Potvrda porudžbine</h1><p>Trgovac: {merchantName}</p>
                <p>Iznos: {amount} {payment.Currency}</p><p>Način plaćanja: platna kartica</p>
                <p>Rok važenja: {expiry}</p><p>{HtmlEncoder.Default.Encode(message)}</p>
                <form method="post" action="/checkout/{encodedCheckoutToken}">
                <input type="hidden" name="__RequestVerificationToken" value="{encodedRequestToken}">
                <button type="submit">Nastavi na bankarsko plaćanje</button></form></main></body></html>
                """;
        }

        return new ContentResult
        {
            Content = content,
            ContentType = "text/html; charset=utf-8",
            StatusCode = expired ? StatusCodes.Status410Gone : StatusCodes.Status200OK
        };
    }

    [HttpPost("/checkout/{checkoutToken}")]
    [Produces("text/html")]
    public async Task<IActionResult> ContinueToBank(CancellationToken cancellationToken)
    {
        SetPrivatePageHeaders();
        if (HttpContext.Items[CheckoutRequestPathRedactionMiddleware.CheckoutTokenItemKey] is not string checkoutToken)
        {
            return NotFound();
        }

        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            return Html("<h1>Forma nije validna</h1><p>Osvežite stranicu i pokušajte ponovo.</p>",
                StatusCodes.Status400BadRequest);
        }

        try
        {
            var result = await bankPaymentService.InitializeCheckoutAsync(checkoutToken, cancellationToken);
            if (result is null)
            {
                return NotFound();
            }

            if (result.Payment.Status == PspPaymentStatus.Expired)
            {
                return Html("<h1>Plaćanje je isteklo</h1>", StatusCodes.Status410Gone);
            }

            if (result.Payment.Status == PspPaymentStatus.Reserved)
            {
                return Html("<h1>Sredstva su rezervisana.</h1><p>Parking sesija još nije aktivirana.</p>");
            }

            if (result.Payment.Status == PspPaymentStatus.Declined || result.PaymentUrl is null)
            {
                return Html("<h1>Banka nije prihvatila inicijalizaciju plaćanja.</h1>",
                    StatusCodes.Status502BadGateway);
            }

            // BankApiClient validates HTTPS origin, payment ID and the expected bank checkout path.
            return Redirect(result.PaymentUrl.AbsoluteUri);
        }
        catch (PspBankInitializationRejectedException)
        {
            return Html("<h1>Banka je odbila inicijalizaciju.</h1><p>Proverite status pre novog pokušaja.</p>",
                StatusCodes.Status502BadGateway);
        }
        catch (PspBankTemporarilyUnavailableException)
        {
            return Html("<h1>Banka je privremeno nedostupna.</h1><p>Možete bezbedno ponoviti proveru iste transakcije.</p>",
                StatusCodes.Status503ServiceUnavailable);
        }
        catch (PspBankOutcomeUnknownException)
        {
            return Html("<h1>Ishod zahteva nije poznat.</h1><p>Nemojte pokretati novu transakciju. Ponovljena provera koristi iste podatke.</p>",
                StatusCodes.Status504GatewayTimeout);
        }
    }

    private ContentResult Html(string content, int statusCode = StatusCodes.Status200OK) => new()
    {
        Content = $"<!doctype html><html lang=\"sr\"><meta charset=\"utf-8\"><body>{content}</body></html>",
        ContentType = "text/html; charset=utf-8",
        StatusCode = statusCode
    };

    private void SetPrivatePageHeaders()
    {
        Response.Headers.CacheControl = "no-store, no-cache, private, max-age=0";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["X-Frame-Options"] = "DENY";
        Response.Headers.ContentSecurityPolicy =
            "default-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'; object-src 'none'";
    }
}
