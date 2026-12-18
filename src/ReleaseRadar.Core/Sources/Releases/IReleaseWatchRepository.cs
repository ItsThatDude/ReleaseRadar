namespace ReleaseRadar.Core.Sources.Releases;

public interface IReleaseWatchRepository : IRepository<ReleaseWatchConfiguration, Guid>
{
    Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken);
    Task SaveEventAsync(Guid id, Release ev, CancellationToken stoppingToken);
    Task<List<Release>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken);

    // How many versions match the question a page was cut from, which is what tells a page whether
    // there is another one after it. Counted without the take and the skip, so it is the size of the
    // whole feed rather than of the rows that came back.
    Task<int> CountEventsAsync(Guid? watchId, CancellationToken stoppingToken);

    Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken);
}
