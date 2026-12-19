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

    // The versions whose published date the scan that found them did not wait for. A watch that asks for its
    // dates is reported with none - `PublishedAt` null, no date invented for it - and every version it reports
    // comes here, so the asking happens afterwards, in the background, a batch of requests at a time, writing
    // each date onto the row the scan saved (see `VersionDatingQueue` and `OciReleaseSource.DateVersionsAsync`).
    // A watch that says its dates are not wanted never enters this queue: its source answered the moment it saw
    // the version, and there is nothing owed.
    private readonly VersionDatingQueue _undated = new();

    // Whether the queue is being worked through. Scans are serialised and a pass is not, so this is the one
    // thing here that would otherwise have two passes asking one registry about the same versions at once.
    private bool _dating = false;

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

            // The versions this scan reported without a date, gathered as it goes and queued once the scan is
            // through with them - the queue is the scan service's own, worked through after the scan rather than
            // inside it (see `VersionDatingQueue`).
            var undated = new List<UndatedVersion>();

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
                var dating = DatesVersions(watch, releaseSource);

                foreach (var ev in events)
                {
                    if (await repository.IsNewAsync(watch.Id, ev.Version, stoppingToken))
                    {
                        _logger.LogInformation("New version detected: {Version} ({Watch})", ev.Version, watch.Name);

                        await repository.SaveEventAsync(watch.Id, ev, stoppingToken);
                        result.NewEntries++;

                        if (dating)
                        {
                            // A watch that asks for its dates is reported without any, so every version this scan
                            // saved is owed one: the queue is what populates `PublishedAt` afterwards, in the
                            // background, a batch of requests at a time. A watch that says its dates are not wanted
                            // never gets here - the source already answered it with the moment of the scan, and
                            // there is nothing owed (see `VersionDatingQueue` and `OciReleaseSource.CheckAsync`).
                            undated.Add(new UndatedVersion(WatchId: watch.Id, Version: ev.Version));
                        }
                    }
                }
            }

            _undated.Enqueue(undated);

            // Fired rather than awaited: the versions have already been reported and saved, and paying the
            // requests their dates cost inside the scan that found them is the thing the queue exists to move.
            // A "scan now" answers as soon as the versions are known, and the dates arrive afterwards. The
            // task is discarded, not watched: nothing outlives it but the source's own quota, and a pass that
            // faults has already logged it (see `DateUndatedVersionsAsync`).
            _ = DateUndatedVersionsAsync(CancellationToken.None);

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

    // The queue, worked through: the versions a scan reported and did not date, dated a batch at a time and
    // written back onto the rows the scan saved. It runs beside the scans rather than inside them, which is what
    // keeps the initial collection fast, and only one pass runs at a time - a scan that arrives while a pass
    // is working simply adds what it queued to that pass's backlog rather than starting a second one against
    // the same registry (see `_dating`).
    //
    // The token a caller passes is used here, and the detached call above passes none: the scan that queued
    // these versions is not what outlives them, since a "scan now" request ends while the dates it queued are
    // still worth having. What bounds a pass is the queue's own size and the source's quota (see
    // `OciReleaseSource`).
    public async Task DateUndatedVersionsAsync(CancellationToken token)
    {
        if (_dating)
        {
            return;
        }

        _dating = true;

        try
        {
            await DateQueuedVersionsAsync(token);
        }
        finally
        {
            _dating = false;
        }
    }

    private async Task DateQueuedVersionsAsync(CancellationToken token)
    {
        // Works the queue until it is empty or a batch answers nothing. A batch that answers nothing is a
        // registry that said it is full - or refused every read it was asked about - and the versions it holds
        // go back to the queue for the next scan, where the source's own doubling wait decides how often to
        // ask again. That is the whole of the backoff as it belongs to the queue: leave the versions waiting,
        // and cost the registry nothing while they wait.
        while (true)
        {
            token.ThrowIfCancellationRequested();

            var batch = _undated.Take();
            if (batch.Count == 0)
            {
                break;
            }

            var answered = 0;

            foreach (List<UndatedVersion> versions in GroupedByWatch(batch))
            {
                answered += await DateVersionsOfAsync(versions, token);
            }

            if (answered == 0)
            {
                // Nothing this batch answered, and nothing it gave up on: a registry that said it is full - or
                // refused every read it was asked about - with the batch's versions back in the queue by way of
                // `Requeue`, and the source's own doubling wait deciding how often to ask again. Ending the pass
                // is what leaves the wait to the queue rather than to a thread.
                break;
            }
        }
    }

    // A batch drawn from the queue spans the watches one scan went through, and a version is dated through the
    // watch that found it, so a batch is worked one watch at a time: one scope, one source, one token for the
    // registry the images of that watch all live under.
    private static List<List<UndatedVersion>> GroupedByWatch(List<UndatedVersion> batch)
    {
        return [.. batch.GroupBy(version => version.WatchId).Select(group => group.ToList())];
    }

    private async Task<int> DateVersionsOfAsync(List<UndatedVersion> versions, CancellationToken token)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        // The watch is read again from the store rather than remembered from the scan that queued its versions:
        // it may since have been deleted, edited into another image, or told to stop dating its versions, and
        // the store is where all three are visible. A watch that has gone takes its queued versions with it,
        // as it takes the versions recorded for it.
        var watch = await repository.GetAsync(versions[0].WatchId, token);
        if (watch is null)
        {
            _undated.Forget(versions);
            return versions.Count;
        }

        var source = _releaseSources.FirstOrDefault(s => s.Type == watch.Type);
        var dater = source is IVersionDater found ? found : null;
        if (dater is null || !dater.DatesVersions(watch))
        {
            _undated.Forget(versions);
            return versions.Count;
        }

        var answered = new Dictionary<string, DateTimeOffset?>();

        try
        {
            answered = await dater.DateVersionsAsync(watch, [.. versions.Select(version => version.Version)], token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A dating pass that cannot ask at all is the same as one the registry refused: the versions go
            // back to the queue, and the next scan asks again.
            _logger.LogWarning("Version dating failed: watch {Watch}, type {Type}, {Message}", watch.Name, watch.Type, ex.Message);
        }

        var settled = 0;
        var waiting = new List<UndatedVersion>();

        foreach (var version in versions)
        {
            if (!answered.TryGetValue(version.Version, out var created))
            {
                // Never reached, or a read the registry refused: asked about again, which is what `Requeue`
                // counts, and `MaxAttempts` ends.
                waiting.Add(version);
                continue;
            }

            settled++;

            if (created is null)
            {
                // Looked, and this image's builder wrote no date anywhere a source can read one: settled, and
                // not asked about again. The version keeps no published date, which is what the scan reported it
                // with and what a reader is shown - a blank where a build that pinned no clock left a gap.
                continue;
            }

            // The date arrives after the version was reported, so it is written onto the row the scan saved.
            // Only `PublishedAt` moves: `DetectedAt` stays the moment the watch first saw the version, which is
            // what every feed sorts by, so backfilling a date cannot make an old version look new again.
            await repository.UpdateEventAsync(
                version.WatchId,
                new Release
                {
                    SourceId = version.WatchId,
                    Version = version.Version,
                    PublishedAt = created.Value,
                },
                token);
        }

        _undated.Requeue(waiting);

        return settled;
    }

    // Whether the versions of this watch are worth the requests a published date costs: the source has to be
    // one that can date a version at all - a `github` release arrives with the date of the release it was read
    // from, at no extra cost - and this watch has to be asking for its dates (see `IVersionDater`).
    private static bool DatesVersions(ReleaseWatchConfiguration watch, IReleaseSource source)
    {
        return source is IVersionDater dater && dater.DatesVersions(watch);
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

