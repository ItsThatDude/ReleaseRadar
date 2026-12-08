namespace ReleaseRadar.Core.Sources;

public interface IWatchRepository : IRepository<WatchConfiguration>
{
    Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken);
    Task SaveEventAsync(Guid id, ReleaseEvent ev, CancellationToken stoppingToken);
}