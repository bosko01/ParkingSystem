using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace Parking.API.Infrastructure.Persistence;

public sealed class ParkingDbContextFactory : IDesignTimeDbContextFactory<ParkingDbContext>
{
    public ParkingDbContext CreateDbContext(string[] args)
    {
        var currentDirectory = Directory.GetCurrentDirectory();
        var configurationDirectory = File.Exists(Path.Combine(currentDirectory, "appsettings.json"))
            ? currentDirectory
            : Path.Combine(currentDirectory, "SEP", "Parking.API");

        var configuration = new ConfigurationBuilder()
            .SetBasePath(configurationDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("ParkingDatabase")
            ?? throw new InvalidOperationException(
                "ParkingDatabase connection string nije konfigurisan.");

        var options = new DbContextOptionsBuilder<ParkingDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new ParkingDbContext(options);
    }
}
