using ReleaseRadar.Core.Sources;

namespace ReleaseRadar.Core.Tests;

public class IWatchSourceTests
{
    [Fact]
    public void GitHubWatchSource_Type_ReturnsGithub()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var githubSource = new GitHubWatchSource(mockFactory);

        // Act
        var type = githubSource.Type;

        // Assert
        Assert.Equal("github", type);
    }

    [Fact]
    public void OciWatchSource_Type_ReturnsOci()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var ociSource = new OciWatchSource(mockFactory);

        // Act
        var type = ociSource.Type;

        // Assert
        Assert.Equal("oci", type);
    }
}