using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PSP.API.Domain.Entities;
using PSP.API.Infrastructure.Persistence;

namespace PSP.API.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PspSqlServerCollection : ICollectionFixture<PspSqlServerFixture>
{
    public const string Name = "PSP SQL Server integration tests";
}

public sealed class PspSqlServerFactAttribute : FactAttribute
{
    public const string ConnectionStringVariable = "SEP_PSP_TEST_CONNECTION_STRING";

    public PspSqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
        {
            Skip = $"Set {ConnectionStringVariable} to the isolated localhost\\SQLEXPRESS SEP_PSP_Test database.";
        }
    }
}

public sealed class PspSqlServerFixture : IAsyncLifetime
{
    private string? _connectionString;
    public string ConnectionString => _connectionString
        ?? throw new InvalidOperationException("SEP_PSP_Test nije konfigurisana za ovaj test run.");

    public async Task InitializeAsync()
    {
        var configured = Environment.GetEnvironmentVariable(PspSqlServerFactAttribute.ConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(configured))
        {
            return;
        }

        var connection = new SqlConnectionStringBuilder(configured);
        if (!string.Equals(connection.DataSource, @"localhost\SQLEXPRESS", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(connection.InitialCatalog, "SEP_PSP_Test", StringComparison.OrdinalIgnoreCase) ||
            !connection.IntegratedSecurity ||
            !string.IsNullOrEmpty(connection.UserID) ||
            !string.IsNullOrEmpty(connection.Password) ||
            !string.IsNullOrEmpty(connection.AttachDBFilename))
        {
            throw new InvalidOperationException(
                $"{PspSqlServerFactAttribute.ConnectionStringVariable} mora koristiti isključivo " +
                "localhost\\SQLEXPRESS, bazu SEP_PSP_Test i Windows Integrated Security bez SQL kredencijala.");
        }

        _connectionString = configured;
        await using var dbContext = CreateDbContext();
        await dbContext.Database.MigrateAsync();

        if (!await dbContext.Merchants.AnyAsync(item => item.Id == PspTestData.SecondMerchantId))
        {
            dbContext.Merchants.Add(Merchant.Create(PspTestData.SecondMerchantId, "PSP test merchant"));
        }

        if (!await dbContext.Merchants.AnyAsync(item => item.Id == PspTestData.InactiveMerchantId))
        {
            dbContext.Merchants.Add(Merchant.Create(
                PspTestData.InactiveMerchantId, "Inactive test merchant", isActive: false));
        }

        await dbContext.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public PspDbContext CreateDbContext()
    {
        if (_connectionString is null)
        {
            throw new InvalidOperationException("SEP_PSP_Test nije konfigurisana za ovaj test run.");
        }

        var options = new DbContextOptionsBuilder<PspDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new PspDbContext(options);
    }
}

public static class PspTestData
{
    public static readonly Guid SecondMerchantId = Guid.Parse("b2000000-0000-4000-8000-000000000002");
    public static readonly Guid InactiveMerchantId = Guid.Parse("b3000000-0000-4000-8000-000000000003");
    public static readonly Guid UnknownMerchantId = Guid.Parse("b4000000-0000-4000-8000-000000000004");
}
