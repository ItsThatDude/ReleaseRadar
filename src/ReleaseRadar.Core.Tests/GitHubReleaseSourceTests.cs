using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class GitHubWatchSourceTests
{
    [Fact]
    public void GitHubWatchSource_Type_ReturnsGithub()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var githubWatchSource = new GitHubWatchSource(mockFactory);

        // Act
        var type = githubWatchSource.Type;

        // Assert
        Assert.Equal("github", type);
    }

    [Fact]
    public void GitHubReleaseSource_ImplementsIReleaseSource()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var githubReleaseSource = new GitHubReleaseSource(mockFactory);

        // Act & Assert
        Assert.IsAssignableFrom<IReleaseSource>(githubReleaseSource);
    }
}