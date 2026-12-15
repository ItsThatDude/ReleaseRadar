using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared;

public class ReleaseFeedService
{
    private const int DefaultTake = 50;
    private const int MaxTake = 500;

    private readonly IServiceScopeFactory _serviceScopeFactory;

    // The repository (and its Entity Framework context) is scoped, so each read opens its own.
    public ReleaseFeedService(IServiceScopeFactory serviceScopeFactory)
    {
        _serviceScopeFactory = serviceScopeFactory;
    }

    public async Task<List<ReleaseEventView>> GetRecentAsync(
        Guid? watchId,
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var events = await repository.GetEventsAsync(watchId, ClampTake(take), Math.Max(skip ?? 0, 0), stoppingToken);

        if (events.Count == 0)
        {
            return new List<ReleaseEventView>();
        }

        var names = await WatchNamesAsync(repository, watchId, stoppingToken);

        return events.Select(ev => ToView(ev, names)).ToList();
    }

    public async Task<ReleaseEventView?> GetLatestAsync(Guid watchId, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var latest = (await repository.GetEventsAsync(watchId, 1, 0, stoppingToken)).FirstOrDefault();
        if (latest == null)
        {
            return null;
        }

        var watch = await repository.GetAsync(watchId, stoppingToken);

        return ToView(latest, new Dictionary<Guid, string> { [watchId] = watch?.Name ?? watchId.ToString("N") });
    }

    /// One row per watch: the newest version that watch has seen. Used by the summary table.
    public async Task<List<ReleaseEventView>> GetLatestPerWatchAsync(int? take, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var events = await repository.GetEventsAsync(null, ClampTake(take), 0, stoppingToken);
        var names = await WatchNamesAsync(repository, null, stoppingToken);

        return events
            .GroupBy(ev => ev.SourceId)
            .Select(group => ToView(group.First(), names))
            .OrderByDescending(view => view.DetectedAt)
            .ToList();
    }

    private static ReleaseEventView ToView(Release ev, Dictionary<Guid, string> names)
    {
        return new ReleaseEventView(
            EventId: ev.Id,
            WatchId: ev.SourceId,
            WatchName: names.GetValueOrDefault(ev.SourceId, ev.SourceId.ToString("N")),
            Version: ev.Version,
            Url: ev.Url,
            PublishedAt: ev.PublishedAt,
            DetectedAt: ev.DetectedAt);
    }

    private static async Task<Dictionary<Guid, string>> WatchNamesAsync(
        IReleaseWatchRepository repository,
        Guid? watchId,
        CancellationToken stoppingToken)
    {
        if (watchId.HasValue)
        {
            var watch = await repository.GetAsync(watchId.Value, stoppingToken);

            return watch is null
                ? new Dictionary<Guid, string>()
                : new Dictionary<Guid, string> { [watch.Id] = watch.Name };
        }

        var watches = await repository.GetAllAsync(stoppingToken);

        return watches.ToDictionary(w => w.Id, w => w.Name);
    }

    private static int ClampTake(int? take)
    {
        if (take is null || take <= 0)
        {
            return DefaultTake;
        }

        return Math.Min(take.Value, MaxTake);
    }
}
