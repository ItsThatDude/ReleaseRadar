using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.InventorySources.Worker;

public class InMemoryInventoryWatchConfigurationRepository : IInventoryWatchRepository
{
    private readonly List<InventoryWatchConfiguration> _watches;
    private readonly Dictionary<Guid, List<InventoryVersion>> _versions;

    public InMemoryInventoryWatchConfigurationRepository(List<InventoryWatchConfiguration> watches)
    {
        _watches = watches;
        _versions = new Dictionary<Guid, List<InventoryVersion>>();
    }

    public Task<List<InventoryWatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)
    {
        return Task.FromResult(_watches);
    }

    public Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken)
    {
        if (!_versions.ContainsKey(id))
        {
            _versions[id] = new List<InventoryVersion>();
            return Task.FromResult(true);
        }

        return Task.FromResult(!_versions[id].Any(v => v.Version == version));
    }

    public Task SaveVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken)
    {
        if (!_versions.ContainsKey(id))
        {
            _versions[id] = new List<InventoryVersion>();
        }

        _versions[id].Add(version);
        return Task.CompletedTask;
    }
}