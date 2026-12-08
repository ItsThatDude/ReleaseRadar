using ReleaseRadar.Core.Sources;

namespace ReleaseRadar.Worker;

public class InMemoryWatchConfigurationRepository : IWatchRepository
{
    private List<WatchConfiguration> _configurations = new List<WatchConfiguration>();
    private List<ReleaseEvent> _releaseEvents = new List<ReleaseEvent>();

    public InMemoryWatchConfigurationRepository() { }

    public InMemoryWatchConfigurationRepository(List<WatchConfiguration> configurations)
    {
        _configurations = configurations;
    }

    public Task<List<WatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)
    {
        return Task.FromResult(_configurations);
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