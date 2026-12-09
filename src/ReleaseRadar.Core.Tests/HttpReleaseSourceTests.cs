using ReleaseRadar.Core.Sources.Release;
using ReleaseRadar.Core.Sources.Releases;
using Moq;

namespace ReleaseRadar.Core.Tests;

public class HttpReleaseSourceTests
{
    [Fact]
    public void HttpReleaseSource_BaseClass_CreatesCorrectly()
    {
        // Arrange
        var mockFactory = new Mock<IHttpClientFactory>();
        
        // Act
        var httpReleaseSource = new TestHttpReleaseSource(mockFactory.Object);

        // Assert
        Assert.Equal("test", httpReleaseSource.Type);
    }

    // Test class to verify base class functionality
    private class TestHttpReleaseSource : HttpReleaseSource
    {
        public override string Type => "test";

        public TestHttpReleaseSource(IHttpClientFactory clientFactory) : base(clientFactory) { }

        public override Task<IReadOnlyList<ReleaseEvent>> CheckAsync(ReleaseWatchConfiguration config, CancellationToken token)
        {
            throw new NotImplementedException();
        }
    }
}