using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Shared;

namespace ReleaseRadar.InventorySources.Worker.Services;

/// Records the images and versions currently observed by each inventory watch. A watch that asks
/// for it (its createReleaseWatches parameter) also gets an oci release watch per image it observes, linked
/// back to the inventory watch that made it, so a scan whose cluster stopped running an image can remove
/// that watch again - unless the watch asks for keepReleaseWatches.
/// Shared by <see cref="ReleaseRadar.InventorySources.Worker.InventoryWatchWorker"/> and the
/// web app's "scan now" endpoint.
public class InventoryScanService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IEnumerable<IInventorySource> _inventorySources;
    private readonly ILogger<InventoryScanService> _logger;

    // Serialises scans so the periodic loop and a manual scan cannot race each other.
    private readonly SemaphoreSlim _scanLock = new(1, 1);

    // A standalone inventory worker has nowhere to keep a release watch, and it scans on its interval,
    // so the reason is said once per watch instead of once per cycle. Only touched while the lock above
    // is held, which every scan path goes through.
    private readonly HashSet<string> _askedWithoutAnywhereToStore = [];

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

            // Creating a release watch needs somewhere to keep it. The web app has a release watch
            // repository; a standalone inventory worker has nowhere, and there the option this depends on
            // has no effect beyond a warning.
            var releaseWatches = scope.ServiceProvider.GetService<IReleaseWatchRepository>();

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

                // A cluster this application could not reach says nothing about what it runs, so this
                // watch neither gets a watch for an image it did not see nor loses one it used to see.
                if (versions == null)
                {
                    continue;
                }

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

                await ReconcileReleaseWatchesFor(watch, versions, releaseWatches, result, stoppingToken);
            }

            _logger.LogInformation(
                "Inventory scan finished: {NewEntries} new entries across {Watches} watches, " +
                "{CreatedWatches} release watches created, {RemovedWatches} removed",
                result.NewEntries,
                result.Watches,
                result.CreatedWatches,
                result.RemovedWatches);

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

    // What this watch observes right now, or null when the source could not answer: the difference matters
    // to the release watches this watch owns, because an unreachable cluster is not an empty one.
    private async Task<List<InventoryVersion>?> GetInventoryAsync(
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

            return null;
        }
    }

    // A watch that asks for it gets an oci release watch per image it observes, which the release
    // loop picks up on its next cycle: the tag the cluster runs stops being the only thing known
    // about that image. The watches it made are linked back to it, so an image this watch no
    // longer observes takes the watch made for it along - unless the watch asked for
    // keepReleaseWatches. Which images need a watch, and which watches are left over, is
    // OciReleaseWatches' business, so a scan of a cluster that has run before adds nothing.
    private async Task ReconcileReleaseWatchesFor(
        InventoryWatchConfiguration watch,
        List<InventoryVersion> observed,
        IReleaseWatchRepository? releaseWatches,
        ScanSummary result,
        CancellationToken stoppingToken)
    {
        if (!OciReleaseWatches.CreatesRequested(watch))
        {
            return;
        }

        if (releaseWatches == null)
        {
            if (_askedWithoutAnywhereToStore.Add(watch.Name))
            {
                _logger.LogWarning(
                    "Inventory watch {Watch} asks for release watches, but no release watch repository is registered, " +
                    "so this watch cannot get them or lose them",
                    watch.Name);
            }

            return;
        }

        var existing = await releaseWatches.GetAllAsync(stoppingToken);

        foreach (var created in OciReleaseWatches.NotYetWatched(watch, observed, existing))
        {
            await releaseWatches.CreateAsync(created, stoppingToken);
            result.CreatedWatches++;

            _logger.LogInformation(
                "Release watch created for the observed image {Image} ({Registry}/{Repository})",
                created.Name,
                created.Parameters[OciReleaseParameters.RegistryKey],
                created.Parameters[OciReleaseParameters.ImageKey]);
        }

        // Removing a watch also discards the versions recorded for it, the same way deleting one from
        // the UI or the API does.
        foreach (var leftover in OciReleaseWatches.NoLongerObserved(watch, observed, existing))
        {
            await releaseWatches.DeleteEventsAsync(leftover.Id, stoppingToken);
            await releaseWatches.DeleteAsync(leftover, stoppingToken);
            result.RemovedWatches++;

            _logger.LogInformation(
                "Release watch for {Image} removed: {Watch} no longer observes it",
                leftover.Name,
                watch.Name);
        }
    }
}

