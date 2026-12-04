using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace PSP.API.Infrastructure.Persistence;

public sealed class PspDbContextFactory : IDesignTimeDbContextFactory<PspDbContext>
{
    public PspDbContext CreateDbContext(string[] args)
    {
        var currentDirectory = Directory.GetCurrentDirectory();
        var configurationDirectory = File.Exists(Path.Combine(currentDirectory, "appsettings.json"))
            ? currentDirectory
            : Path.Combine(currentDirectory, "SEP", "PSP.API");

        var configuration = new ConfigurationBuilder()
            .SetBasePath(configurationDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("PspDatabase")
            ?? throw new InvalidOperationException("PspDatabase connection string nije konfigurisan.");

        var options = new DbContextOptionsBuilder<PspDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new PspDbContext(options);
    }
}
