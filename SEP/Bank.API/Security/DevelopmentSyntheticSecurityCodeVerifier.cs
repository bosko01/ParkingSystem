using System.Security.Cryptography;
using System.Text;

namespace Bank.API.Security;

/// <summary>
/// Development-only synthetic check. The expected value is not persisted or logged.
/// Production deployments never accept a simulated security code.
/// </summary>
public sealed class DevelopmentSyntheticSecurityCodeVerifier(bool isDevelopment)
{
    public bool IsValid(string suppliedCode)
    {
        if (!isDevelopment)
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes("123");
        var supplied = Encoding.ASCII.GetBytes(suppliedCode);
        return expected.Length == supplied.Length && CryptographicOperations.FixedTimeEquals(expected, supplied);
    }
}
