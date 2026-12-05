using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PSP.API.Application.Options;
using PSP.API.Contracts;
using PSP.API.Domain.Entities;
using PSP.API.Domain.Enums;
using PSP.API.Infrastructure.Persistence;

namespace PSP.API.Application.Services;

/// <summary>
/// Coordinates one durable PSP-to-bank initialization request and later authenticated status reads.
/// Database writes finish before each HTTP call; no SQL transaction spans a call to Bank.API.
/// </summary>
public sealed class PspBankPaymentService(
    PspDbContext dbContext,
    PspPaymentInitializationService paymentService,
    BankApiClient bankApi,
    IOptions<BankIntegrationOptions> options,
    TimeProvider timeProvider)
{
    public async Task<PspBankCheckoutResult?> InitializeCheckoutAsync(
        string checkoutToken,
        CancellationToken cancellationToken = default)
    {
        var payment = await paymentService.GetCheckoutAsync(checkoutToken, cancellationToken);
        return payment is null
            ? null
            : await InitializeBankFormAsync(payment.PspTransactionId, cancellationToken);
    }

    public async Task<PspPayment?> RefreshStatusAsync(
        Guid merchantId,
        Guid pspTransactionId,
        CancellationToken cancellationToken = default)
    {
        var payment = await paymentService.GetStatusAsync(merchantId, pspTransactionId, cancellationToken);
        if (payment is null || payment.Status is PspPaymentStatus.Reserved or PspPaymentStatus.Declined)
        {
            return payment;
        }

        if (payment.BankInitializationStatus is PspBankInitializationStatus.InProgress or
            PspBankInitializationStatus.TemporarilyUnavailable or PspBankInitializationStatus.Unknown)
        {
            // Reusing the same persisted request lets the bank replay its original PAYMENT_ID after a lost response.
            _ = await InitializeBankFormAsync(pspTransactionId, cancellationToken);
            payment = await LoadPaymentAsync(pspTransactionId, cancellationToken);
        }

        if (payment?.BankInitializationStatus != PspBankInitializationStatus.Initialized ||
            payment.BankPaymentId is not { } bankPaymentId)
        {
            return payment;
        }

        BankPaymentStatusResponse bankStatus;
        try
        {
            bankStatus = await bankApi.GetStatusAsync(bankPaymentId, cancellationToken);
        }
        catch (BankApiTemporarilyUnavailableException exception)
        {
            throw new PspBankTemporarilyUnavailableException(
                "Bankarski status trenutno nije dostupan; sačuvani PSP status nije promenjen.", exception);
        }
        catch (BankApiUnknownOutcomeException exception)
        {
            throw new PspBankOutcomeUnknownException(
                "Nije moguće pouzdano proveriti bankarski status; sačuvani PSP status nije promenjen.", exception);
        }
        catch (BankApiRejectedException exception)
        {
            throw new PspBankTemporarilyUnavailableException(
                "Bank.API nije prihvatio autentifikovani status zahtev; sačuvani PSP status nije promenjen.", exception);
        }

        Guid? globalTransactionId;
        try
        {
            ValidateBankStatusResponse(payment, bankStatus);
            globalTransactionId = ParseGlobalTransactionId(bankStatus.GlobalTransactionId);
        }
        catch (BankApiUnknownOutcomeException exception)
        {
            throw new PspBankOutcomeUnknownException(
                "Bank.API je vratio status koji ne može bezbedno da se potvrdi.", exception);
        }
        var trackedPayment = await LoadTrackedPaymentAsync(pspTransactionId, cancellationToken);
        if (trackedPayment is null)
        {
            return null;
        }

        try
        {
            trackedPayment.ApplyBankStatus(
                (PspBankPaymentStatus)bankStatus.Status,
                globalTransactionId,
                bankStatus.AcquirerTimestampUtc,
                timeProvider.GetUtcNow());
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            dbContext.ChangeTracker.Clear();
            trackedPayment = await LoadTrackedPaymentAsync(pspTransactionId, cancellationToken);
            if (trackedPayment is null)
            {
                return null;
            }

            trackedPayment.ApplyBankStatus(
                (PspBankPaymentStatus)bankStatus.Status,
                globalTransactionId,
                bankStatus.AcquirerTimestampUtc,
                timeProvider.GetUtcNow());
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return trackedPayment;
    }

    private async Task<PspBankCheckoutResult> InitializeBankFormAsync(
        Guid pspTransactionId,
        CancellationToken cancellationToken)
    {
        var payment = await LoadTrackedPaymentAsync(pspTransactionId, cancellationToken)
            ?? throw new InvalidOperationException("PSP transakcija više ne postoji.");

        if (payment.Status != PspPaymentStatus.Pending)
        {
            return new PspBankCheckoutResult(payment, null);
        }

        if (payment.BankInitializationStatus == PspBankInitializationStatus.Rejected)
        {
            return new PspBankCheckoutResult(payment, null);
        }

        if (payment.BankInitializationStatus == PspBankInitializationStatus.Initialized &&
            payment.BankFormExpiresAtUtc is { } existingFormExpiry &&
            timeProvider.GetUtcNow() >= existingFormExpiry)
        {
            var reconciled = await RefreshStatusAsync(payment.MerchantId, pspTransactionId, cancellationToken);
            return new PspBankCheckoutResult(reconciled ?? payment, null);
        }

        if (payment.BankInitializationStatus == PspBankInitializationStatus.NotStarted)
        {
            var now = timeProvider.GetUtcNow();
            if (now >= payment.PaymentExpiresAtUtc)
            {
                payment.MarkExpired(now);
                await dbContext.SaveChangesAsync(cancellationToken);
                return new PspBankCheckoutResult(payment, null);
            }

            var stan = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
            payment.StartBankInitialization(stan, now);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // A parallel browser request won the first write. Its persisted STAN and timestamp are authoritative.
                dbContext.ChangeTracker.Clear();
                payment = await LoadTrackedPaymentAsync(pspTransactionId, cancellationToken)
                    ?? throw new InvalidOperationException("PSP transakcija više ne postoji.");
            }
        }

        if (payment.BankStan is null || payment.BankPspTimestampUtc is null)
        {
            throw new InvalidOperationException("PSP transakcija nema sačuvane podatke za bankarsku inicijalizaciju.");
        }

        var bankRequest = new BankPaymentInitializationRequest(
            options.Value.MerchantId,
            payment.PspTransactionId,
            payment.BankStan,
            payment.BankPspTimestampUtc.Value,
            payment.AmountMinor,
            payment.Currency,
            payment.PaymentExpiresAtUtc);

        BankPaymentInitializationResponse response;
        try
        {
            response = await bankApi.InitializeAsync(bankRequest, cancellationToken);
            ValidateInitializationResponse(payment, response);
        }
        catch (BankApiRejectedException exception)
        {
            await PersistInitializationIssueAsync(
                pspTransactionId, PspBankInitializationStatus.Rejected, cancellationToken);
            throw new PspBankInitializationRejectedException(
                "Banka je odbila inicijalizaciju. Proverite status pre pokušaja nove naplate.", exception);
        }
        catch (BankApiTemporarilyUnavailableException exception)
        {
            await PersistInitializationIssueAsync(
                pspTransactionId, PspBankInitializationStatus.TemporarilyUnavailable, cancellationToken);
            throw new PspBankTemporarilyUnavailableException(
                "Banka je privremeno nedostupna. Ponovljeni zahtev koristi istu PSP transakciju.", exception);
        }
        catch (BankApiUnknownOutcomeException exception)
        {
            await PersistInitializationIssueAsync(
                pspTransactionId, PspBankInitializationStatus.Unknown, cancellationToken);
            throw new PspBankOutcomeUnknownException(
                "Ishod bankarske inicijalizacije nije poznat. Ponovljeni zahtev koristi istu PSP transakciju.", exception);
        }

        var initialized = await PersistInitializedAsync(
            pspTransactionId,
            response.PaymentId,
            response.FormExpiresAtUtc,
            cancellationToken);

        if (timeProvider.GetUtcNow() >= Min(response.FormExpiresAtUtc, payment.PaymentExpiresAtUtc))
        {
            var reconciled = await RefreshStatusAsync(initialized.MerchantId, pspTransactionId, cancellationToken);
            return new PspBankCheckoutResult(reconciled ?? initialized, null);
        }

        // The bearer PAYMENT_URL is used only for this redirect and is never persisted or logged.
        return new PspBankCheckoutResult(initialized, new Uri(response.PaymentUrl, UriKind.Absolute));
    }

    private async Task<PspPayment> PersistInitializedAsync(
        Guid pspTransactionId,
        Guid bankPaymentId,
        DateTimeOffset formExpiresAtUtc,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            dbContext.ChangeTracker.Clear();
            var payment = await LoadTrackedPaymentAsync(pspTransactionId, cancellationToken)
                ?? throw new InvalidOperationException("PSP transakcija više ne postoji.");
            payment.MarkBankInitialized(bankPaymentId, formExpiresAtUtc);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return payment;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                // Reload and retry only the same bank outcome; unrelated SQL errors remain visible.
            }
        }

        throw new InvalidOperationException("Bankarski PAYMENT_ID nije mogao biti sačuvan zbog ponovljenog SQL konflikta.");
    }

    private async Task PersistInitializationIssueAsync(
        Guid pspTransactionId,
        PspBankInitializationStatus status,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            dbContext.ChangeTracker.Clear();
            var payment = await LoadTrackedPaymentAsync(pspTransactionId, cancellationToken);
            if (payment is null || payment.BankInitializationStatus == PspBankInitializationStatus.Initialized)
            {
                return;
            }

            switch (status)
            {
                case PspBankInitializationStatus.TemporarilyUnavailable:
                    payment.MarkBankInitializationUnavailable();
                    break;
                case PspBankInitializationStatus.Unknown:
                    payment.MarkBankInitializationUnknown();
                    break;
                case PspBankInitializationStatus.Rejected:
                    payment.MarkBankInitializationRejected();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(status));
            }

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                // A concurrent successful response is reloaded and never overwritten by a late timeout.
            }
        }

        throw new InvalidOperationException("Ishod bankarske inicijalizacije nije mogao biti sačuvan posle SQL konflikta.");
    }

    private async Task<PspPayment?> LoadTrackedPaymentAsync(Guid pspTransactionId, CancellationToken cancellationToken)
    {
        return await dbContext.PspPayments
            .SingleOrDefaultAsync(payment => payment.PspTransactionId == pspTransactionId, cancellationToken);
    }

    private async Task<PspPayment?> LoadPaymentAsync(Guid pspTransactionId, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        return await dbContext.PspPayments.AsNoTracking()
            .SingleOrDefaultAsync(payment => payment.PspTransactionId == pspTransactionId, cancellationToken);
    }

    private void ValidateInitializationResponse(
        PspPayment payment,
        BankPaymentInitializationResponse response)
    {
        if (response.PaymentId == Guid.Empty || response.PspTransactionId != payment.PspTransactionId ||
            response.AmountMinor != payment.AmountMinor ||
            !string.Equals(response.Currency, payment.Currency, StringComparison.Ordinal) ||
            response.Status != (int)PspBankPaymentStatus.AwaitingCardEntry ||
            response.PaymentExpiresAtUtc.ToUniversalTime() != payment.PaymentExpiresAtUtc ||
            response.FormExpiresAtUtc.ToUniversalTime() <= payment.CreatedAtUtc ||
            response.FormExpiresAtUtc.ToUniversalTime() > payment.PaymentExpiresAtUtc ||
            !IsAllowedPaymentUrl(response.PaymentUrl, response.PaymentId))
        {
            throw new BankApiUnknownOutcomeException("Odgovor inicijalizacije Bank.API-ja ne odgovara sačuvanoj transakciji.");
        }
    }

    private bool IsAllowedPaymentUrl(string value, Guid paymentId)
    {
        var configuredOrigin = new Uri(options.Value.BaseUrl, UriKind.Absolute);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var paymentUri) ||
            paymentUri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(paymentUri.UserInfo) ||
            !string.IsNullOrEmpty(paymentUri.Fragment) ||
            !string.Equals(paymentUri.GetLeftPart(UriPartial.Authority),
                configuredOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = paymentUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 4 &&
               string.Equals(segments[0], "bank", StringComparison.Ordinal) &&
               string.Equals(segments[1], "checkout", StringComparison.Ordinal) &&
               Guid.TryParse(segments[2], out var returnedPaymentId) && returnedPaymentId == paymentId &&
               segments[3].Length is >= 40 and <= 50 &&
               segments[3].All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_') &&
               string.IsNullOrEmpty(paymentUri.Query);
    }

    private void ValidateBankStatusResponse(PspPayment payment, BankPaymentStatusResponse response)
    {
        if (response.PaymentId != payment.BankPaymentId ||
            response.PspTransactionId != payment.PspTransactionId ||
            response.AmountMinor != payment.AmountMinor ||
            !string.Equals(response.Currency, payment.Currency, StringComparison.Ordinal) ||
            !Enum.IsDefined(typeof(PspBankPaymentStatus), response.Status))
        {
            throw new BankApiUnknownOutcomeException("Bank.API status ne odgovara sačuvanoj PSP transakciji.");
        }

        var bankStatus = (PspBankPaymentStatus)response.Status;
        var globalTransactionId = ParseGlobalTransactionId(response.GlobalTransactionId);
        var acquirerTimestampUtc = response.AcquirerTimestampUtc?.ToUniversalTime();
        var reservationDeadlineUtc = payment.BankFormExpiresAtUtc is { } formExpiryUtc
            ? Min(formExpiryUtc, payment.PaymentExpiresAtUtc)
            : (DateTimeOffset?)null;
        if (bankStatus == PspBankPaymentStatus.Reserved &&
            (globalTransactionId is null ||
             acquirerTimestampUtc is null ||
             acquirerTimestampUtc.Value == default ||
             reservationDeadlineUtc is null ||
             acquirerTimestampUtc.Value >= reservationDeadlineUtc.Value))
        {
            throw new BankApiUnknownOutcomeException(
                "Status Reserved nema validan GLOBAL_TRANSACTION_ID ili ACQUIRER_TIMESTAMP pre isteka forme.");
        }

        if (response.AcquirerTimestampUtc is not null &&
            response.AcquirerTimestampUtc.Value > timeProvider.GetUtcNow().AddMinutes(5))
        {
            throw new BankApiUnknownOutcomeException("ACQUIRER_TIMESTAMP je neočekivano u budućnosti.");
        }
    }

    private static Guid? ParseGlobalTransactionId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Guid.TryParse(value, out var parsed) || parsed == Guid.Empty)
        {
            // Includes the historical !LEGACY! marker, which is never a transaction identifier.
            throw new BankApiUnknownOutcomeException("Bank.API je vratio nevalidan GLOBAL_TRANSACTION_ID.");
        }

        return parsed;
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;
}

public sealed record PspBankCheckoutResult(PspPayment Payment, Uri? PaymentUrl);

public sealed class PspBankInitializationRejectedException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class PspBankTemporarilyUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class PspBankOutcomeUnknownException(string message, Exception? innerException = null)
    : Exception(message, innerException);
