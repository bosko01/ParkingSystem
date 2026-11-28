using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace Bank.API.Infrastructure.Persistence;

public sealed class BankDbContextFactory : IDesignTimeDbContextFactory<BankDbContext>
{
    public BankDbContext CreateDbContext(string[] args)
    {
        var currentDirectory = Directory.GetCurrentDirectory();
        var configurationDirectory = File.Exists(Path.Combine(currentDirectory, "appsettings.json"))
            ? currentDirectory
            : Path.Combine(currentDirectory, "SEP", "Bank.API");

        var configuration = new ConfigurationBuilder()
            .SetBasePath(configurationDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("BankDatabase")
            ?? throw new InvalidOperationException(
                "BankDatabase connection string nije konfigurisan.");

        var options = new DbContextOptionsBuilder<BankDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new BankDbContext(options);
    }
}
