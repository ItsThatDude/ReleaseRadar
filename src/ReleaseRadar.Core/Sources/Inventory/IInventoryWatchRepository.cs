using ReleaseRadar.Core;

namespace ReleaseRadar.Core.Sources.Inventory;

public interface IInventoryWatchRepository : IRepository<InventoryWatchConfiguration, Guid>
{
    // Inventory entries are keyed by image name *and* version, so a bare version
    // is not enough to tell whether we have already seen this item.
    Task<bool> IsNewVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken);
    Task SaveVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken);
    Task<List<InventoryVersion>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken);
    Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken);
}
