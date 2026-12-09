using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared;
 
public class InMemoryReleaseWatchConfigurationRepository : IReleaseWatchRepository
{
    private readonly List<ReleaseWatchConfiguration> _watches;
    private readonly Dictionary<Guid, List<ReleaseEvent>> _events;

    public InMemoryReleaseWatchConfigurationRepository(List<ReleaseWatchConfiguration> watches)
    {
        _watches = watches;
        _events = new Dictionary<Guid, List<ReleaseEvent>>();
    }

    public Task<List<ReleaseWatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)
    {
        return Task.FromResult(_watches);
    }

    public Task<ReleaseWatchConfiguration?> GetAsync(Guid id, CancellationToken stoppingToken)
    {
        return Task.FromResult(_watches.FirstOrDefault(c => c.Id == id));
    }

    public Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken)
    {
        if (!_events.ContainsKey(id))
        {
            _events[id] = new List<ReleaseEvent>();
            return Task.FromResult(true);
        }

        return Task.FromResult(!_events[id].Any(e => e.Version == version));
    }

    public Task SaveEventAsync(Guid id, ReleaseEvent ev, CancellationToken stoppingToken)
    {
        if (!_events.ContainsKey(id))
        {
            _events[id] = new List<ReleaseEvent>();
        }

        _events[id].Add(ev);
        return Task.CompletedTask;
    }
}