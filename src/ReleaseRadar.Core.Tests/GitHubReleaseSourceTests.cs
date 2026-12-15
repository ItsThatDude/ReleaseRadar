using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class GitHubReleaseSourceTests
{
    [Fact]
    public void GitHubReleaseSource_Type_ReturnsGithub()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var githubReleaseSource = new GitHubReleaseSource(mockFactory);

        // Act
        var type = githubReleaseSource.Type;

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