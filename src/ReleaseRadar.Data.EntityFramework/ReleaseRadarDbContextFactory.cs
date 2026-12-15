using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace ReleaseRadar.Data.EntityFramework;

public class ReleaseRadarDbContextFactory : IDesignTimeDbContextFactory<ReleaseRadarDbContext>
{   
    public ReleaseRadarDbContext CreateDbContext(string[] args)
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development";

        // Build configuration from the startup project directory
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        // Retrieve the connection string
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        // Configure DbContextOptions (swap UseSqlServer for UseNpgsql, UseSqlite, etc.)
        var optionsBuilder = new DbContextOptionsBuilder<ReleaseRadarDbContext>();
        optionsBuilder.UseNpgsql(connectionString);

        return new ReleaseRadarDbContext(optionsBuilder.Options);
    }
}