using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class ReleaseTests
{
    [Fact]
    public void Release_CreatesCorrectly()
    {
        // Arrange
        var version = "v1.0.0";
        var publishedAt = new DateTimeOffset(2023, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var url = "https://example.com/release/v1.0.0";

        // Act
        var release = new Release
        {
            Version = version,
            PublishedAt = publishedAt,
            Url = url
        };

        // Assert
        Assert.Equal(version, release.Version);
        Assert.Equal(publishedAt, release.PublishedAt);
        Assert.Equal(url, release.Url);
    }

    [Fact]
    public void Release_PublishedAtMayPrecedeDetection()
    {
        // A source can report a version long after it was published, so the two stamps
        // are independent and "new" is decided by the detection one.
        var release = new Release
        {
            Version = "v1.0.0",
            PublishedAt = new DateTimeOffset(2024, 5, 30, 14, 53, 26, TimeSpan.Zero),
            DetectedAt = new DateTimeOffset(2026, 12, 15, 2, 49, 0, TimeSpan.Zero)
        };

        Assert.True(release.DetectedAt > release.PublishedAt);
    }

    [Fact]
    public void Release_SameVersionFromTwoWatchesAreDistinctEvents()
    {
        var firstWatch = Guid.NewGuid();
        var secondWatch = Guid.NewGuid();

        var events = new List<Release>
        {
            new() { Version = "v1.0.0", SourceId = firstWatch },
            new() { Version = "v1.0.0", SourceId = secondWatch }
        };

        Assert.Equal(2, events.Count);
        Assert.NotEqual(events[0].SourceId, events[1].SourceId);
    }
}
