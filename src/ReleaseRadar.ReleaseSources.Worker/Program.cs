using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.ReleaseSources.Worker;
using ReleaseRadar.ReleaseSources.Worker.Services;
using ReleaseRadar.Shared;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        // The standalone worker keeps its watch list in memory and seeds it from the
        // web app's API; the web app itself uses the Entity Framework repositories.
        var repository = new InMemoryReleaseWatchConfigurationRepository([]);

        builder.Services.AddSingleton<InMemoryReleaseWatchConfigurationRepository>(repository);
        builder.Services.AddSingleton<IReleaseWatchRepository>(
            services => services.GetRequiredService<InMemoryReleaseWatchConfigurationRepository>());

        // The typed overload registers the consuming service itself and injects the
        // configured client into it, so no separate AddSingleton is needed here.
        builder.Services.AddHttpClient<IReleaseConfigurationService, ReleaseConfigurationService>(client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["ReleaseRadar:WebApiUrl"] ?? "http://localhost:5216/");
        });

        builder.Services.AddReleaseSources();

        builder.Services.AddSingleton<ReleaseScanService>();
        builder.Services.AddHostedService<ReleaseWatchWorker>();

        var host = builder.Build();

        await SeedWatchesAsync(host.Services, repository);

        await host.RunAsync();
    }

    // The standalone worker has no database of its own, so it pulls the watch list
    // from the web app's API before the first scan.
    private static async Task SeedWatchesAsync(
        IServiceProvider services,
        InMemoryReleaseWatchConfigurationRepository repository)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(Program));
        var webApiUrl = services.GetRequiredService<IConfiguration>().GetValue<string>("ReleaseRadar:WebApiUrl");

        if (string.IsNullOrEmpty(webApiUrl))
        {
            logger.LogInformation("No ReleaseRadar:WebApiUrl configured, starting without watches");
            return;
        }

        var configurationService = services.GetRequiredService<IReleaseConfigurationService>();

        var watches = await configurationService.GetConfigurationsAsync(CancellationToken.None);

        foreach (var watch in watches)
        {
            await repository.CreateAsync(watch, CancellationToken.None);
        }

        logger.LogInformation("Loaded {Count} release watches from {WebApiUrl}", watches.Count(), webApiUrl);
    }
}
