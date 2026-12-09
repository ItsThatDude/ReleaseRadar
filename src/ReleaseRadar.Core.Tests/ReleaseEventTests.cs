using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class ReleaseEventTests
{
    [Fact]
    public void ReleaseEvent_CreatesCorrectly()
    {
        // Arrange
        var version = "v1.0.0";
        var publishedAt = new DateTimeOffset(2023, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var url = "https://example.com/release/v1.0.0";

        // Act
        var releaseEvent = new ReleaseEvent
        {
            Version = version,
            PublishedAt = publishedAt,
            Url = url
        };

        // Assert
        Assert.Equal(version, releaseEvent.Version);
        Assert.Equal(publishedAt, releaseEvent.PublishedAt);
        Assert.Equal(url, releaseEvent.Url);
    }
}