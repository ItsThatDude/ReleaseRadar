using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Shared;

namespace ReleaseRadar.InventorySources.Worker;

public class InventoryWatchWorker : BackgroundService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IEnumerable<IInventorySource> _inventorySources;
    private readonly ILogger<InventoryWatchWorker> _logger;

    public InventoryWatchWorker(
        IServiceScopeFactory serviceScopeFactory,
        IEnumerable<IInventorySource> inventorySources,
        ILogger<InventoryWatchWorker> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _inventorySources = inventorySources;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        foreach(var source in _inventorySources)
        {
            _logger.LogInformation("Found inventory source {source}", source);
        }

        _logger.LogInformation("Starting Inventory Watcher...");

        while (!stoppingToken.IsCancellationRequested)
        {
            using IServiceScope scope = _serviceScopeFactory.CreateScope();

            IReleaseWatchRepository _repository = scope.ServiceProvider.GetRequiredService<ReleaseRadar.Shared.InMemoryReleaseWatchConfigurationRepository>();

            var watches = await _repository.GetAllAsync(stoppingToken);

            foreach(var watch in watches)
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
                    _logger.LogWarning("No inventory source found for type {Type}", watch.Type);
                }
            }

            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }
}