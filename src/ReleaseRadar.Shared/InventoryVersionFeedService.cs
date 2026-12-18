using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.Shared;

public class InventoryVersionFeedService
{
    private const int DefaultTake = 100;
    private const int MaxTake = 1000;

    private readonly IServiceScopeFactory _serviceScopeFactory;

    // The repository (and its Entity Framework context) is scoped, so each read opens its own.
    public InventoryVersionFeedService(IServiceScopeFactory serviceScopeFactory)
    {
        _serviceScopeFactory = serviceScopeFactory;
    }

    public async Task<List<InventoryVersionView>> GetRecentAsync(
        Guid? watchId,
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IInventoryWatchRepository>();

        var versions = await repository.GetEventsAsync(watchId, ClampTake(take), ClampSkip(skip), stoppingToken);

        return await ToViewsAsync(repository, watchId, versions, stoppingToken);
    }

    /// The same versions, with what a page needs to say where it is in the feed: the caller's <c>take</c>
    /// and <c>skip</c> come back as the ones actually used, and <c>Total</c> is the size of the whole feed,
    /// which is what tells a reader - or an API client - whether to ask again.
    public async Task<Page<InventoryVersionView>> GetRecentPageAsync(
        Guid? watchId,
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        var pageTake = ClampTake(take);

        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IInventoryWatchRepository>();

        var total = await repository.CountEventsAsync(watchId, stoppingToken);
        var pageSkip = PageSkip(ClampSkip(skip), total);
        var versions = await repository.GetEventsAsync(watchId, pageTake, pageSkip, stoppingToken);

        return new Page<InventoryVersionView>(await ToViewsAsync(repository, watchId, versions, stoppingToken), pageTake, pageSkip, total);
    }

    /// What each watched image is running right now, newest observation first.
    public async Task<List<InventoryVersionView>> GetCurrentAsync(Guid? watchId, int? take, CancellationToken stoppingToken)
    {
        return (await GetCurrentViewsAsync(watchId, stoppingToken)).Take(ClampTake(take)).ToList();
    }

    /// That same list of current images, paged. The take and the skip cannot be handed to the store here:
    /// that would skip recorded observations rather than the rows this answer has, so every observation is
    /// read, reduced to one row per watched image, and only then cut into pages. The unique index on
    /// <c>(SourceId, Name, Version)</c> keeps what is read to one row per version of every image.
    public async Task<Page<InventoryVersionView>> GetCurrentPageAsync(
        Guid? watchId,
        int? take,
        int? skip,
        CancellationToken stoppingToken)
    {
        var rows = await GetCurrentViewsAsync(watchId, stoppingToken);
        var pageTake = ClampTake(take);
        var pageSkip = PageSkip(ClampSkip(skip), rows.Count);

        return new Page<InventoryVersionView>(rows.Skip(pageSkip).Take(pageTake).ToList(), pageTake, pageSkip, rows.Count);
    }

    private async Task<List<InventoryVersionView>> GetCurrentViewsAsync(
        Guid? watchId,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IInventoryWatchRepository>();

        var versions = await repository.GetEventsAsync(watchId, 0, 0, stoppingToken);
        var names = await WatchNamesAsync(repository, watchId, stoppingToken);

        return versions
            // An upgrade is a new observation of the same image: the newest one for that watch and that
            // image name is what it is running now, and one image watched by two clusters stays two rows.
            .GroupBy(v => (v.SourceId, v.Name))
            .Select(group => ToView(group.First(), names))
            .OrderByDescending(view => view.DetectedAt)
            .ToList();
    }

    private static async Task<List<InventoryVersionView>> ToViewsAsync(
        IInventoryWatchRepository repository,
        Guid? watchId,
        List<InventoryVersion> versions,
        CancellationToken stoppingToken)
    {
        if (versions.Count == 0)
        {
            return new List<InventoryVersionView>();
        }

        // The watch name is joined in here so that neither the UI nor the API ever carries an entity.
        var names = await WatchNamesAsync(repository, watchId, stoppingToken);

        return versions.Select(v => ToView(v, names)).ToList();
    }

    private static InventoryVersionView ToView(InventoryVersion version, Dictionary<Guid, string> names)
    {
        return new InventoryVersionView(
            EntryId: version.Id,
            WatchId: version.SourceId,
            WatchName: names.GetValueOrDefault(version.SourceId, version.SourceId.ToString("N")),
            Name: version.Name,
            Version: version.Version,
            DetectedAt: version.DetectedAt);
    }

    private static async Task<Dictionary<Guid, string>> WatchNamesAsync(
        IInventoryWatchRepository repository,
        Guid? watchId,
        CancellationToken stoppingToken)
    {
        if (watchId.HasValue)
        {
            var watch = await repository.GetAsync(watchId.Value, stoppingToken);

            return new Dictionary<Guid, string> { [watchId.Value] = watch?.Name ?? watchId.Value.ToString("N") };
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
    // shrunk since someone linked to its last page - a watch deleted, the versions recorded for it
    // discarded - comes back as the last row that exists rather than as a page holding none, and the page
    // answers with the skip it actually used, so a reader walking the feed one page after another never
    // lands on a blank page. A skip inside the feed is never moved: that would cut rows out of a feed
    // that has them.
    private static int PageSkip(int skip, int total)
    {
        return Math.Clamp(skip, 0, Math.Max(total - 1, 0));
    }
}
