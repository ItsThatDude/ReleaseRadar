namespace ReleaseRadar.Core.Sources.Releases;

public interface IReleaseSource
{
    // The key a watch carries to pick this source: `"github"`, `"oci"`, and so on (see `SourceRegistration`).
    string Type { get; }

    // The versions this source can see right now. The scan service works out which of them are new to a watch,
    // and a source that cannot reach its registry says so by throwing rather than by answering empty, since an
    // empty answer reads as "this publishes nothing" and costs an inventory-made watch the versions it had
    // recorded (see `InventoryScanService`).
    Task<IReadOnlyList<Release>> CheckAsync(ReleaseWatchConfiguration config, CancellationToken token);
}

// A source that can say when a version it already reported was published, which is what the queue of
// `VersionDatingQueue` asks for after a scan has reported its versions: reporting what is new costs one request
// to a registry, and dating it costs a request per version the watch keeps, so a watch over a thousand versions
// would otherwise pay them all inside one scan (see `OciReleaseSource.DateVersionsAsync` and
// `ReleaseScanService.DateVersionsAsync`).
//
// Not part of `IReleaseSource` because most sources have no such second cost, and nothing should have to answer
// for it: a scan asks the sources it found for watches whose versions are worth dating, and a watch of a source
// that is not a `IVersionDater` keeps the moment its versions were first seen as their published date.
public interface IVersionDater
{
    // Whether the versions of this watch are asked about at all. A watch that says its dates are not wanted
    // - `dateVersions` for an `oci` watch - leaves the queue with nothing to do for it, which is what keeps
    // a watch nobody asked to date from paying requests it has no use for.
    bool DatesVersions(ReleaseWatchConfiguration watch);

    // The published dates of the versions named, asked as far as this pass of the queue gets: the ones the
    // answer says nothing about - a key missing, rather than a key answered with `null` - are the ones the
    // registry refused or the pass never reached, and go back into the queue for a later scan, while a key
    // answered with `null` is settled, which is what keeps a version a builder wrote no date for from being
    // asked about again on every interval (see `VersionDatingQueue`).
    Task<Dictionary<string, DateTimeOffset?>> DateVersionsAsync(
        ReleaseWatchConfiguration watch,
        IReadOnlyList<string> versions,
        CancellationToken token);
}
