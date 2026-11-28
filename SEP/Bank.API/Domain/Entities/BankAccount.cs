namespace Bank.API.Domain.Entities;

public sealed class BankAccount
{
    private byte[] _rowVersion = [];

    private BankAccount()
    {
    }

    private BankAccount(Guid id, long availableBalanceMinor, string currency)
    {
        Id = id;
        AvailableBalanceMinor = availableBalanceMinor;
        ReservedBalanceMinor = 0;
        Currency = currency;
    }

    public Guid Id { get; private set; }
    public long AvailableBalanceMinor { get; private set; }
    public long ReservedBalanceMinor { get; private set; }
    public string Currency { get; private set; } = string.Empty;

    /// <summary>
    /// SQL Server generates this value. The domain model never creates or increments it.
    /// </summary>
    public byte[] RowVersion
    {
        get => (byte[])_rowVersion.Clone();
        private set => _rowVersion = value is null ? [] : (byte[])value.Clone();
    }

    public static BankAccount Create(
        Guid id,
        long initialAvailableBalanceMinor,
        string currency)
    {
        EnsureGuid(id, nameof(id));

        if (initialAvailableBalanceMinor < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(initialAvailableBalanceMinor), "Početno raspoloživo stanje ne može biti negativno.");
        }

        ValidateCurrency(currency);
        return new BankAccount(id, initialAvailableBalanceMinor, currency);
    }

    public bool HasAvailableFunds(long amountMinor)
    {
        EnsurePositiveAmount(amountMinor);
        return AvailableBalanceMinor >= amountMinor;
    }

    public void ReserveFunds(long amountMinor)
    {
        EnsurePositiveAmount(amountMinor);

        if (AvailableBalanceMinor < amountMinor)
        {
            throw new InvalidOperationException("Na računu nema dovoljno raspoloživih sredstava.");
        }

        var newReservedBalance = checked(ReservedBalanceMinor + amountMinor);
        AvailableBalanceMinor -= amountMinor;
        ReservedBalanceMinor = newReservedBalance;
    }

    private static void EnsureGuid(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Identifikator ne sme biti prazan.", parameterName);
        }
    }

    private static void EnsurePositiveAmount(long amountMinor)
    {
        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amountMinor), "Iznos mora biti veći od nule.");
        }
    }

    private static void ValidateCurrency(string currency)
    {
        if (string.IsNullOrWhiteSpace(currency) ||
            currency.Length != 3 ||
            currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException(
                "Valuta mora biti ISO oznaka od tri velika slova.", nameof(currency));
        }
    }
}
