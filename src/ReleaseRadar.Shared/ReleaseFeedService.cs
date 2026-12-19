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
        FeedFilter filter,
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var events = await repository.GetEventsAsync(
            filter.WatchId,
            filter.SourceType,
            ClampTake(take),
            ClampSkip(skip),
            stoppingToken);

        return await ToViewsAsync(repository, filter, events, stoppingToken);
    }

    /// The same versions, with what a page needs to say where it is in the feed: the caller's <c>take</c>
    /// and <c>skip</c> come back as the ones actually used, and <see cref="Page.Total"/> is the size of the
    /// whole feed, which is what tells a reader - or an API client - whether to ask again. The whole feed
    /// a filter leaves behind it, which is why <see cref="FeedFilter"/> is asked of the store rather than
    /// applied to the rows it answers with.
    public async Task<Page<ReleaseEventView>> GetRecentPageAsync(
        FeedFilter filter,
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        var pageTake = ClampTake(take);

        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var total = await repository.CountEventsAsync(filter.WatchId, filter.SourceType, stoppingToken);
        var pageSkip = PageSkip(ClampSkip(skip), total);
        var events = await repository.GetEventsAsync(
            filter.WatchId,
            filter.SourceType,
            pageTake,
            pageSkip,
            stoppingToken);

        return new Page<ReleaseEventView>(
            await ToViewsAsync(repository, filter, events, stoppingToken),
            pageTake,
            pageSkip,
            total);
    }

    public async Task<ReleaseEventView?> GetLatestAsync(Guid watchId, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var latest = (await repository.GetEventsAsync(watchId, null, 1, 0, stoppingToken)).FirstOrDefault();
        if (latest == null)
        {
            return null;
        }

        var watch = await repository.GetAsync(watchId, stoppingToken);

        return ToView(latest, LabelledBy(watch));
    }

    /// One row per watch: the newest version that watch has seen. Used by the summary table.
    public async Task<List<ReleaseEventView>> GetLatestPerWatchAsync(
        FeedFilter filter,
        int? take,
        CancellationToken stoppingToken)
    {
        return (await GetLatestPerWatchViewsAsync(filter, stoppingToken)).Take(ClampTake(take)).ToList();
    }

    /// That summary table, paged and filtered. The take and the skip cannot be handed to the store here: that
    /// would skip recorded versions rather than the rows this answer has, so every version the filter keeps is
    /// read, grouped into one row per watch, and only then cut into pages. The unique index on
    /// <c>(SourceId, Version)</c> keeps what is read to one row per version per watch, and the filter is what
    /// decides which watches have a row at all - <see cref="Page.Total"/> counts those rows, not the versions
    /// behind them.
    public async Task<Page<ReleaseEventView>> GetLatestPerWatchPageAsync(
        FeedFilter filter,
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        var rows = await GetLatestPerWatchViewsAsync(filter, stoppingToken);
        var pageTake = ClampTake(take);
        var pageSkip = PageSkip(ClampSkip(skip), rows.Count);

        return new Page<ReleaseEventView>(rows.Skip(pageSkip).Take(pageTake).ToList(), pageTake, pageSkip, rows.Count);
    }

    private async Task<List<ReleaseEventView>> GetLatestPerWatchViewsAsync(
        FeedFilter filter,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        // A take of 0: every version this filter keeps, since the rows are grouped after the read.
        var events = await repository.GetEventsAsync(filter.WatchId, filter.SourceType, 0, 0, stoppingToken);
        var labels = await WatchLabelsAsync(repository, filter, stoppingToken);

        return events
            .GroupBy(ev => ev.SourceId)
            // The store answers newest published first, so the first version of a watch's group is the one
            // to show for it, and no version string is ever sorted.
            .Select(group => ToView(group.First(), labels))
            // The rows order themselves by the key the versions are ordered by, so the summary table and the
            // version feed agree about which watch is the newest one.
            .OrderByDescending(view => OrderedBy(view))
            .ThenByDescending(view => view.DetectedAt)
            .ToList();
    }

    private static async Task<List<ReleaseEventView>> ToViewsAsync(
        IReleaseWatchRepository repository,
        FeedFilter filter,
        List<Release> events,
        CancellationToken stoppingToken)
    {
        if (events.Count == 0)
        {
            return new List<ReleaseEventView>();
        }

        // The watch's name and source type are joined in here so that neither the UI nor the API ever carries
        // an entity: a recorded version carries only the id of the watch that produced it.
        var labels = await WatchLabelsAsync(repository, filter, stoppingToken);

        return events.Select(ev => ToView(ev, labels)).ToList();
    }

    private static ReleaseEventView ToView(Release ev, Dictionary<Guid, WatchLabel> labels)
    {
        var label = labels.GetValueOrDefault(ev.SourceId);

        return new ReleaseEventView(
            EventId: ev.Id,
            WatchId: ev.SourceId,
            WatchName: label?.Name ?? ev.SourceId.ToString("N"),
            SourceType: label?.Type ?? string.Empty,
            Version: ev.Version,
            Url: ev.Url,
            PublishedAt: ev.PublishedAt,
            DetectedAt: ev.DetectedAt);
    }

    // What a watch is shown as: its name, and the source type its parameters are read by. A version whose
    // watch has gone - a deleted watch takes the versions recorded for it - still answers with the id that
    // attributed it, with nothing made up for the two facts that watch used to carry.
    private sealed record WatchLabel(string Name, string Type);

    // The one key every release feed sorts by: the published date once something has answered one, and the
    // moment the watch found the version for everything else. The stores order their rows by the same key
    // (see <see cref="IReleaseWatchRepository"/>), which is what lets a page and a summary table cut the
    // same feed out of the same order.
    private static DateTimeOffset OrderedBy(ReleaseEventView view) => view.PublishedAt ?? view.DetectedAt;

    private static Dictionary<Guid, WatchLabel> LabelledBy(ReleaseWatchConfiguration? watch)
    {
        return watch is null
            ? new Dictionary<Guid, WatchLabel>()
            : new Dictionary<Guid, WatchLabel> { [watch.Id] = new(watch.Name, watch.Type) };
    }

    private static async Task<Dictionary<Guid, WatchLabel>> WatchLabelsAsync(
        IReleaseWatchRepository repository,
        FeedFilter filter,
        CancellationToken stoppingToken)
    {
        if (filter.WatchId.HasValue)
        {
            var watch = await repository.GetAsync(filter.WatchId.Value, stoppingToken);

            return LabelledBy(watch);
        }

        var watches = await repository.GetAllAsync(stoppingToken);

        return watches.ToDictionary(watch => watch.Id, watch => new WatchLabel(watch.Name, watch.Type));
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
    // shrunk since someone linked to its last page - a watch deleted, versions recorded for it discarded, or
    // a filter that keeps fewer versions than the feed before it did - comes back as the last row that is
    // still there rather than as a page holding none, and the page answers with the skip it actually used, so
    // a reader walking the feed one page after another never lands on a blank page. A skip that is inside the
    // feed is never moved: it would cut rows out of a feed that has them.
    private static int PageSkip(int skip, int total)
    {
        return Math.Clamp(skip, 0, Math.Max(total - 1, 0));
    }
}
