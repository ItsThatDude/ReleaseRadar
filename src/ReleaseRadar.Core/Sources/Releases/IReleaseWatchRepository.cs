namespace ReleaseRadar.Core.Sources.Releases;

public interface IReleaseWatchRepository : IRepository<ReleaseWatchConfiguration, Guid>
{
    Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken);
    Task SaveEventAsync(Guid id, Release ev, CancellationToken stoppingToken);

    // The published date of a version that was stored without one: matched the same way `SaveEventAsync` guards
    // against a duplicate - the watch and the version string - and answered with whether such a row is there
    // at all, which is how a queued version whose watch has since been deleted is recognised (see
    // `VersionDatingQueue`). Only the date moves: `DetectedAt` stays the moment the watch first saw the version,
    // which is what every feed and every "new" means by.
    Task<bool> UpdateEventAsync(Guid watchId, Release ev, CancellationToken stoppingToken);

    Task<List<Release>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken);

    // How many versions match the question a page was cut from, which is what tells a page whether
    // there is another one after it. Counted without the take and the skip, so it is the size of the
    // whole feed rather than of the rows that came back.
    Task<int> CountEventsAsync(Guid? watchId, CancellationToken stoppingToken);

    Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken);
}
