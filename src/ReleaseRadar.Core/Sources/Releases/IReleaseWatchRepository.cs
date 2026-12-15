namespace ReleaseRadar.Core.Sources.Releases;

public interface IReleaseWatchRepository : IRepository<ReleaseWatchConfiguration, Guid>
{
    Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken);
    Task SaveEventAsync(Guid id, Release ev, CancellationToken stoppingToken);
    Task<List<Release>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken);
    Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken);
}
