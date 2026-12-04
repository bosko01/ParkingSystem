using System.Security.Cryptography;
using System.Text;

namespace PSP.API.Security;

public static class PspMerchantApiKeyValidator
{
    public static bool IsValid(string? configuredKey, string? suppliedKey)
    {
        if (string.IsNullOrWhiteSpace(configuredKey) || string.IsNullOrEmpty(suppliedKey))
        {
            return false;
        }

        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(configuredKey));
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(suppliedKey));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
