using ReleaseRadar.Core.Sources;
using Moq;

namespace ReleaseRadar.Core.Tests;

public class HttpWatchSourceTests
{
    [Fact]
    public void HttpWatchSource_BaseClass_CreatesCorrectly()
    {
        // Arrange
        var mockFactory = new Mock<IHttpClientFactory>();
        
        // Act
        var httpWatchSource = new TestHttpWatchSource(mockFactory.Object);

        // Assert
        Assert.Equal("test", httpWatchSource.Type);
    }

    // Test class to verify base class functionality
    private class TestHttpWatchSource : HttpWatchSource
    {
        public override string Type => "test";

        public TestHttpWatchSource(IHttpClientFactory clientFactory) : base(clientFactory) { }

        public override Task<IReadOnlyList<ReleaseEvent>> CheckAsync(WatchConfiguration config, CancellationToken token)
        {
            throw new NotImplementedException();
        }
    }
}