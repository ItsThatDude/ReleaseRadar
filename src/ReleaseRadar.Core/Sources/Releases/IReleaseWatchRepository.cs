namespace ReleaseRadar.Core.Sources.Releases;

public interface IReleaseWatchRepository : IRepository<ReleaseWatchConfiguration, Guid>
{
    Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken);
    Task SaveEventAsync(Guid id, Release ev, CancellationToken stoppingToken);

    // The published date of a version that was stored without one: matched the same way `SaveEventAsync` guards
    // against a duplicate - the watch and the version string - and answered with whether such a row is there
    // at all, which is how a queued version whose watch has since been deleted is recognised (see
    // `VersionDatingQueue`). Only the date moves: `DetectedAt` stays the moment the watch first saw the version,
    // which is what a version that has never been dated is still placed by.
    Task<bool> UpdateEventAsync(Guid watchId, Release ev, CancellationToken stoppingToken);

    // One feed of recorded versions: narrowed to one watch, to every watch of one source type (the `Type` of
    // its watch - `github`, `oci`, ... - since a version carries no type of its own), to the versions no watch
    // answers a type for - a blank `sourceType`, the recorded versions whose watch has gone or carries no type,
    // the only ones that can show no type at all - or to both halves at once, or to neither, which is the whole
    // of it. Newest published first - see `Release` on what places a version nothing has dated - and the take
    // and the skip are numbers within that filtered feed, so a filter belongs in this question rather than being
    // applied to the rows after they were cut. A take of 0 asks for every row.
    Task<List<Release>> GetEventsAsync(
        Guid? watchId,
        string? sourceType,
        int take,
        int skip,
        CancellationToken stoppingToken);

    // How many versions match the question a page was cut from, which is what tells a page whether
    // there is another one after it. Counted without the take and the skip, so it is the size of the
    // whole feed rather than of the rows that came back, and counted with the same filter a page was asked
    // with: the feed a filtered page belongs to is only the versions that filter keeps.
    Task<int> CountEventsAsync(Guid? watchId, string? sourceType, CancellationToken stoppingToken);

    Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken);
}
