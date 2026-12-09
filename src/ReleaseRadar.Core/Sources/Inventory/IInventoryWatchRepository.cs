using ReleaseRadar.Core;
using ReleaseRadar.Core.Sources.Inventory;

public interface IInventoryWatchRepository : IRepository<InventoryWatchConfiguration, Guid>
{
    Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken);
    Task SaveVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken);
}