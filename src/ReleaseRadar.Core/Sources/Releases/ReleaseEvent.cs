namespace ReleaseRadar.Core.Sources.Releases;

public class ReleaseEvent
{
    public string Version { get; set; } = default!;
    public DateTimeOffset PublishedAt { get; set; }
    public string? Url { get; set; }

    public Guid SourceId { get; set; } = default!;
}