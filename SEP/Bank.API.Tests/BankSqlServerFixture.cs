using Bank.API.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bank.API.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BankSqlServerCollection : ICollectionFixture<BankSqlServerFixture>
{
    public const string Name = "Bank SQL Server integration tests";
}

public sealed class BankSqlServerFactAttribute : FactAttribute
{
    public const string ConnectionStringVariable = "SEP_BANK_TEST_CONNECTION_STRING";

    public BankSqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
        {
            Skip = $"Set {ConnectionStringVariable} to the isolated localhost\\SQLEXPRESS SEP_Bank_Test database.";
        }
    }
}

public sealed class BankSqlServerTheoryAttribute : TheoryAttribute
{
    public BankSqlServerTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(
                BankSqlServerFactAttribute.ConnectionStringVariable)))
        {
            Skip = $"Set {BankSqlServerFactAttribute.ConnectionStringVariable} to the isolated localhost\\SQLEXPRESS SEP_Bank_Test database.";
        }
    }
}

public sealed class BankSqlServerFixture : IAsyncLifetime
{
    private string? _connectionString;

    public async Task InitializeAsync()
    {
        var configuredConnectionString =
            Environment.GetEnvironmentVariable(BankSqlServerFactAttribute.ConnectionStringVariable);

        if (string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            return;
        }

        var connection = new SqlConnectionStringBuilder(configuredConnectionString);
        if (!string.Equals(connection.DataSource, @"localhost\SQLEXPRESS", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(connection.InitialCatalog, "SEP_Bank_Test", StringComparison.OrdinalIgnoreCase) ||
            !connection.IntegratedSecurity ||
            !string.IsNullOrEmpty(connection.UserID) ||
            !string.IsNullOrEmpty(connection.Password))
        {
            throw new InvalidOperationException(
                $"{BankSqlServerFactAttribute.ConnectionStringVariable} mora koristiti isključivo " +
                "localhost\\SQLEXPRESS, bazu SEP_Bank_Test i Windows Integrated Security.");
        }

        _connectionString = configuredConnectionString;

        await using var dbContext = CreateDbContext();
        await dbContext.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public BankDbContext CreateDbContext(params IInterceptor[] interceptors)
    {
        if (_connectionString is null)
        {
            throw new InvalidOperationException(
                "SQL integraciona baza nije konfigurisana za ovu test sesiju.");
        }

        var optionsBuilder = new DbContextOptionsBuilder<BankDbContext>()
            .UseSqlServer(_connectionString, sqlServer => sqlServer.MaxBatchSize(1));

        if (interceptors.Length > 0)
        {
            optionsBuilder.AddInterceptors(interceptors);
        }

        return new BankDbContext(optionsBuilder.Options);
    }
}
