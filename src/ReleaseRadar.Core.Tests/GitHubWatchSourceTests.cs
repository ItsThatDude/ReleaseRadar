using ReleaseRadar.Core.Sources;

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
    public void GitHubWatchSource_ImplementsIWatchSource()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var githubWatchSource = new GitHubWatchSource(mockFactory);

        // Act & Assert
        Assert.IsAssignableFrom<IWatchSource>(githubWatchSource);
    }
}