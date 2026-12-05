using System.Text;
using System.Text.RegularExpressions;
using Bank.API.Application.Models;
using Bank.API.Application.Services;

namespace Bank.API.Security;

public static partial class BankCardFormValidator
{
    public static BankCardFormData Validate(BankCardFormSubmission submission, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(submission);

        var pan = NormalizePan(submission.Pan);
        if (pan.Length is < 12 or > 19 || pan.Any(character => !char.IsAsciiDigit(character)) || !PassesLuhn(pan))
        {
            throw new BankCardFormValidationException("Broj kartice nije ispravan.");
        }

        var expiryMatch = ExpiryPattern().Match(submission.Expiry ?? string.Empty);
        if (!expiryMatch.Success)
        {
            throw new BankCardFormValidationException("Rok važenja mora biti u formatu MM/YY.");
        }

        var month = int.Parse(expiryMatch.Groups[1].Value);
        var year = 2000 + int.Parse(expiryMatch.Groups[2].Value);
        var now = nowUtc.ToUniversalTime();
        if (year < now.Year || (year == now.Year && month < now.Month))
        {
            throw new BankCardFormValidationException("Kartica je istekla.");
        }

        if (string.IsNullOrWhiteSpace(submission.SecurityCode) ||
            !SecurityCodePattern().IsMatch(submission.SecurityCode))
        {
            throw new BankCardFormValidationException("Sigurnosni kod mora sadržati tri cifre.");
        }

        var normalizedName = NormalizeName(submission.CardHolderName);
        if (normalizedName.Length is < 2 or > 80 ||
            !normalizedName.Any(char.IsLetter) ||
            normalizedName.Any(character =>
                !(char.IsLetter(character) || character is ' ' or '-' or '\'' or '.')))
        {
            throw new BankCardFormValidationException("Ime vlasnika kartice nije ispravnog formata.");
        }

        return new BankCardFormData(pan, submission.SecurityCode, normalizedName, month, year);
    }

    public static bool PassesLuhn(string digits)
    {
        if (string.IsNullOrEmpty(digits) || digits.Any(character => !char.IsAsciiDigit(character)))
        {
            return false;
        }

        var sum = 0;
        var doubleDigit = false;
        for (var index = digits.Length - 1; index >= 0; index--)
        {
            var digit = digits[index] - '0';
            if (doubleDigit)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            doubleDigit = !doubleDigit;
        }

        return sum % 10 == 0;
    }

    public static string NormalizePan(string pan) =>
        new((pan ?? string.Empty).Where(character => character is not (' ' or '-')).ToArray());

    public static string NormalizeName(string? name)
    {
        var normalized = (name ?? string.Empty).Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        return WhitespacePattern().Replace(normalized, " ");
    }

    [GeneratedRegex("^(0[1-9]|1[0-2])/([0-9]{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex ExpiryPattern();

    [GeneratedRegex("^[0-9]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex SecurityCodePattern();

    [GeneratedRegex("\\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespacePattern();
}
