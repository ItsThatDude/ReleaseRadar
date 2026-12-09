using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class IReleaseSourceTests
{
    [Fact]
    public void GitHubReleaseSource_Type_ReturnsGithub()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var githubSource = new GitHubReleaseSource(mockFactory);

        // Act
        var type = githubSource.Type;

        // Assert
        Assert.Equal("github", type);
    }

    [Fact]
    public void OciReleaseSource_Type_ReturnsOci()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var ociSource = new OciReleaseSource(mockFactory);

        // Act
        var type = ociSource.Type;

        // Assert
        Assert.Equal("oci", type);
    }
}