using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PSP.API.Application.Options;
using PSP.API.Contracts;
using PSP.API.Domain.Entities;
using PSP.API.Infrastructure.Persistence;

namespace PSP.API.Application.Services;

public sealed class PspPaymentInitializationService(
    PspDbContext dbContext,
    IOptions<PspOptions> options,
    CheckoutTokenService checkoutTokens,
    TimeProvider timeProvider)
{
    public async Task<PspPaymentInitializationResult> InitializeAsync(
        Guid authenticatedMerchantId,
        PspTransactionInitializationRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateRequestShape(request);
        if (authenticatedMerchantId == Guid.Empty || request.MerchantId != authenticatedMerchantId)
        {
            throw new PspMerchantUnavailableException();
        }

        var merchant = await dbContext.Merchants
            .SingleOrDefaultAsync(item => item.Id == authenticatedMerchantId, cancellationToken);
        if (merchant is null || !merchant.IsActive)
        {
            throw new PspMerchantUnavailableException();
        }

        var merchantOptions = FindMerchantOptions(authenticatedMerchantId);
        var fingerprint = CreateRequestFingerprint(request);

        // A retry is resolved before time-sensitive checks, so the same request remains
        // idempotent even if its original payment window has since expired.
        var existing = await dbContext.PspPayments.SingleOrDefaultAsync(
            payment => payment.MerchantId == authenticatedMerchantId &&
                       payment.MerchantOrderId == request.MerchantOrderId,
            cancellationToken);
        if (existing is not null)
        {
            return await ReplayAsync(existing, fingerprint, cancellationToken);
        }

        var now = timeProvider.GetUtcNow();
        var requestedExpiryUtc = request.PaymentExpiresAtUtc.ToUniversalTime();
        var merchantTimestampUtc = request.MerchantTimestamp.ToUniversalTime();
        if (merchantTimestampUtc > now.AddMinutes(options.Value.MerchantTimestampFutureSkewMinutes))
        {
            throw new ArgumentException("MerchantTimestamp ne može biti značajno u budućnosti.",
                nameof(request.MerchantTimestamp));
        }

        if (requestedExpiryUtc <= now || requestedExpiryUtc <= merchantTimestampUtc)
        {
            throw new ArgumentException("PaymentExpiresAtUtc mora biti u budućnosti i nakon MerchantTimestamp.",
                nameof(request.PaymentExpiresAtUtc));
        }

        var maximumExpiryUtc = now.AddMinutes(options.Value.CheckoutLifetimeMinutes);
        var effectiveExpiryUtc = requestedExpiryUtc < maximumExpiryUtc ? requestedExpiryUtc : maximumExpiryUtc;
        var transactionId = Guid.NewGuid();
        var checkoutToken = checkoutTokens.CreateToken(authenticatedMerchantId, transactionId);
        var checkoutTokenHash = checkoutTokens.HashToken(checkoutToken);
        var payment = PspPayment.Create(
            authenticatedMerchantId,
            request.MerchantOrderId,
            request.AmountMinor,
            request.Currency,
            merchantTimestampUtc,
            now,
            effectiveExpiryUtc,
            fingerprint,
            checkoutTokenHash,
            merchantOptions.SuccessUrl!,
            merchantOptions.FailedUrl!,
            merchantOptions.ErrorUrl!,
            transactionId);

        dbContext.PspPayments.Add(payment);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return CreateResult(payment, isReplay: false);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            dbContext.Entry(payment).State = EntityState.Detached;
            var winner = await dbContext.PspPayments.SingleOrDefaultAsync(
                item => item.MerchantId == authenticatedMerchantId &&
                        item.MerchantOrderId == request.MerchantOrderId,
                cancellationToken);
            if (winner is null)
            {
                // A different unique constraint failed. Do not disguise an unrelated SQL error.
                throw;
            }

            return await ReplayAsync(winner, fingerprint, cancellationToken);
        }
    }

    public async Task<PspPayment?> GetStatusAsync(
        Guid authenticatedMerchantId,
        Guid pspTransactionId,
        CancellationToken cancellationToken = default)
    {
        var payment = await dbContext.PspPayments.SingleOrDefaultAsync(
            item => item.PspTransactionId == pspTransactionId && item.MerchantId == authenticatedMerchantId,
            cancellationToken);
        if (payment is null)
        {
            return null;
        }

        if (payment.MarkExpired(timeProvider.GetUtcNow()))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return payment;
    }

    public async Task<PspPayment?> GetCheckoutAsync(
        string checkoutToken,
        CancellationToken cancellationToken = default)
    {
        if (!checkoutTokens.IsWellFormed(checkoutToken))
        {
            return null;
        }

        var tokenHash = checkoutTokens.HashToken(checkoutToken);
        var payment = await dbContext.PspPayments
            .Include(item => item.Merchant)
            .SingleOrDefaultAsync(item => item.CheckoutTokenHash == tokenHash, cancellationToken);
        if (payment is null)
        {
            return null;
        }

        if (payment.MarkExpired(timeProvider.GetUtcNow()))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return payment;
    }

    public string CreateCheckoutUrl(PspPayment payment)
    {
        var token = checkoutTokens.CreateToken(payment.MerchantId, payment.PspTransactionId);
        if (!string.Equals(checkoutTokens.HashToken(token), payment.CheckoutTokenHash, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Checkout token potpis se ne poklapa sa sačuvanim zapisom; proverite da li je ključ rotiran.");
        }

        return $"{options.Value.CheckoutBaseUrl.TrimEnd('/')}/checkout/{token}";
    }

    private async Task<PspPaymentInitializationResult> ReplayAsync(
        PspPayment payment,
        string requestedFingerprint,
        CancellationToken cancellationToken)
    {
        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(payment.RequestFingerprint),
                Convert.FromHexString(requestedFingerprint)))
        {
            throw new PspPaymentRequestConflictException(
                "MerchantOrderId je već korišćen sa drugačijim sadržajem zahteva.");
        }

        if (payment.MarkExpired(timeProvider.GetUtcNow()))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return CreateResult(payment, isReplay: true);
    }

    private PspPaymentInitializationResult CreateResult(PspPayment payment, bool isReplay) =>
        new(payment, CreateCheckoutUrl(payment), isReplay);

    private PspMerchantOptions FindMerchantOptions(Guid merchantId)
    {
        var optionsById = options.Value.Merchants.FirstOrDefault(pair =>
            Guid.TryParse(pair.Key, out var configuredId) && configuredId == merchantId).Value;

        return optionsById ?? throw new PspMerchantUnavailableException();
    }

    private static string CreateRequestFingerprint(PspTransactionInitializationRequest request)
    {
        var normalized = string.Join('\n',
            request.MerchantId.ToString("N"),
            request.MerchantOrderId,
            request.AmountMinor.ToString(CultureInfo.InvariantCulture),
            request.Currency,
            request.MerchantTimestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            request.PaymentExpiresAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
    }

    private static void ValidateRequestShape(PspTransactionInitializationRequest request)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        if (request.MerchantId == Guid.Empty)
        {
            throw new ArgumentException("MerchantId ne sme biti prazan.", nameof(request.MerchantId));
        }

        if (string.IsNullOrWhiteSpace(request.MerchantOrderId) ||
            request.MerchantOrderId.Length > 64 ||
            request.MerchantOrderId.Any(character => character is < '!' or > '~'))
        {
            throw new ArgumentException("MerchantOrderId mora sadržati 1–64 vidljiva ASCII karaktera.",
                nameof(request.MerchantOrderId));
        }

        if (request.AmountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request.AmountMinor), "Iznos mora biti pozitivan.");
        }

        if (string.IsNullOrWhiteSpace(request.Currency) || request.Currency.Length != 3 ||
            request.Currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException("Valuta mora biti ISO oznaka od tri velika slova.", nameof(request.Currency));
        }

        if (request.MerchantTimestamp == default || request.PaymentExpiresAtUtc == default ||
            request.PaymentExpiresAtUtc.ToUniversalTime() <= request.MerchantTimestamp.ToUniversalTime())
        {
            throw new ArgumentException("Zahtev mora sadržati validna vremena i rok nakon MerchantTimestamp.");
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.GetBaseException() is SqlException { Number: 2601 or 2627 };
}

public sealed record PspPaymentInitializationResult(PspPayment Payment, string CheckoutUrl, bool IsReplay);
