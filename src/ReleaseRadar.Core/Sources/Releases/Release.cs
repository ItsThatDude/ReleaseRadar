namespace ReleaseRadar.Core.Sources.Releases;

public class Release : Entity<Guid>
{
    public string Version { get; set; } = default!;

    /// When the source says the version was published, or <c>null</c> when nothing has answered that yet: a
    /// source that asks for published dates reports its versions before it looks any of them up, and the dating
    /// pass writes this afterwards (see <see cref="IReleaseSource"/> and <c>VersionDatingQueue</c>). A date is
    /// never invented for a version here: a source that gives up on one, or one whose registry publishes nothing,
    /// leaves it null rather than passing the moment of a scan off as the moment of a build.
    public DateTimeOffset? PublishedAt { get; set; }

    /// When the watch first detected this version. <see cref="PublishedAt"/> comes from the source, can be much
    /// older, and can be absent, so ordering "what is new" uses this.
    public DateTimeOffset DetectedAt { get; set; }

    public string? Url { get; set; }

    /// The <see cref="ReleaseWatchConfiguration"/> that produced this event.
    public Guid SourceId { get; set; } = default!;
}