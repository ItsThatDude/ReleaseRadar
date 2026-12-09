using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Worker;

public class InMemoryReleaseWatchConfigurationRepository : IReleaseWatchRepository
{
    private List<ReleaseWatchConfiguration> _configurations = new List<ReleaseWatchConfiguration>();
    private List<ReleaseEvent> _releaseEvents = new List<ReleaseEvent>();

    public InMemoryReleaseWatchConfigurationRepository() { }

    public InMemoryReleaseWatchConfigurationRepository(List<ReleaseWatchConfiguration> configurations)
    {
        _configurations = configurations;
    }

    public Task<List<ReleaseWatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)
    {
        return Task.FromResult(_configurations);
    }

    public Task<ReleaseWatchConfiguration?> GetAsync(Guid id, CancellationToken stoppingToken)
    {
        return Task.FromResult(_configurations.FirstOrDefault(c => c.Id == id));
    }

    public Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken)
    {
        return Task.FromResult(!_releaseEvents.Any(x => x.SourceId == id && x.Version == version));
    }

    public Task SaveEventAsync(Guid id, ReleaseEvent ev, CancellationToken stoppingToken)
    {
        _releaseEvents.Add(ev);

        return Task.CompletedTask;
    }
}