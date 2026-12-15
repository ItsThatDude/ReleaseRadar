namespace ReleaseRadar.Core.Sources.Releases;

public class Release : Entity<Guid>
{
    public string Version { get; set; } = default!;

    public DateTimeOffset PublishedAt { get; set; }

    /// When the watch first detected this version. <see cref="PublishedAt"/> comes from the
    /// source and can be much older (or backfilled), so ordering "what is new" uses this.
    public DateTimeOffset DetectedAt { get; set; }

    public string? Url { get; set; }

    /// The <see cref="ReleaseWatchConfiguration"/> that produced this event.
    public Guid SourceId { get; set; } = default!;
}