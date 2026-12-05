using Bank.API.Application.Models;
using Bank.API.Application.Services;
using Bank.API.Security;

namespace Bank.API.Tests;

public sealed class BankCardFormValidatorTests
{
    private static readonly DateTimeOffset CurrentTime =
        new(2030, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Validate_AcceptsValidSyntheticCardDataAndNormalizesValues()
    {
        var result = BankCardFormValidator.Validate(
            new BankCardFormSubmission("4111 1111-1111 1111", "123", " Test User ", "12/99"),
            CurrentTime);

        Assert.Equal("4111111111111111", result.PanDigits);
        Assert.Equal("TEST USER", result.NormalizedCardHolderName);
        Assert.Equal(12, result.ExpiryMonth);
        Assert.Equal(2099, result.ExpiryYear);
        Assert.Equal("123", result.SecurityCode);
    }

    [Fact]
    public void Validate_RejectsInvalidLuhnNumber()
    {
        var exception = Assert.Throws<BankCardFormValidationException>(() =>
            BankCardFormValidator.Validate(
                new BankCardFormSubmission("4111111111111112", "123", "TEST USER", "12/99"),
                CurrentTime));

        Assert.Equal("Broj kartice nije ispravan.", exception.Message);
    }

    [Theory]
    [InlineData("13/30")]
    [InlineData("6/30")]
    [InlineData("06-30")]
    [InlineData("")]
    public void Validate_RejectsMalformedExpiry(string expiry)
    {
        Assert.Throws<BankCardFormValidationException>(() =>
            BankCardFormValidator.Validate(
                new BankCardFormSubmission("4111111111111111", "123", "TEST USER", expiry),
                CurrentTime));
    }

    [Fact]
    public void Validate_RejectsExpiredMonth()
    {
        Assert.Throws<BankCardFormValidationException>(() =>
            BankCardFormValidator.Validate(
                new BankCardFormSubmission("4111111111111111", "123", "TEST USER", "05/30"),
                CurrentTime));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("12a")]
    [InlineData("1234")]
    [InlineData("12345")]
    public void Validate_RejectsMalformedSecurityCode(string securityCode)
    {
        Assert.Throws<BankCardFormValidationException>(() =>
            BankCardFormValidator.Validate(
                new BankCardFormSubmission("4111111111111111", securityCode, "TEST USER", "12/99"),
                CurrentTime));
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("Test User <script>")]
    public void Validate_RejectsInvalidCardholderName(string cardholderName)
    {
        Assert.Throws<BankCardFormValidationException>(() =>
            BankCardFormValidator.Validate(
                new BankCardFormSubmission("4111111111111111", "123", cardholderName, "12/99"),
                CurrentTime));
    }

    [Fact]
    public void DevelopmentSyntheticSecurityCodeVerifier_AcceptsOnlyDevelopmentTestCode()
    {
        Assert.True(new DevelopmentSyntheticSecurityCodeVerifier(true).IsValid("123"));
        Assert.False(new DevelopmentSyntheticSecurityCodeVerifier(true).IsValid("124"));
        Assert.False(new DevelopmentSyntheticSecurityCodeVerifier(false).IsValid("123"));
    }

    [Fact]
    public void BankPaymentSecurityService_DerivesStableTokenWithoutPersistingIt()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new BankPaymentOptions
        {
            CheckoutTokenKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            PanFingerprintKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
        });
        var service = new BankPaymentSecurityService(options);
        var paymentId = Guid.NewGuid();

        var token = service.CreateFormToken(paymentId);

        Assert.Equal(token, service.CreateFormToken(paymentId));
        Assert.NotEqual(token, service.HashFormToken(token));
        Assert.All(token, character => Assert.True(char.IsAsciiLetterOrDigit(character) || character is '-' or '_'));
    }
}
