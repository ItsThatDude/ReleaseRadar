using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Shared;

namespace ReleaseRadar.InventorySources.Worker.Services;

/// Records the images and versions currently observed by each inventory watch.
/// Shared by <see cref="ReleaseRadar.InventorySources.Worker.InventoryWatchWorker"/> and the
/// web app's "scan now" endpoint.
public class InventoryScanService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IEnumerable<IInventorySource> _inventorySources;
    private readonly ILogger<InventoryScanService> _logger;

    // Serialises scans so the periodic loop and a manual scan cannot race each other.
    private readonly SemaphoreSlim _scanLock = new(1, 1);

    public InventoryScanService(
        IServiceScopeFactory serviceScopeFactory,
        IEnumerable<IInventorySource> inventorySources,
        ILogger<InventoryScanService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _inventorySources = inventorySources;
        _logger = logger;
    }

    public async Task<ScanSummary> ScanAllAsync(CancellationToken stoppingToken)
    {
        return await ScanInternalAsync(null, stoppingToken);
    }

    public async Task<ScanSummary> ScanAsync(Guid watchId, CancellationToken stoppingToken)
    {
        return await ScanInternalAsync(watchId, stoppingToken);
    }

    private async Task<ScanSummary> ScanInternalAsync(Guid? watchId, CancellationToken stoppingToken)
    {
        await _scanLock.WaitAsync(stoppingToken);

        try
        {
            // The repository is scoped, so each scan gets its own context and commits on its own.
            using IServiceScope scope = _serviceScopeFactory.CreateScope();

            var repository = scope.ServiceProvider.GetRequiredService<IInventoryWatchRepository>();

            var watches = await GetWatchesAsync(repository, watchId, stoppingToken);
            var result = new ScanSummary(watches.Count);

            foreach (var watch in watches)
            {
                var inventorySource = _inventorySources.FirstOrDefault(s => s.Type == watch.Type);
                if (inventorySource == null)
                {
                    _logger.LogWarning("No inventory source found for type {Type} (watch {Watch})", watch.Type, watch.Name);
                    result.WithoutSource++;
                    continue;
                }

                var versions = await GetInventoryAsync(watch, inventorySource, stoppingToken);

                foreach (var version in versions)
                {
                    if (await repository.IsNewVersionAsync(watch.Id, version, stoppingToken))
                    {
                        _logger.LogInformation(
                            "Inventory item observed: {Name}:{Version} ({Watch})",
                            version.Name,
                            version.Version,
                            watch.Name);

                        await repository.SaveVersionAsync(watch.Id, version, stoppingToken);
                        result.NewEntries++;
                    }
                }
            }

            _logger.LogInformation(
                "Inventory scan finished: {NewEntries} new entries across {Watches} watches",
                result.NewEntries,
                result.Watches);

            return result;
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private async Task<List<InventoryWatchConfiguration>> GetWatchesAsync(
        IInventoryWatchRepository repository,
        Guid? watchId,
        CancellationToken stoppingToken)
    {
        if (!watchId.HasValue)
        {
            return await repository.GetAllAsync(stoppingToken);
        }

        var watch = await repository.GetAsync(watchId.Value, stoppingToken);

        return watch is null ? [] : [watch];
    }

    private async Task<List<InventoryVersion>> GetInventoryAsync(
        InventoryWatchConfiguration watch,
        IInventorySource inventorySource,
        CancellationToken stoppingToken)
    {
        try
        {
            return (await inventorySource.GetInventoryAsync(watch, stoppingToken)).ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // One unreachable cluster must not stop the remaining watches.
            _logger.LogWarning("Inventory source failed: watch {Watch}, type {Type}, {Message}", watch.Name, watch.Type, ex.Message);

            return [];
        }
    }
}

