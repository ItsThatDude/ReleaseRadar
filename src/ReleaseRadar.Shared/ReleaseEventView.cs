using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared;

/// Wire/UI shape for a detected release. Deliberately not <see cref="Release"/> so the watch's name and
/// source type are joined in and entity objects never leave the data layer: the version carries neither, only
/// the id of the watch that recorded it, and those two are what the feed is filtered by.
public record ReleaseEventView(
    Guid EventId,
    Guid WatchId,
    string WatchName,
    string SourceType,
    string Version,
    string? Url,
    DateTimeOffset? PublishedAt,
    DateTimeOffset DetectedAt);
