using System.Security.Cryptography;
using System.Text;
using Bank.API.Domain.Entities;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Bank.API.Application.Services;

namespace Bank.API.Security;

/// <summary>
/// Creates bearer form tokens and one-way keyed card fingerprints. Raw card values
/// are used only in memory for the duration of a request.
/// </summary>
public sealed class BankPaymentSecurityService(IOptions<BankPaymentOptions> options)
{
    public void EnsureConfigured()
    {
        _ = GetKey(options.Value.CheckoutTokenKey, "Bank:CheckoutTokenKey");
        _ = GetKey(options.Value.PanFingerprintKey, "Bank:PanFingerprintKey");
    }

    public string CreateFormToken(Guid paymentId)
    {
        var key = GetKey(options.Value.CheckoutTokenKey, "Bank:CheckoutTokenKey");
        var tokenBytes = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"bank-form:{paymentId:N}"));
        return WebEncoders.Base64UrlEncode(tokenBytes);
    }

    public string HashFormToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public bool IsFormTokenValid(BankPayment payment, string? suppliedToken)
    {
        if (string.IsNullOrEmpty(suppliedToken))
        {
            return false;
        }

        var stored = Encoding.ASCII.GetBytes(payment.FormTokenHash);
        var supplied = Encoding.ASCII.GetBytes(HashFormToken(suppliedToken));
        return stored.Length == supplied.Length && CryptographicOperations.FixedTimeEquals(stored, supplied);
    }

    public string CreatePanFingerprint(string normalizedPan)
    {
        var key = GetKey(options.Value.PanFingerprintKey, "Bank:PanFingerprintKey");
        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"pan:{normalizedPan}")));
    }

    public string CreateCardholderFingerprint(string normalizedName)
    {
        var key = GetKey(options.Value.PanFingerprintKey, "Bank:PanFingerprintKey");
        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"name:{normalizedName}")));
    }

    public static bool FingerprintsMatch(string? stored, string computed)
    {
        if (stored is null)
        {
            return false;
        }

        var storedBytes = Encoding.ASCII.GetBytes(stored);
        var computedBytes = Encoding.ASCII.GetBytes(computed);
        return storedBytes.Length == computedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(storedBytes, computedBytes);
    }

    private static byte[] GetKey(string? configuredKey, string settingName)
    {
        if (string.IsNullOrWhiteSpace(configuredKey) || Encoding.UTF8.GetByteCount(configuredKey) < 32)
        {
            throw new InvalidOperationException($"{settingName} mora biti podešen kao ključ od najmanje 32 bajta.");
        }

        return Encoding.UTF8.GetBytes(configuredKey);
    }
}
