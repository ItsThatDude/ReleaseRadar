using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.InventorySources.Worker;
using ReleaseRadar.InventorySources.Worker.Services;
using ReleaseRadar.Shared;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        // The standalone worker keeps its watch list in memory and seeds it from the
        // web app's API; the web app itself uses the Entity Framework repositories.
        var repository = new InMemoryInventoryWatchConfigurationRepository([]);

        builder.Services.AddSingleton<InMemoryInventoryWatchConfigurationRepository>(repository);
        builder.Services.AddSingleton<IInventoryWatchRepository>(
            services => services.GetRequiredService<InMemoryInventoryWatchConfigurationRepository>());

        // The typed overload registers the consuming service itself and injects the
        // configured client into it, so no separate AddSingleton is needed here.
        builder.Services.AddHttpClient<IInventoryConfigurationService, InventoryConfigurationService>(client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["ReleaseRadar:WebApiUrl"] ?? "http://localhost:5216/");
        });

        builder.Services.AddInventorySources();

        builder.Services.AddSingleton<InventoryScanService>();
        builder.Services.AddHostedService<InventoryWatchWorker>();

        var host = builder.Build();

        await SeedWatchesAsync(host.Services, repository);

        await host.RunAsync();
    }

    // The standalone worker has no database of its own, so it pulls the watch list
    // from the web app's API before the first scan.
    private static async Task SeedWatchesAsync(
        IServiceProvider services,
        InMemoryInventoryWatchConfigurationRepository repository)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(Program));
        var webApiUrl = services.GetRequiredService<IConfiguration>().GetValue<string>("ReleaseRadar:WebApiUrl");

        if (string.IsNullOrEmpty(webApiUrl))
        {
            logger.LogInformation("No ReleaseRadar:WebApiUrl configured, starting without watches");
            return;
        }

        var configurationService = services.GetRequiredService<IInventoryConfigurationService>();

        var watches = await configurationService.GetConfigurationsAsync(CancellationToken.None);

        foreach (var watch in watches)
        {
            await repository.CreateAsync(watch, CancellationToken.None);
        }

        logger.LogInformation("Loaded {Count} inventory watches from {WebApiUrl}", watches.Count(), webApiUrl);
    }
}
