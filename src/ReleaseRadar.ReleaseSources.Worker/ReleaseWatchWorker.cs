using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Watch;
using ReleaseRadar.Core.Sources;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Shared;

namespace ReleaseRadar.ReleaseSources.Worker;

public class ReleaseWatchWorker : BackgroundService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IEnumerable<IReleaseSource> _releaseSources;
    private readonly ILogger<ReleaseWatchWorker> _logger;

    public ReleaseWatchWorker(
        IServiceScopeFactory serviceScopeFactory,
        IEnumerable<IReleaseSource> releaseSources,
        ILogger<ReleaseWatchWorker> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _releaseSources = releaseSources;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        foreach(var source in _releaseSources)
        {
            _logger.LogInformation("Found release source {source}", source);
        }

        _logger.LogInformation("Starting Release Watcher...");

        while (!stoppingToken.IsCancellationRequested)
        {
            using IServiceScope scope = _serviceScopeFactory.CreateScope();

            IReleaseWatchRepository _repository = scope.ServiceProvider.GetRequiredService<ReleaseRadar.Shared.InMemoryReleaseWatchConfigurationRepository>();

            var watches = await _repository.GetAllAsync(stoppingToken);

            foreach(var watch in watches)
            {
                // Check release sources for new releases
                var releaseSource = _releaseSources.FirstOrDefault(s => s.Type == watch.Type);
                if (releaseSource != null)
                {
                    _logger.LogInformation("Checking {watch} for source {source}", watch.Name, releaseSource);

                    var events = await releaseSource.CheckAsync(watch, stoppingToken);

                    foreach (var ev in events)
                    {
                        if(await _repository.IsNewAsync(watch.Id, ev.Version, stoppingToken))
                        {
                            _logger.LogInformation("New version detected: {Version}", ev.Version);

                            await _repository.SaveEventAsync(watch.Id, ev, stoppingToken);
                        }
                    }
                }
                else
                {
                    _logger.LogWarning("No release source found for type {Type}", watch.Type);
                }
            }

            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }
}