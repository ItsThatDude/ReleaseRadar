using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Shared;

namespace ReleaseRadar.ReleaseSources.Worker.Services;

/// Checks every watch for new releases and stores the ones not seen before.
/// Shared by <see cref="ReleaseRadar.ReleaseSources.Worker.ReleaseWatchWorker"/> (the periodic
/// loop) and the web app's "scan now" endpoint.
public class ReleaseScanService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IEnumerable<IReleaseSource> _releaseSources;
    private readonly ILogger<ReleaseScanService> _logger;

    // Serialises scans so the periodic loop and a manual scan cannot race each other.
    private readonly SemaphoreSlim _scanLock = new(1, 1);

    public ReleaseScanService(
        IServiceScopeFactory serviceScopeFactory,
        IEnumerable<IReleaseSource> releaseSources,
        ILogger<ReleaseScanService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _releaseSources = releaseSources;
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

            var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

            var watches = await GetWatchesAsync(repository, watchId, stoppingToken);
            var result = new ScanSummary(watches.Count);

            foreach (var watch in watches)
            {
                var releaseSource = _releaseSources.FirstOrDefault(s => s.Type == watch.Type);
                if (releaseSource == null)
                {
                    _logger.LogWarning("No release source found for type {Type} (watch {Watch})", watch.Type, watch.Name);
                    result.WithoutSource++;
                    continue;
                }

                var events = await CheckAsync(watch, releaseSource, stoppingToken);

                foreach (var ev in events)
                {
                    if (await repository.IsNewAsync(watch.Id, ev.Version, stoppingToken))
                    {
                        _logger.LogInformation("New version detected: {Version} ({Watch})", ev.Version, watch.Name);

                        await repository.SaveEventAsync(watch.Id, ev, stoppingToken);
                        result.NewEntries++;
                    }
                }
            }

            _logger.LogInformation(
                "Release scan finished: {NewEntries} new entries across {Watches} watches",
                result.NewEntries,
                result.Watches);

            return result;
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private async Task<List<ReleaseWatchConfiguration>> GetWatchesAsync(
        IReleaseWatchRepository repository,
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

    private async Task<List<Release>> CheckAsync(
        ReleaseWatchConfiguration watch,
        IReleaseSource releaseSource,
        CancellationToken stoppingToken)
    {
        try
        {
            return (await releaseSource.CheckAsync(watch, stoppingToken)).ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // One unreachable source must not stop the remaining watches.
            _logger.LogWarning("Release source failed: watch {Watch}, type {Type}, {Message}", watch.Name, watch.Type, ex.Message);

            return [];
        }
    }
}

