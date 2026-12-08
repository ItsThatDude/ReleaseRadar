using ReleaseRadar.Core.Sources;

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
    public void OciWatchSource_ImplementsIWatchSource()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var ociWatchSource = new OciWatchSource(mockFactory);

        // Act & Assert
        Assert.IsAssignableFrom<IWatchSource>(ociWatchSource);
    }
}