using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class SimpleReleaseSourceTests
{
    [Fact]
    public void GitHubReleaseSource_CreatesCorrectly()
    {
        // Arrange
        var mockFactory = new HttpClientFactoryMock();

        // Act
        var githubSource = new GitHubReleaseSource(mockFactory);

        // Assert
        Assert.Equal("github", githubSource.Type);
    }

    [Fact]
    public void OciReleaseSource_CreatesCorrectly()
    {
        // Arrange
        var mockFactory = new HttpClientFactoryMock();

        // Act
        var ociSource = new OciReleaseSource(mockFactory);

        // Assert
        Assert.Equal("oci", ociSource.Type);
    }

    [Fact]
    public void WatchConfiguration_CreatesCorrectly()
    {
        // Arrange
        var name = "Test Watch";
        var type = "github";
        var parameters = new Dictionary<string, string>
        {
            ["owner"] = "testowner",
            ["repo"] = "testrepo"
        };

        // Act
        var config = new ReleaseWatchConfiguration
        {
            Name = name,
            Type = type,
            Parameters = parameters
        };

        // Assert
        Assert.Equal(name, config.Name);
        Assert.Equal(type, config.Type);
        Assert.Equal(parameters, config.Parameters);
    }
}

// Simple mock for testing
public class HttpClientFactoryMock : IHttpClientFactory
{
    public HttpClient CreateClient(string name)
    {
        return new HttpClient();
    }
}