using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class ReleaseWatchConfigurationTests
{
    [Fact]
    public void ReleaseWatchConfiguration_CreatesCorrectly()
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