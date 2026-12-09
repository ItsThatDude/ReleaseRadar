using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.InventorySources.Worker.Services;

public interface IInventoryConfigurationService
{
    Task<IEnumerable<InventoryWatchConfiguration>> GetConfigurationsAsync(CancellationToken cancellationToken);
}