using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.Shared;

public class InMemoryInventoryWatchConfigurationRepository
    : InMemoryEntityRepository<InventoryWatchConfiguration, Guid>, IInventoryWatchRepository
{
    private readonly Dictionary<Guid, List<InventoryVersion>> _versions;

    public InMemoryInventoryWatchConfigurationRepository(List<InventoryWatchConfiguration> watches)
        : base(watches)
    {
        _versions = new Dictionary<Guid, List<InventoryVersion>>();
    }

    // A watch that arrives without a key gets one here: the key is what the caller addresses the
    // watch by afterwards, and the store cannot hold two watches that have none.
    public override Task<InventoryWatchConfiguration> CreateAsync(InventoryWatchConfiguration watch, CancellationToken stoppingToken)
    {
        if (watch.Id == Guid.Empty)
        {
            watch.Id = Guid.NewGuid();
        }

        return base.CreateAsync(watch, stoppingToken);
    }

    public Task<bool> IsNewVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken)
    {
        return Task.FromResult(!VersionsFor(id).Any(v => v.Name == version.Name && v.Version == version.Version));
    }

    public Task SaveVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken)
    {
        version.SourceId = id;

        if (version.Id == Guid.Empty)
        {
            version.Id = Guid.NewGuid();
        }

        if (version.DetectedAt == default)
        {
            version.DetectedAt = DateTimeOffset.UtcNow;
        }

        if (!_versions.TryGetValue(id, out var versions))
        {
            versions = new List<InventoryVersion>();
            _versions[id] = versions;
        }

        versions.Add(version);

        return Task.CompletedTask;
    }

    public Task<List<InventoryVersion>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken)
    {
        var all = watchId.HasValue
            ? VersionsFor(watchId.Value)
            : _versions.Values.SelectMany(x => x).ToList();

        var query = all.OrderByDescending(v => v.DetectedAt).Skip(Math.Max(skip, 0));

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
            return Task.FromResult(VersionsFor(watchId.Value).Count);
        }

        return Task.FromResult(_versions.Values.Sum(x => x.Count));
    }

    public Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken)
    {
        _versions.Remove(watchId);

        return Task.CompletedTask;
    }

    private List<InventoryVersion> VersionsFor(Guid id)
    {
        return _versions.TryGetValue(id, out var versions) ? versions : new List<InventoryVersion>();
    }
}
