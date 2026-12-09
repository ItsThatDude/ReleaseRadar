using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class OciWatchSourceTests
{
    [Fact]
    public void OciWatchSource_Type_ReturnsOci()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var ociWatchSource = new OciWatchSource(mockFactory);

        // Act
        var type = ociWatchSource.Type;

        // Assert
        Assert.Equal("oci", type);
    }

    [Fact]
    public void OciReleaseSource_ImplementsIReleaseSource()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var ociReleaseSource = new OciReleaseSource(mockFactory);

        // Act & Assert
        Assert.IsAssignableFrom<IReleaseSource>(ociReleaseSource);
    }
}