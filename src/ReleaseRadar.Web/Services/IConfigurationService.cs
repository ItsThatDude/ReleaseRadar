using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.Web.Services;

public interface IConfigurationService
{
    Task<IEnumerable<ReleaseWatchConfiguration>> GetReleaseWatchConfigurationsAsync(CancellationToken cancellationToken);
    Task<IEnumerable<InventoryWatchConfiguration>> GetInventoryWatchConfigurationsAsync(CancellationToken cancellationToken);
}