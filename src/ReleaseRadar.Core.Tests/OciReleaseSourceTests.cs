using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class OciReleaseSourceTests
{
    [Fact]
    public void OciReleaseSource_Type_ReturnsOci()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var ociReleaseSource = new OciReleaseSource(mockFactory);

        // Act
        var type = ociReleaseSource.Type;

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