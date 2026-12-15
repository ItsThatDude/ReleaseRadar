using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Web.Services;

/// Watch configuration access for the API endpoints and the pages. Null returns mean
/// "this id does not exist"; nothing here leaks Entity Framework exceptions.
public interface IConfigurationService
{
    Task<List<ReleaseWatchConfiguration>> GetReleaseWatchesAsync(CancellationToken stoppingToken);
    Task<ReleaseWatchConfiguration?> GetReleaseWatchAsync(Guid id, CancellationToken stoppingToken);
    Task<ReleaseWatchConfiguration> CreateReleaseWatchAsync(
        ReleaseWatchConfiguration config,
        CancellationToken stoppingToken);
    Task<ReleaseWatchConfiguration?> UpdateReleaseWatchAsync(
        Guid id,
        ReleaseWatchConfiguration config,
        CancellationToken stoppingToken);
    Task<bool> DeleteReleaseWatchAsync(Guid id, CancellationToken stoppingToken);

    Task<List<InventoryWatchConfiguration>> GetInventoryWatchesAsync(CancellationToken stoppingToken);
    Task<InventoryWatchConfiguration?> GetInventoryWatchAsync(Guid id, CancellationToken stoppingToken);
    Task<InventoryWatchConfiguration> CreateInventoryWatchAsync(
        InventoryWatchConfiguration config,
        CancellationToken stoppingToken);
    Task<InventoryWatchConfiguration?> UpdateInventoryWatchAsync(
        Guid id,
        InventoryWatchConfiguration config,
        CancellationToken stoppingToken);
    Task<bool> DeleteInventoryWatchAsync(Guid id, CancellationToken stoppingToken);

    Task<List<string>> GetReleaseSourceTypesAsync(CancellationToken stoppingToken);
    Task<List<string>> GetInventorySourceTypesAsync(CancellationToken stoppingToken);
}
