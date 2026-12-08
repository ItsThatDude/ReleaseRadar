using System.Diagnostics;
using ReleaseRadar.Core.Sources;

namespace ReleaseRadar.Worker;
 
public class WatchWorker : BackgroundService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IEnumerable<IWatchSource> _watchSources;
    private readonly IEnumerable<IInventorySource> _inventorySources;
    private readonly ILogger<WatchWorker> _logger;

    public WatchWorker(
        IServiceScopeFactory serviceScopeFactory,
        IEnumerable<IWatchSource> watchSources,
        IEnumerable<IInventorySource> inventorySources,
        ILogger<WatchWorker> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _watchSources = watchSources;
        _inventorySources = inventorySources;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        foreach(var source in _watchSources)
        {
            _logger.LogInformation("Found release source {source}", source);
        }

        foreach(var source in _inventorySources)
        {
            _logger.LogInformation("Found inventory source {source}", source);
        }

        _logger.LogInformation("Starting Release Watcher...");

        while (!stoppingToken.IsCancellationRequested)
        {
            using IServiceScope scope = _serviceScopeFactory.CreateScope();

            IWatchRepository _repository = scope.ServiceProvider.GetRequiredService<IWatchRepository>();

            var watches = await _repository.GetAllAsync(stoppingToken);

            foreach(var watch in watches)
            {
                // Check watch sources for new releases
                var watchSource = _watchSources.FirstOrDefault(s => s.Type == watch.Type);
                if (watchSource != null)
                {
                    _logger.LogInformation("Checking {watch} for source {source}", watch.Name, watchSource);

                    var events = await watchSource.CheckAsync(watch, stoppingToken);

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
                    // Check inventory sources for current inventory
                    var inventorySource = _inventorySources.FirstOrDefault(s => s.Type == watch.Type);
                    if (inventorySource != null)
                    {
                        _logger.LogInformation("Checking inventory for {watch} using source {source}", watch.Name, inventorySource);

                        var events = await inventorySource.GetInventoryAsync(watch, stoppingToken);

                        foreach (var ev in events)
                        {
                            // For inventory, we don't want to mark as "new" since inventory items are always current
                            // Instead, we'll store them as inventory events for reporting purposes
                            _logger.LogInformation("Inventory item found: {Version}", ev.Version);
                            
                            // We might want to save these for display in the UI
                            // This could be implemented differently based on requirements
                        }
                    }
                    else
                    {
                        _logger.LogWarning("No source found for type {Type}", watch.Type);
                    }
                }
            }

            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }
}
