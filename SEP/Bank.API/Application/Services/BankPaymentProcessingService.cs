using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Bank.API.Application.Models;
using Bank.API.Domain.Entities;
using Bank.API.Domain.Enums;
using Bank.API.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Bank.API.Application.Services;

public sealed class BankPaymentProcessingService(BankDbContext dbContext)
{
    private const int MaximumConcurrencyAttempts = 3;

    public async Task<BankPaymentProcessingResult> ProcessAsync(
        BankPaymentRequest request,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);

        var processedUtc = processedAtUtc.ToUniversalTime();
        var requestFingerprint = CreateRequestFingerprint(request);

        for (var attempt = 1; attempt <= MaximumConcurrencyAttempts; attempt++)
        {
            try
            {
                return await ProcessAttemptAsync(
                    request, requestFingerprint, processedUtc, cancellationToken);
            }
            catch (DbUpdateConcurrencyException exception)
            {
                // Another payment changed the same account. Retry with a fresh balance and rowversion.
                dbContext.ChangeTracker.Clear();

                if (attempt == MaximumConcurrencyAttempts)
                {
                    throw new InvalidOperationException(
                        "Plaćanje nije moglo biti obrađeno nakon ponovljenih concurrency konflikata.",
                        exception);
                }
            }
            catch (DbUpdateException exception) when (ContainsUniqueConstraintViolation(exception))
            {
                dbContext.ChangeTracker.Clear();

                var existing = await dbContext.BankPayments
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        payment => payment.PspTransactionId == request.PspTransactionId,
                        cancellationToken);

                if (existing is null)
                {
                    // Do not convert unrelated unique-key failures into an idempotent success.
                    throw;
                }

                return ReturnExistingOrRejectDifferentRequest(existing, requestFingerprint);
            }
        }

        throw new InvalidOperationException("Neočekivan završetak obrade bankarskog plaćanja.");
    }

    public async Task<BankPayment?> FindByPspTransactionIdAsync(
        Guid pspTransactionId,
        CancellationToken cancellationToken = default)
    {
        if (pspTransactionId == Guid.Empty)
        {
            throw new ArgumentException("Identifikator transakcije ne sme biti prazan.", nameof(pspTransactionId));
        }

        return await dbContext.BankPayments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                payment => payment.PspTransactionId == pspTransactionId,
                cancellationToken);
    }

    private async Task<BankPaymentProcessingResult> ProcessAttemptAsync(
        BankPaymentRequest request,
        string requestFingerprint,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken);

        var existing = await dbContext.BankPayments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                payment => payment.PspTransactionId == request.PspTransactionId,
                cancellationToken);

        if (existing is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return ReturnExistingOrRejectDifferentRequest(existing, requestFingerprint);
        }

        var card = await dbContext.BankCards
            .SingleOrDefaultAsync(card => card.CardToken == request.CardToken, cancellationToken);

        BankPayment payment;

        if (card is null)
        {
            payment = CreateDeclinedPayment(
                request, requestFingerprint, BankPaymentDeclineReason.InvalidCard, null, null, processedAtUtc);
        }
        else if (card.Status != BankCardStatus.Active)
        {
            payment = CreateDeclinedPayment(
                request, requestFingerprint, BankPaymentDeclineReason.CardInactive,
                card.BankAccountId, card.Id, processedAtUtc);
        }
        else if (card.IsExpiredAt(processedAtUtc))
        {
            payment = CreateDeclinedPayment(
                request, requestFingerprint, BankPaymentDeclineReason.CardExpired,
                card.BankAccountId, card.Id, processedAtUtc);
        }
        else
        {
            var account = await dbContext.BankAccounts
                .SingleAsync(account => account.Id == card.BankAccountId, cancellationToken);

            if (!string.Equals(account.Currency, request.Currency, StringComparison.Ordinal))
            {
                payment = CreateDeclinedPayment(
                    request, requestFingerprint, BankPaymentDeclineReason.CurrencyMismatch,
                    account.Id, card.Id, processedAtUtc);
            }
            else if (!account.HasAvailableFunds(request.AmountMinor))
            {
                payment = CreateDeclinedPayment(
                    request, requestFingerprint, BankPaymentDeclineReason.InsufficientFunds,
                    account.Id, card.Id, processedAtUtc);
            }
            else
            {
                account.ReserveFunds(request.AmountMinor);
                payment = BankPayment.CreateReserved(
                    request.PspTransactionId,
                    account.Id,
                    card.Id,
                    request.AmountMinor,
                    request.Currency,
                    requestFingerprint,
                    processedAtUtc);
            }
        }

        dbContext.BankPayments.Add(payment);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new BankPaymentProcessingResult(payment, IsReplay: false);
    }

    private static BankPayment CreateDeclinedPayment(
        BankPaymentRequest request,
        string requestFingerprint,
        BankPaymentDeclineReason reason,
        Guid? bankAccountId,
        Guid? bankCardId,
        DateTimeOffset processedAtUtc) =>
        BankPayment.CreateDeclined(
            request.PspTransactionId,
            bankAccountId,
            bankCardId,
            request.AmountMinor,
            request.Currency,
            reason,
            requestFingerprint,
            processedAtUtc);

    private static BankPaymentProcessingResult ReturnExistingOrRejectDifferentRequest(
        BankPayment existing,
        string requestFingerprint)
    {
        var existingFingerprint = Encoding.ASCII.GetBytes(existing.RequestFingerprint);
        var requestedFingerprint = Encoding.ASCII.GetBytes(requestFingerprint);

        if (!CryptographicOperations.FixedTimeEquals(existingFingerprint, requestedFingerprint))
        {
            throw new BankPaymentRequestConflictException(
                "PSP transaction ID je već iskorišćen za drugačije podatke plaćanja.");
        }

        return new BankPaymentProcessingResult(existing, IsReplay: true);
    }

    private static void ValidateRequest(BankPaymentRequest request)
    {
        if (request.PspTransactionId == Guid.Empty)
        {
            throw new ArgumentException("PSP transaction ID ne sme biti prazan.", nameof(request));
        }

        if (request.CardToken == Guid.Empty)
        {
            throw new ArgumentException("Token testne kartice ne sme biti prazan.", nameof(request));
        }

        if (request.AmountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Iznos mora biti veći od nule.");
        }

        if (string.IsNullOrWhiteSpace(request.Currency) ||
            request.Currency.Length != 3 ||
            request.Currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException(
                "Valuta mora biti ISO oznaka od tri velika slova.", nameof(request));
        }
    }

    private static string CreateRequestFingerprint(BankPaymentRequest request)
    {
        var normalized = string.Concat(
            request.CardToken.ToString("N"), "|",
            request.AmountMinor.ToString(CultureInfo.InvariantCulture), "|",
            request.Currency);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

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
