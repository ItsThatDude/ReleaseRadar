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

    /// When the watch first detected this version: what a version is placed by until anything says when it was
    /// published, and the tie-break after that. The feeds sort published-first, so the published date decides
    /// where a version sits once it is known, and this is what a version carries when nothing has answered
    /// one - a dating pass that has not got to it, a registry that writes no date at all - which is why no
    /// feed is ever left holding an undated version that cannot be placed.
    public DateTimeOffset DetectedAt { get; set; }

    public string? Url { get; set; }

    /// The <see cref="ReleaseWatchConfiguration"/> that produced this event.
    public Guid SourceId { get; set; } = default!;
}