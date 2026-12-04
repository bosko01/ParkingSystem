using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using PSP.API.Application.Options;

namespace PSP.API.Application.Services;

public sealed class CheckoutTokenService(IOptions<PspOptions> options)
{
    public string CreateToken(Guid merchantId, Guid pspTransactionId)
    {
        var key = Encoding.UTF8.GetBytes(options.Value.CheckoutTokenSigningKey!);
        var message = Encoding.UTF8.GetBytes($"sep-checkout:{merchantId:N}:{pspTransactionId:N}");
        return WebEncoders.Base64UrlEncode(HMACSHA256.HashData(key, message));
    }

    public string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public bool IsWellFormed(string? token)
    {
        if (token is null || token.Length != 43)
        {
            return false;
        }

        try
        {
            return WebEncoders.Base64UrlDecode(token).Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
