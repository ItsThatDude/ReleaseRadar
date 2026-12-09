namespace ReleaseRadar.Core.Sources.Releases;

public interface IReleaseWatchRepository : IRepository<ReleaseWatchConfiguration, Guid>
{
    Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken);
    Task SaveEventAsync(Guid id, ReleaseEvent ev, CancellationToken stoppingToken);
}