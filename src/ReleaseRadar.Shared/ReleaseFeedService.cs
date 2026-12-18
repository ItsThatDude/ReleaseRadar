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

        var events = await repository.GetEventsAsync(watchId, ClampTake(take), ClampSkip(skip), stoppingToken);

        return await ToViewsAsync(repository, watchId, events, stoppingToken);
    }

    /// The same versions, with what a page needs to say where it is in the feed: the caller's <c>take</c>
    /// and <c>skip</c> come back as the ones actually used, and <see cref="Page.Total"/> is the size of the
    /// whole feed, which is what tells a reader - or an API client - whether to ask again.
    public async Task<Page<ReleaseEventView>> GetRecentPageAsync(
        Guid? watchId,
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        var pageTake = ClampTake(take);

        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var total = await repository.CountEventsAsync(watchId, stoppingToken);
        var pageSkip = PageSkip(ClampSkip(skip), total);
        var events = await repository.GetEventsAsync(watchId, pageTake, pageSkip, stoppingToken);

        return new Page<ReleaseEventView>(await ToViewsAsync(repository, watchId, events, stoppingToken), pageTake, pageSkip, total);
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
        return (await GetLatestPerWatchViewsAsync(stoppingToken)).Take(ClampTake(take)).ToList();
    }

    /// That summary table, paged. The take and the skip cannot be handed to the store here: that would
    /// skip recorded versions rather than the rows this answer has, so every recorded version is read,
    /// grouped into one row per watch, and only then cut into pages. The unique index on
    /// <c>(SourceId, Version)</c> keeps what is read to one row per version per watch.
    public async Task<Page<ReleaseEventView>> GetLatestPerWatchPageAsync(
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        var rows = await GetLatestPerWatchViewsAsync(stoppingToken);
        var pageTake = ClampTake(take);
        var pageSkip = PageSkip(ClampSkip(skip), rows.Count);

        return new Page<ReleaseEventView>(rows.Skip(pageSkip).Take(pageTake).ToList(), pageTake, pageSkip, rows.Count);
    }

    private async Task<List<ReleaseEventView>> GetLatestPerWatchViewsAsync(CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var events = await repository.GetEventsAsync(null, 0, 0, stoppingToken);
        var names = await WatchNamesAsync(repository, null, stoppingToken);

        return events
            .GroupBy(ev => ev.SourceId)
            // The store answers newest detection first, so the first row of a watch's group is the
            // version to show for it, and no version string is ever sorted.
            .Select(group => ToView(group.First(), names))
            .OrderByDescending(view => view.DetectedAt)
            .ToList();
    }

    private static async Task<List<ReleaseEventView>> ToViewsAsync(
        IReleaseWatchRepository repository,
        Guid? watchId,
        List<Release> events,
        CancellationToken stoppingToken)
    {
        if (events.Count == 0)
        {
            return new List<ReleaseEventView>();
        }

        // The watch name is joined in here so that neither the UI nor the API ever carries an entity.
        var names = await WatchNamesAsync(repository, watchId, stoppingToken);

        return events.Select(ev => ToView(ev, names)).ToList();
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

    private static int ClampSkip(int? skip)
    {
        return Math.Max(skip ?? 0, 0);
    }

    // Where a page starts, kept inside the feed it was asked for. A skip past the end of a feed that has
    // shrunk since someone linked to its last page - a watch deleted, versions recorded for it discarded -
    // comes back as the last row that exists rather than as a page holding none, and the page answers with
    // the skip it actually used, so a reader walking the feed one page after another never lands on a blank
    // page. A skip that is inside the feed is never moved: it would cut rows out of a feed that has them.
    private static int PageSkip(int skip, int total)
    {
        return Math.Clamp(skip, 0, Math.Max(total - 1, 0));
    }
}
