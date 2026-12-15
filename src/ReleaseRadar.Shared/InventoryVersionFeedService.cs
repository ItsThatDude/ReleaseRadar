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

        var versions = await repository.GetEventsAsync(watchId, ClampTake(take), Math.Max(skip ?? 0, 0), stoppingToken);

        if (versions.Count == 0)
        {
            return new List<InventoryVersionView>();
        }

        var names = await WatchNamesAsync(repository, watchId, stoppingToken);

        return versions.Select(v => ToView(v, names)).ToList();
    }

    /// What each watched image is running right now, newest observation first.
    public async Task<List<InventoryVersionView>> GetCurrentAsync(Guid? watchId, int? take, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IInventoryWatchRepository>();

        var versions = await repository.GetEventsAsync(watchId, ClampTake(take), 0, stoppingToken);
        var names = await WatchNamesAsync(repository, watchId, stoppingToken);

        return versions
            .GroupBy(v => (v.SourceId, v.Name))
            .Select(group => ToView(group.First(), names))
            .OrderByDescending(view => view.DetectedAt)
            .ToList();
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
}
