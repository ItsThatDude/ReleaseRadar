using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Shared;

namespace ReleaseRadar.Web.Services;

public class ConfigurationService : IConfigurationService
{
    private readonly ReleaseRadar.Core.Sources.Releases.IReleaseWatchRepository _repository;

    public ConfigurationService(ReleaseRadar.Core.Sources.Releases.IReleaseWatchRepository repository)
    {
        _repository = repository;
    }

    public async Task<IEnumerable<ReleaseWatchConfiguration>> GetReleaseWatchConfigurationsAsync(CancellationToken cancellationToken)
    {
        return await _repository.GetAllAsync(cancellationToken);
    }

    public async Task<IEnumerable<InventoryWatchConfiguration>> GetInventoryWatchConfigurationsAsync(CancellationToken cancellationToken)
    {
        // In web context, return empty list for now
        // This would be implemented with proper inventory repository in a real scenario
        return await Task.FromResult<IEnumerable<InventoryWatchConfiguration>>(new List<InventoryWatchConfiguration>());
    }
}