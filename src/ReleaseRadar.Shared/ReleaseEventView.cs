using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared;

/// Wire/UI shape for a detected release. Deliberately not <see cref="Release"/> so the
/// watch name is joined in and entity objects never leave the data layer.
public record ReleaseEventView(
    Guid EventId,
    Guid WatchId,
    string WatchName,
    string Version,
    string? Url,
    DateTimeOffset? PublishedAt,
    DateTimeOffset DetectedAt);
