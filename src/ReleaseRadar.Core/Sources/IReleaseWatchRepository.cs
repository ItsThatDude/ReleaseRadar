namespace ReleaseRadar.Core.Sources;

public interface IReleaseWatchRepository : IRepository<ReleaseWatchConfiguration>
{
    Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken);
    Task SaveEventAsync(Guid id, ReleaseEvent ev, CancellationToken stoppingToken);
}