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

    public Task<List<Release>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken)
    {
        var all = watchId.HasValue
            ? EventsFor(watchId.Value)
            : _events.Values.SelectMany(x => x).ToList();

        var query = all.OrderByDescending(e => e.DetectedAt).Skip(Math.Max(skip, 0));

        if (take > 0)
        {
            query = query.Take(take);
        }

        return Task.FromResult(query.ToList());
    }

    public Task<int> CountEventsAsync(Guid? watchId, CancellationToken stoppingToken)
    {
        if (watchId.HasValue)
        {
            return Task.FromResult(EventsFor(watchId.Value).Count);
        }

        return Task.FromResult(_events.Values.Sum(x => x.Count));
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
