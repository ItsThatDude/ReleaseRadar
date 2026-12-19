using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared;

public class InMemoryReleaseWatchConfigurationRepository
    : InMemoryEntityRepository<ReleaseWatchConfiguration, Guid>, IReleaseWatchRepository
{
    private readonly Dictionary<Guid, List<Release>> _events;

    public InMemoryReleaseWatchConfigurationRepository(List<ReleaseWatchConfiguration> watches)
        : base(watches)
    {
        _events = new Dictionary<Guid, List<Release>>();
    }

    // A watch that arrives without a key gets one here: the key is what the caller addresses the
    // watch by afterwards, and the store cannot hold two watches that have none.
    public override Task<ReleaseWatchConfiguration> CreateAsync(ReleaseWatchConfiguration watch, CancellationToken stoppingToken)
    {
        if (watch.Id == Guid.Empty)
        {
            watch.Id = Guid.NewGuid();
        }

        return base.CreateAsync(watch, stoppingToken);
    }

    public Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken)
    {
        return Task.FromResult(!EventsFor(id).Any(e => e.Version == version));
    }

    public Task SaveEventAsync(Guid id, Release ev, CancellationToken stoppingToken)
    {
        ev.SourceId = id;

        if (ev.Id == Guid.Empty)
        {
            ev.Id = Guid.NewGuid();
        }

        if (ev.DetectedAt == default)
        {
            ev.DetectedAt = DateTimeOffset.UtcNow;
        }

        if (!_events.TryGetValue(id, out var events))
        {
            events = new List<Release>();
            _events[id] = events;
        }

        events.Add(ev);

        return Task.CompletedTask;
    }

    // The date of a version that was recorded without one, matched the way `IsNewAsync` matches - the watch and
    // the version string - and answered with whether such a version is recorded at all, which is what leaves a
    // queued version whose watch has been deleted with nothing left to date.
    public Task<bool> UpdateEventAsync(Guid watchId, Release ev, CancellationToken stoppingToken)
    {
        var stored = EventsFor(watchId).FirstOrDefault(e => e.Version == ev.Version);

        if (stored is null)
        {
            return Task.FromResult(false);
        }

        stored.PublishedAt = ev.PublishedAt;

        return Task.FromResult(true);
    }

    public async Task<List<Release>> GetEventsAsync(
        Guid? watchId,
        string? sourceType,
        int take,
        int skip,
        CancellationToken stoppingToken)
    {
        var events = await EventsForAsync(watchId, sourceType, stoppingToken);

        var query = events
            // Newest published first, the moment of detection placing a version nothing has dated and breaking
            // the tie between two published at the same instant: the order `ReleaseWatchConfigurationRepository`
            // pages the stored versions by, so both stores cut a page out of the same feed.
            .OrderByDescending(ev => ev.PublishedAt ?? ev.DetectedAt)
            .ThenByDescending(ev => ev.DetectedAt)
            .Skip(Math.Max(skip, 0));

        // A take of 0 asks for every row, which is what the feed answering one row per watch reads before
        // it does the grouping.
        if (take > 0)
        {
            query = query.Take(take);
        }

        return query.ToList();
    }

    public async Task<int> CountEventsAsync(Guid? watchId, string? sourceType, CancellationToken stoppingToken)
    {
        return (await EventsForAsync(watchId, sourceType, stoppingToken)).Count;
    }

    // The versions of one watch, of every watch, of the watches of one source type, or of the versions no watch
    // answers a type for. A recorded version carries no type of its own, so a type is answered by the watches
    // carrying it - and a blank type, which is a version no watch is there to carry a type for, by the watches
    // that are: this is also how the Entity Framework repository answers both, over its own watch configurations.
    private async Task<List<Release>> EventsForAsync(Guid? watchId, string? sourceType, CancellationToken stoppingToken)
    {
        var events = watchId.HasValue
            ? EventsFor(watchId.Value)
            : _events.Values.SelectMany(entries => entries).ToList();

        if (sourceType is null)
        {
            return events;
        }

        var watches = await GetAllAsync(stoppingToken);

        if (sourceType.Length == 0)
        {
            // Nothing answers a type for a version whose watch has gone, or was never configured with one.
            var typed = new HashSet<Guid>(
                watches.Where(watch => !string.IsNullOrEmpty(watch.Type)).Select(watch => watch.Id));

            return events.Where(ev => !typed.Contains(ev.SourceId)).ToList();
        }

        var sourceIds = watches
            .Where(watch => watch.Type == sourceType)
            .Select(watch => watch.Id)
            .ToList();

        return events.Where(ev => sourceIds.Contains(ev.SourceId)).ToList();
    }

    public Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken)
    {
        _events.Remove(watchId);

        return Task.CompletedTask;
    }

    private List<Release> EventsFor(Guid id)
    {
        return _events.TryGetValue(id, out var events) ? events : new List<Release>();
    }
}
