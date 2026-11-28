using Bank.API.Security;

namespace Bank.API.Tests;

public sealed class BankApiKeyValidatorTests
{
    [Fact]
    public void IsValid_AcceptsOnlyConfiguredNonEmptyKey()
    {
        const string strongKey = "development-test-key-with-at-least-32-bytes";

        Assert.True(BankApiKeyValidator.IsValid(strongKey, strongKey));
        Assert.False(BankApiKeyValidator.IsValid(strongKey, "wrong-key"));
        Assert.False(BankApiKeyValidator.IsValid(null, strongKey));
        Assert.False(BankApiKeyValidator.IsValid(strongKey, null));
        Assert.False(BankApiKeyValidator.IsValid("weak-key", "weak-key"));
    }
}
