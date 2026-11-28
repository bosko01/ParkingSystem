using System.Security.Cryptography;
using System.Text;

namespace Bank.API.Security;

public static class BankApiKeyValidator
{
    private const int MinimumKeyLengthBytes = 32;

    public static bool IsValid(string? configuredKey, string? suppliedKey)
    {
        if (string.IsNullOrWhiteSpace(configuredKey) ||
            Encoding.UTF8.GetByteCount(configuredKey) < MinimumKeyLengthBytes ||
            string.IsNullOrEmpty(suppliedKey))
        {
            return false;
        }

        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(configuredKey));
        var suppliedHash = SHA256.HashData(Encoding.UTF8.GetBytes(suppliedKey));
        return CryptographicOperations.FixedTimeEquals(configuredHash, suppliedHash);
    }
}
