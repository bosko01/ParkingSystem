using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Bank.API.Application.Models;
using Bank.API.Domain.Entities;
using Bank.API.Domain.Enums;
using Bank.API.Infrastructure.Persistence;
using Bank.API.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bank.API.Application.Services;

/// <summary>
/// Owns initialization and final processing of the same BankPayment record.
/// Reservation of account funds and the final payment status are committed together.
/// </summary>
public sealed class BankPaymentProcessingService(
    BankDbContext dbContext,
    IOptions<BankPaymentOptions> options,
    BankPaymentSecurityService security,
    DevelopmentSyntheticSecurityCodeVerifier securityCodeVerifier,
    TimeProvider timeProvider)
{
    private const int MaximumConcurrencyAttempts = 3;
    private const int MaximumFormLifetimeMinutes = 10;

    public async Task<BankPaymentInitializationResult> InitializeAsync(
        BankPaymentInitializationRequest request,
        DateTimeOffset businessTimeUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateInitializationRequest(request);

        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.MerchantId) ||
            !string.Equals(request.BankMerchantId, settings.MerchantId, StringComparison.Ordinal))
        {
            throw new BankMerchantNotAllowedException();
        }

        // Key configuration is checked before a new record is written. A missing key fails closed.
        security.EnsureConfigured();
        _ = BuildBaseUri(settings.PublicBaseUrl);
        var now = businessTimeUtc.ToUniversalTime();
        var fingerprint = CreateInitializationFingerprint(request);

        var existing = await dbContext.BankPayments
            .AsNoTracking()
            .SingleOrDefaultAsync(payment => payment.PspTransactionId == request.PspTransactionId,
                cancellationToken);
        if (existing is not null)
        {
            return CreateInitializationResult(existing, fingerprint, isReplay: true);
        }

        var paymentExpiresAtUtc = request.PaymentExpiresAtUtc.ToUniversalTime();
        if (paymentExpiresAtUtc <= now)
        {
            throw new ArgumentException("Rok plaćanja mora biti u budućnosti.", nameof(request));
        }

        var formExpiresAtUtc = Min(now.AddMinutes(MaximumFormLifetimeMinutes), paymentExpiresAtUtc);
        var paymentId = CreatePaymentId(request.PspTransactionId);
        var formToken = security.CreateFormToken(paymentId);
        var payment = BankPayment.CreateAwaitingCardEntry(
            request.BankMerchantId,
            request.PspTransactionId,
            request.Stan,
            request.PspTimestamp,
            request.AmountMinor,
            request.Currency,
            now,
            paymentExpiresAtUtc,
            formExpiresAtUtc,
            security.HashFormToken(formToken),
            fingerprint,
            paymentId);

        dbContext.BankPayments.Add(payment);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return BuildInitializationResult(payment, formToken, isReplay: false);
        }
        catch (DbUpdateException exception) when (ContainsUniqueConstraintViolation(exception))
        {
            dbContext.ChangeTracker.Clear();
            existing = await dbContext.BankPayments
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.PspTransactionId == request.PspTransactionId,
                    cancellationToken);

            if (existing is null)
            {
                // A different unique constraint failed; do not disguise it as an idempotent replay.
                throw;
            }

            return CreateInitializationResult(existing, fingerprint, isReplay: true);
        }
    }

    public async Task<BankPaymentProcessingResult> CompleteCardEntryAsync(
        Guid paymentId,
        string? formToken,
        BankCardFormSubmission submission,
        CancellationToken cancellationToken = default)
    {
        if (paymentId == Guid.Empty)
        {
            throw new BankPaymentFormNotFoundException();
        }

        ArgumentNullException.ThrowIfNull(submission);

        for (var attempt = 1; attempt <= MaximumConcurrencyAttempts; attempt++)
        {
            try
            {
                return await CompleteCardEntryAttemptAsync(
                    paymentId, formToken, submission, cancellationToken);
            }
            catch (DbUpdateConcurrencyException exception)
            {
                dbContext.ChangeTracker.Clear();
                var current = await FindByPaymentIdAsync(paymentId, cancellationToken);
                if (current is not null && security.IsFormTokenValid(current, formToken) &&
                    current.Status != BankPaymentStatus.AwaitingCardEntry)
                {
                    return new BankPaymentProcessingResult(current, IsReplay: true);
                }

                if (attempt == MaximumConcurrencyAttempts)
                {
                    throw new InvalidOperationException(
                        "Plaćanje trenutno nije moglo biti završeno zbog konkurentne izmene. " +
                        "Proverite status istog PAYMENT_ID pre novog pokušaja.", exception);
                }
            }
        }

        throw new InvalidOperationException("Neočekivan završetak obrade kartičnog plaćanja.");
    }

    public Task<BankPayment?> FindByPaymentIdAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        if (paymentId == Guid.Empty)
        {
            throw new ArgumentException("PAYMENT_ID ne sme biti prazan.", nameof(paymentId));
        }

        return dbContext.BankPayments.AsNoTracking()
            .SingleOrDefaultAsync(payment => payment.Id == paymentId, cancellationToken);
    }

    public async Task<BankPayment> GetCheckoutFormPaymentAsync(
        Guid paymentId,
        string? formToken,
        CancellationToken cancellationToken = default)
    {
        var payment = await FindByPaymentIdAsync(paymentId, cancellationToken);
        if (payment is null || !security.IsFormTokenValid(payment, formToken))
        {
            throw new BankPaymentFormNotFoundException();
        }

        return payment;
    }

    private async Task<BankPaymentProcessingResult> CompleteCardEntryAttemptAsync(
        Guid paymentId,
        string? formToken,
        BankCardFormSubmission submission,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var payment = await dbContext.BankPayments
            .SingleOrDefaultAsync(item => item.Id == paymentId, cancellationToken);

        if (payment is null || !security.IsFormTokenValid(payment, formToken))
        {
            throw new BankPaymentFormNotFoundException();
        }

        if (payment.Status != BankPaymentStatus.AwaitingCardEntry)
        {
            await transaction.CommitAsync(cancellationToken);
            return new BankPaymentProcessingResult(payment, IsReplay: true);
        }

        var now = timeProvider.GetUtcNow();
        if (now >= payment.FormExpiresAtUtc || now >= payment.PaymentExpiresAtUtc)
        {
            throw new BankPaymentFormExpiredException();
        }

        // Invalidly formatted form data is rejected without consuming the single accepted attempt.
        var cardData = BankCardFormValidator.Validate(submission, now);
        var panFingerprint = security.CreatePanFingerprint(cardData.PanDigits);
        var card = await dbContext.BankCards
            .SingleOrDefaultAsync(item => item.PanFingerprint == panFingerprint, cancellationToken);
        var processedAtUtc = GetProcessingTimestampOrThrow(payment);

        if (card is null)
        {
            payment.MarkDeclined(BankPaymentDeclineReason.InvalidCard,
                CreateGlobalTransactionId(payment), processedAtUtc);
        }
        else if (card.Status != BankCardStatus.Active)
        {
            payment.MarkDeclined(BankPaymentDeclineReason.CardInactive,
                CreateGlobalTransactionId(payment), processedAtUtc, card.BankAccountId, card.Id);
        }
        else if (card.IsExpiredAt(now))
        {
            payment.MarkDeclined(BankPaymentDeclineReason.CardExpired,
                CreateGlobalTransactionId(payment), processedAtUtc, card.BankAccountId, card.Id);
        }
        else if (card.ExpiryMonth != cardData.ExpiryMonth || card.ExpiryYear != cardData.ExpiryYear)
        {
            payment.MarkDeclined(BankPaymentDeclineReason.InvalidCard,
                CreateGlobalTransactionId(payment), processedAtUtc, card.BankAccountId, card.Id);
        }
        else if (!BankPaymentSecurityService.FingerprintsMatch(
                     card.CardholderNameFingerprint,
                     security.CreateCardholderFingerprint(cardData.NormalizedCardHolderName)))
        {
            payment.MarkDeclined(BankPaymentDeclineReason.CardholderMismatch,
                CreateGlobalTransactionId(payment), processedAtUtc, card.BankAccountId, card.Id);
        }
        else if (!securityCodeVerifier.IsValid(cardData.SecurityCode))
        {
            payment.MarkDeclined(BankPaymentDeclineReason.SecurityCodeMismatch,
                CreateGlobalTransactionId(payment), processedAtUtc, card.BankAccountId, card.Id);
        }
        else
        {
            var account = await dbContext.BankAccounts
                .SingleAsync(item => item.Id == card.BankAccountId, cancellationToken);
            processedAtUtc = GetProcessingTimestampOrThrow(payment);
            if (!string.Equals(account.Currency, payment.Currency, StringComparison.Ordinal))
            {
                payment.MarkDeclined(BankPaymentDeclineReason.CurrencyMismatch,
                    CreateGlobalTransactionId(payment), processedAtUtc, account.Id, card.Id);
            }
            else if (!account.HasAvailableFunds(payment.AmountMinor))
            {
                payment.MarkDeclined(BankPaymentDeclineReason.InsufficientFunds,
                    CreateGlobalTransactionId(payment), processedAtUtc, account.Id, card.Id);
            }
            else
            {
                account.ReserveFunds(payment.AmountMinor);
                payment.MarkReserved(account.Id, card.Id,
                    CreateGlobalTransactionId(payment), processedAtUtc);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new BankPaymentProcessingResult(payment, IsReplay: false);
    }

    private DateTimeOffset GetProcessingTimestampOrThrow(BankPayment payment)
    {
        var now = timeProvider.GetUtcNow().ToUniversalTime();
        if (now >= payment.FormExpiresAtUtc || now >= payment.PaymentExpiresAtUtc)
        {
            throw new BankPaymentFormExpiredException();
        }

        return now;
    }

    private BankPaymentInitializationResult CreateInitializationResult(
        BankPayment payment,
        string requestedFingerprint,
        bool isReplay)
    {
        var storedFingerprint = Encoding.ASCII.GetBytes(payment.RequestFingerprint);
        var requested = Encoding.ASCII.GetBytes(requestedFingerprint);
        if (storedFingerprint.Length != requested.Length ||
            !CryptographicOperations.FixedTimeEquals(storedFingerprint, requested))
        {
            throw new BankPaymentRequestConflictException(
                "PSP transaction ID je već iskorišćen za drugačije podatke inicijalizacije.");
        }

        return BuildInitializationResult(payment, security.CreateFormToken(payment.Id), isReplay);
    }

    private BankPaymentInitializationResult BuildInitializationResult(
        BankPayment payment,
        string formToken,
        bool isReplay)
    {
        var baseUri = BuildBaseUri(options.Value.PublicBaseUrl);
        var path = $"bank/checkout/{payment.Id:D}/{formToken}";
        return new BankPaymentInitializationResult(payment, new Uri(baseUri, path).AbsoluteUri, isReplay);
    }

    private static Uri BuildBaseUri(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            uri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException("Bank:PublicBaseUrl mora biti apsolutni HTTPS URL.");
        }

        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
    }

    private static void ValidateInitializationRequest(BankPaymentInitializationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.BankMerchantId) || request.BankMerchantId.Length > 64 ||
            request.BankMerchantId.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
        {
            throw new ArgumentException("Bankarski MERCHANT_ID nije ispravan.", nameof(request));
        }

        if (request.PspTransactionId == Guid.Empty)
        {
            throw new ArgumentException("PSP transaction ID ne sme biti prazan.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.Stan) || request.Stan.Length > 12 ||
            request.Stan.Any(character => !char.IsAsciiDigit(character)))
        {
            throw new ArgumentException("STAN mora sadržati od 1 do 12 cifara.", nameof(request));
        }

        if (request.AmountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Iznos mora biti veći od nule.");
        }

        if (string.IsNullOrWhiteSpace(request.Currency) || request.Currency.Length != 3 ||
            request.Currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException("Valuta mora biti ISO oznaka od tri velika slova.", nameof(request));
        }
    }

    private static string CreateInitializationFingerprint(BankPaymentInitializationRequest request)
    {
        var normalized = string.Join('|',
            request.BankMerchantId,
            request.PspTransactionId.ToString("N"),
            request.Stan,
            request.PspTimestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            request.AmountMinor.ToString(CultureInfo.InvariantCulture),
            request.Currency,
            request.PaymentExpiresAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    private static Guid CreatePaymentId(Guid pspTransactionId)
    {
        Guid paymentId;
        do
        {
            paymentId = Guid.NewGuid();
        } while (paymentId == Guid.Empty || paymentId == pspTransactionId);

        return paymentId;
    }

    private static Guid CreateGlobalTransactionId(BankPayment payment)
    {
        Guid id;
        do
        {
            id = Guid.NewGuid();
        } while (id == payment.Id || id == payment.PspTransactionId);

        return id;
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;

    private static bool ContainsUniqueConstraintViolation(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 2601 or 2627 })
            {
                return true;
            }
        }

        return false;
    }
}
